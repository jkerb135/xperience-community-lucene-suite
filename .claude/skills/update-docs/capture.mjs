// Takes documentation screenshots of a local site with the installed Chrome or Edge in headless mode, over the DevTools protocol.
// Node built-ins only. The browser is controlled over a pipe only this script holds, so it opens no debugging port.
//
// Usage: node capture.mjs <shot-list.json> [--profile-root <dir>] [--only <name>,<name>]
//          [--sign-in <url> <selector> [--sign-in-timeout <seconds>] [--sign-in-as <user> <password variable>]]
//
// The shot list is a JSON array of { name, url, path, viewport, steps?, fullPage?, clip?, scale?, redact?, status? }:
// - url: localhost or *.localhost only; any other host fails before the browser starts.
// - path: the PNG to write, relative to the current directory.
// - viewport: "desktop" (1440x900), "mobile" (390x844, mobile emulation) or { width, height, mobile? }.
// - fullPage: the whole page instead of the viewport; scale: shrink the image (0.75 = 75%).
// - clip: crop to an element, as a selector or { selector, padding, descendants }: the box covers the element and its visible
//   descendants (so an open suggestion list that overflows its search box is in the shot), grown by padding CSS pixels on each side
//   (0 by default). descendants: false keeps the element's own box, for a container whose content scrolls inside it.
// - redact: selectors whose matched elements are painted over with an opaque box before the capture.
// - status: the HTTP status the shown page must answer with, for an error page that is the subject of the shot (such as 403).
// - steps, in order: { "click": sel }, { "type": sel, "text": "..." }, { "submit": form sel }, { "waitFor": sel }, { "scrollTo": sel }.
//   Each waits up to 10 seconds for its selector; "timeout": seconds waits longer, for an answer that takes a while (an AI model).
// A shot fails when the page it would show answered with an HTTP status of 400 or more (or other than its status), also after a
// step loaded another page.
// Steps never click a consent, cookie or tracking control: shots run as a new visitor who has not consented, and a visible
// banner is reported, not dismissed. All shots share one throwaway profile, so localStorage carries from one shot to the next.
//
// --sign-in opens a visible browser window on a localhost URL and waits (10 minutes by default) for the selector, which only a
// signed-in page has, before the first shot. The person signs in in that window; the script never reads, types or stores what
// they enter. The profile, with the session, is deleted at the end, also after a failure, a timeout, Ctrl+C or a closed console
// window. Nothing can run after a hard kill (Task Manager): the browser then closes by itself, and the next run with the same
// --profile-root deletes the folder.
// --sign-in-as signs in headless instead, for a local example site: it types the user name and the value of the named environment
// variable into the sign-in form. Only the variable's name is ever given or printed; its value is never logged or stored, and the
// browser is started without that variable.
import { spawn, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { setTimeout as delay } from "node:timers/promises";

const BROWSERS = [
  process.env.CHROME_PATH,
  "C:/Program Files/Google/Chrome/Application/chrome.exe",
  "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
  "/usr/bin/google-chrome",
  "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
];
const VIEWPORTS = { desktop: { width: 1440, height: 900 }, mobile: { width: 390, height: 844, mobile: true } };
const STEP_TIMEOUT_MS = 10_000;
const LOAD_TIMEOUT_MS = 30_000;
const CONSENT = /consent|cookie|tracking|gdpr/i;
const SIGN_IN_TIMEOUT_S = 600;
// A profile folder is named with this prefix, the id of the script's process and a random part.
const PROFILE_PREFIX = "capture-profile-";
// The browser never inherits this variable, also in a run that signs nobody in.
const PASSWORD_VARIABLE = "HEARTWOOD_ADMIN_PASSWORD";
// The number of values each option takes.
const OPTIONS = { "--profile-root": 1, "--only": 1, "--sign-in": 2, "--sign-in-timeout": 1, "--sign-in-as": 2 };
const USAGE = "usage: node capture.mjs <shot-list.json> [--profile-root <dir>] [--only <name>,<name>] "
  + "[--sign-in <url> <selector> [--sign-in-timeout <seconds>] [--sign-in-as <user> <password variable>]]";

/**
 * Reads the command line.
 * @returns {{ list: string, profileRoot: string, only: Set<string> | null, signIn: { url: string, selector: string,
 * timeoutMs: number, user?: string, passwordVariable?: string } | null }} The shot list path, the profile parent folder, the shot names to take (null for all) and the
 * sign-in to wait for (null for none). Exits with code 2 on a missing shot list, an unknown option or a missing option value.
 */
function parseArgs() {
  const args = process.argv.slice(2);
  const options = {};
  let list;
  for (let i = 0; i < args.length; i++) {
    const arity = OPTIONS[args[i]];
    if (arity) {
      options[args[i]] = args.slice(i + 1, i + 1 + arity);
      if (options[args[i]].length !== arity) fail(USAGE, 2);
      i += arity;
    } else if (args[i].startsWith("--") || list) fail(USAGE, 2);
    else list = args[i];
  }
  if (!list) fail(USAGE, 2);
  const only = options["--only"]?.[0];
  const [url, selector] = options["--sign-in"] ?? [];
  const seconds = Number(options["--sign-in-timeout"]?.[0] ?? SIGN_IN_TIMEOUT_S);
  if (!(seconds > 0)) fail("--sign-in-timeout takes a number of seconds above 0", 2);
  const [user, passwordVariable] = options["--sign-in-as"] ?? [];
  if (user && !url) fail("--sign-in-as needs --sign-in", 2);
  if (user && !process.env[passwordVariable]) fail(`--sign-in-as: the environment variable ${passwordVariable} is not set`, 2);
  return { list, profileRoot: options["--profile-root"]?.[0] ?? tmpdir(), only: only ? new Set(only.split(",")) : null,
    signIn: url ? { url, selector, timeoutMs: seconds * 1000, user, passwordVariable } : null };
}

/**
 * Exits with code 2 unless the URL's host is localhost or *.localhost, so no shot or sign-in reaches another site.
 * @param {string} url The URL to check. @param {string} what Names the URL's owner in the message.
 */
function requireLocal(url, what) {
  let host;
  try { host = new URL(url).hostname; } catch { fail(`${what}: ${url} is not a URL`, 2); }
  if (host !== "localhost" && !host.endsWith(".localhost")) fail(`${what}: ${url} is not localhost or *.localhost`, 2);
}

/**
 * Prints a message to stderr and exits; the exit handler then closes the browser and removes the profile.
 * @param {string} message What failed. @param {number} [code] The exit code, 1 by default.
 * @returns {never}
 */
function fail(message, code = 1) {
  console.error(`capture: ${message}`);
  process.exit(code);
}

/**
 * Loads and checks the shot list before any browser starts: every shot needs a name, a path and a localhost or *.localhost URL.
 * @param {string} file The shot list path. @param {Set<string> | null} only The shot names to keep, or null for all.
 * @returns {Array<any>} The shots to take. Exits with code 2 on an invalid list, a non-local URL or an unknown name in `only`.
 */
function loadShots(file, only) {
  const shots = JSON.parse(readFileSync(file, "utf8"));
  if (!Array.isArray(shots)) fail(`${file}: expected a JSON array of shots`, 2);
  for (const shot of shots) {
    if (!shot.name || !shot.url || !shot.path) fail(`${file}: every shot needs name, url and path (${JSON.stringify(shot)})`, 2);
    requireLocal(shot.url, `shot "${shot.name}"`);
    for (const step of shot.steps ?? []) {
      if (step.click && CONSENT.test(step.click)) fail(`shot "${shot.name}": steps never click a consent, cookie or tracking control`, 2);
    }
  }
  const picked = only ? shots.filter((s) => only.has(s.name)) : shots;
  if (only && picked.length !== only.size) fail(`--only names a shot that is not in ${file}`, 2);
  return picked;
}

/**
 * The browser to run: CHROME_PATH, else the first installed Chrome or Edge.
 * @returns {string} The executable path. Exits when none is found.
 */
function findBrowser() {
  return BROWSERS.find((p) => p && existsSync(p)) ?? fail("no Chrome or Edge found; set CHROME_PATH");
}

/**
 * Deletes the profile folders that earlier runs left in the folder because they were killed. A folder whose process still runs
 * belongs to another run and stays. A folder that cannot be deleted is named in a warning.
 * @param {string} profileRoot The folder the profiles are in.
 */
function removeLeftovers(profileRoot) {
  for (const name of readdirSync(profileRoot).filter((n) => n.startsWith(PROFILE_PREFIX))) {
    const pid = /^\d+(?=-)/.exec(name.slice(PROFILE_PREFIX.length))?.[0];
    if (pid && isRunning(+pid)) continue;
    const folder = join(profileRoot, name);
    try { rmSync(folder, { recursive: true, force: true }); } catch (error) {
      console.error(`capture: could not delete ${folder}, left by an earlier run; it can hold a signed-in session, so delete it by hand (${error.code})`);
    }
  }
}

/**
 * Whether a process runs.
 * @param {number} pid The process id.
 * @returns {boolean} True when it runs, also when it belongs to another user.
 */
function isRunning(pid) {
  try { return process.kill(pid, 0); } catch (error) { return error.code === "EPERM"; }
}

/**
 * Starts the browser with a new profile folder, and registers the exit handler that closes it. Before launch it deletes the
 * folders killed runs left, and writes the profile's preferences with the password manager and autofill off, so a person signing
 * in is never offered to save what they typed. The browser gets this process's environment without the password variables.
 * @param {string} executable The browser path. @param {string} profileRoot The folder the profile is created in.
 * @param {boolean} headed True for a visible window (a person signs in), false for headless.
 * @param {string} [passwordVariable] The name of the variable --sign-in-as reads, removed from the browser's environment too.
 * @returns {{ child: import("node:child_process").ChildProcess, profile: string }} The process and the profile folder.
 */
function launch(executable, profileRoot, headed, passwordVariable) {
  mkdirSync(profileRoot, { recursive: true });
  removeLeftovers(profileRoot);
  const profile = mkdtempSync(join(profileRoot, `${PROFILE_PREFIX}${process.pid}-`));
  mkdirSync(join(profile, "Default"));
  writeFileSync(join(profile, "Default", "Preferences"), JSON.stringify({
    credentials_enable_service: false,
    profile: { password_manager_enabled: false },
    autofill: { profile_enabled: false, credit_card_enabled: false },
  }));
  // Windows ignores case in variable names, so the comparison does too.
  const hidden = [PASSWORD_VARIABLE, passwordVariable].map((name) => name?.toUpperCase());
  const env = Object.fromEntries(Object.entries(process.env).filter(([name]) => !hidden.includes(name.toUpperCase())));
  // A visible window's background tabs would otherwise stop rendering, and a shot taken in one would never finish.
  // The browser reads commands from its file descriptor 3 and answers on 4, and closes when they close.
  const child = spawn(executable, [...(headed ? [] : ["--headless=new"]), "--remote-debugging-pipe", `--user-data-dir=${profile}`,
    "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-extensions", "--hide-scrollbars", "--mute-audio",
    "--disable-background-timer-throttling", "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding",
    "about:blank"], { stdio: ["ignore", "ignore", "ignore", "pipe", "pipe"], env });
  // Runs on every exit, including fail() and an uncaught error: the browser never outlives the script, and the profile is removed.
  process.on("exit", () => cleanup(child, profile));
  return { child, profile };
}

/**
 * Stops the browser if it still runs (its whole process tree on Windows) and removes the profile folder. Synchronous, so it can run
 * in the process exit handler; safe to call twice. Throws when the folder cannot be removed.
 * @param {import("node:child_process").ChildProcess} child The browser process. @param {string} profile The profile folder.
 */
function cleanup(child, profile) {
  if (child.exitCode === null && child.signalCode === null) {
    if (process.platform === "win32") spawnSync("taskkill", ["/pid", String(child.pid), "/T", "/F"], { stdio: "ignore" });
    else child.kill("SIGKILL");
  }
  // The browser's helper processes can hold files for a moment after it exits. rmSync's own retries give up too early on Windows,
  // and the folder can hold a signed-in session, so the removal is repeated for up to 10 seconds.
  for (const end = Date.now() + 10_000; ;) {
    try { return rmSync(profile, { recursive: true, force: true }); } catch (error) { if (Date.now() > end) throw error; }
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 200);
  }
}

/**
 * Opens a DevTools protocol connection to the browser over its two pipes.
 * @param {import("node:child_process").ChildProcess} child The browser process, as `launch` started it.
 * @returns {Promise<{ send: Function, once: Function, close: Function }>} `send(method, params, sessionId)` resolves with the
 * result or rejects with the protocol error; `once(method, sessionId, timeoutMs)` resolves with the next such event's params or
 * rejects on timeout; `close()` closes the pipe to the browser. Throws when the browser does not answer within the load timeout.
 */
async function connect(child) {
  const [, , , input, output] = child.stdio;
  // A closed browser breaks the pipes; its exit event is what ends the run, with the reason.
  for (const pipe of [input, output]) pipe.on("error", () => {});
  let nextId = 0;
  const pending = new Map();
  const waiters = new Set();
  const receive = (text) => {
    const message = JSON.parse(text);
    if (message.id !== undefined) {
      const { ok, ko, method } = pending.get(message.id);
      pending.delete(message.id);
      if (message.error) ko(new Error(`${method}: ${message.error.message}`));
      else ok(message.result);
      return;
    }
    for (const waiter of waiters) {
      if (waiter.method === message.method && waiter.sessionId === message.sessionId) { waiters.delete(waiter); waiter.ok(message.params); }
    }
  };
  // Messages end with a NUL character; one read can hold part of a message or several.
  let parts = [];
  output.setEncoding("utf8").on("data", (chunk) => {
    const pieces = chunk.split("\0");
    for (const piece of pieces.slice(0, -1)) {
      receive(parts.join("") + piece);
      parts = [];
    }
    parts.push(pieces.at(-1));
  });
  const cdp = {
    send: (method, params = {}, sessionId) => new Promise((ok, ko) => {
      const id = ++nextId;
      pending.set(id, { ok, ko, method });
      input.write(`${JSON.stringify({ id, method, params, sessionId })}\0`);
    }),
    once: (method, sessionId, timeoutMs) => new Promise((ok, ko) => {
      const waiter = { method, sessionId, ok };
      waiters.add(waiter);
      delay(timeoutMs).then(() => { if (waiters.delete(waiter)) ko(new Error(`no ${method} within ${timeoutMs} ms`)); });
    }),
    close: () => input.end(),
  };
  const ready = await Promise.race([cdp.send("Browser.getVersion"), delay(LOAD_TIMEOUT_MS, null, { ref: false })]);
  if (!ready) throw new Error(`the browser did not answer within ${LOAD_TIMEOUT_MS / 1000} s`);
  return cdp;
}

/**
 * Evaluates an expression in the page and returns its value; promises are awaited.
 * @param {any} cdp The connection. @param {string} session The page session. @param {string} expression The JavaScript to run.
 * @returns {Promise<any>} The value. Throws when the expression throws.
 */
async function evaluate(cdp, session, expression) {
  const { result, exceptionDetails } = await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }, session);
  if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
  return result.value;
}

/**
 * Waits until a selector matches a visible element. Retries across navigations, since a click can load a new page.
 * @param {any} cdp The connection. @param {string} session The page session. @param {string} selector The CSS selector.
 * @param {number} [timeoutMs] How long to wait, the step timeout by default.
 * @returns {Promise<boolean>} True when found within the timeout, else false.
 */
async function waitForSelector(cdp, session, selector, timeoutMs = STEP_TIMEOUT_MS) {
  const probe = `(() => { const e = document.querySelector(${JSON.stringify(selector)}); return !!e && e.getClientRects().length > 0; })()`;
  for (const end = Date.now() + timeoutMs; Date.now() < end; await delay(100)) {
    try { if (await evaluate(cdp, session, probe)) return true; } catch { /* the page is between documents */ }
  }
  return false;
}

/**
 * Waits for web fonts and the images in the viewport to finish loading, then lets scripts and transitions settle.
 * @param {any} cdp The connection. @param {string} session The page session.
 */
async function settle(cdp, session) {
  await evaluate(cdp, session, `Promise.race([
    Promise.all([document.fonts.ready, ...[...document.images].filter(i => !i.complete && i.getBoundingClientRect().top < innerHeight).map(i => new Promise(r => { i.onload = i.onerror = r; }))]),
    new Promise(r => setTimeout(r, ${STEP_TIMEOUT_MS})),
  ])`).catch(() => {});
  await delay(500);
}

/**
 * Throws when the page's document answered with an HTTP status outside 200 to 399, or is the browser's own error page (status 0);
 * with an expected status, throws when the page answered with any other.
 * @param {any} cdp The connection. @param {string} session The page session.
 * @param {number} [expected] The status the shot's page must answer with, when the shot names one.
 */
async function requireGoodStatus(cdp, session, expected) {
  const { url, status } = await evaluate(cdp, session, `({ url: location.href, status: performance.getEntriesByType("navigation")[0]?.responseStatus ?? 0 })`);
  if (expected ? status !== expected : status < 200 || status >= 400) throw new Error(`${url} answered with HTTP status ${status}`);
}

/**
 * Runs one step in the page.
 * @param {any} cdp The connection. @param {string} session The page session. @param {any} step The step.
 * Throws when the step's selector is not found, or the step has no known action.
 */
async function runStep(cdp, session, step) {
  const selector = step.click ?? step.type ?? step.submit ?? step.waitFor ?? step.scrollTo;
  if (!selector) throw new Error(`unknown step ${JSON.stringify(step)}`);
  if (!(await waitForSelector(cdp, session, selector, step.timeout > 0 ? step.timeout * 1000 : undefined))) throw new Error(`selector not found: ${selector}`);
  const element = `document.querySelector(${JSON.stringify(selector)})`;
  if (step.click) await evaluate(cdp, session, `${element}.click()`);
  // Submits the form as Enter in one of its fields would, for search boxes that have no search button.
  else if (step.submit) await evaluate(cdp, session, `${element}.requestSubmit()`);
  else if (step.scrollTo) await evaluate(cdp, session, `${element}.scrollIntoView({ block: "start" })`);
  else if (step.type) {
    await evaluate(cdp, session, `${element}.focus()`);
    // One character at a time, so input handlers see typing as a visitor's keystrokes.
    for (const character of step.text ?? "") {
      await cdp.send("Input.insertText", { text: character }, session);
      await delay(80);
    }
  }
  await settle(cdp, session);
}

/**
 * Fills in the page's sign-in form with the user name and the password variable's value, and submits it with Enter.
 * @param {any} cdp The connection. @param {string} session The page session.
 * @param {{ user: string, passwordVariable: string }} signIn The user name, and the name of the variable that holds the password.
 * Throws when the form does not appear, or when the page it is on is not local.
 */
async function submitCredentials(cdp, session, { user, passwordVariable }) {
  const password = 'input[type="password"]';
  if (!(await waitForSelector(cdp, session, password, LOAD_TIMEOUT_MS))) throw new Error("sign-in: no password field appeared");
  // The sign-in URL can redirect, so the page that gets the password is checked too.
  requireLocal(await evaluate(cdp, session, "location.href"), "sign-in form");
  const focus = (find) => evaluate(cdp, session, `(() => { const p = document.querySelector('${password}'); const e = ${find}; e.focus(); e.select(); })()`);
  await focus(`[...document.querySelectorAll('input:not([type]), input[type="text"], input[type="email"]')].find(i => i.getClientRects().length)`);
  await cdp.send("Input.insertText", { text: user }, session);
  await focus("p");
  await cdp.send("Input.insertText", { text: process.env[passwordVariable] }, session);
  for (const type of ["keyDown", "keyUp"]) {
    await cdp.send("Input.dispatchKeyEvent", { type, key: "Enter", code: "Enter", windowsVirtualKeyCode: 13, text: type === "keyDown" ? "\r" : undefined }, session);
  }
}

/**
 * Opens the sign-in URL in a tab and waits for the selector a signed-in page has. The person signs in meanwhile in the visible
 * window, or the script does when the options name a user. The tab stays open, so the window lives on while the shots run in tabs
 * of their own.
 * @param {any} cdp The connection. @param {{ url: string, selector: string, timeoutMs: number, user?: string,
 * passwordVariable?: string }} signIn What to open and wait for, and who signs in (a person when there is no user).
 * Throws, naming the wait, when the selector does not appear within the timeout.
 */
async function waitForSignIn(cdp, signIn) {
  const { targetId } = await cdp.send("Target.createTarget", { url: signIn.url });
  const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
  const timeoutMs = signIn.user ? LOAD_TIMEOUT_MS : signIn.timeoutMs;
  if (signIn.user) await submitCredentials(cdp, sessionId, signIn);
  else console.log(`capture: sign in at ${signIn.url} in the browser window; waiting up to ${timeoutMs / 1000} s for ${signIn.selector}`);
  if (!(await waitForSelector(cdp, sessionId, signIn.selector, timeoutMs))) {
    throw new Error(`sign-in: ${signIn.selector} did not appear at ${signIn.url} within ${timeoutMs / 1000} s`);
  }
  console.log("capture: signed in; taking the shots");
}

/**
 * Paints an opaque box over every element the selectors match, at its place in the page, so the capture shows the box instead.
 * A selector that matches nothing is skipped.
 * @param {any} cdp The connection. @param {string} session The page session. @param {string[]} selectors The CSS selectors.
 * @returns {Promise<number>} How many elements were covered.
 */
async function redact(cdp, session, selectors) {
  return evaluate(cdp, session, `(() => {
    const elements = ${JSON.stringify(selectors)}.flatMap(s => [...document.querySelectorAll(s)]);
    for (const e of elements) {
      const r = e.getBoundingClientRect();
      const box = document.createElement("div");
      box.style.cssText = "position:absolute;z-index:2147483647;pointer-events:none;background:#808080;"
        + "left:" + (r.left + scrollX) + "px;top:" + (r.top + scrollY) + "px;width:" + r.width + "px;height:" + r.height + "px";
      document.body.append(box);
    }
    return elements.length; })()`);
}

/**
 * Takes one shot in a new tab: sets the viewport, opens the URL, runs the steps, reports a visible consent banner, paints over the
 * redacted elements and writes the PNG.
 * @param {any} cdp The connection. @param {any} shot The shot.
 * Writes the PNG at the shot's path, creating its folder. Throws with the shot's name when loading or a step fails, or when the page
 * answered with an HTTP error.
 */
async function takeShot(cdp, shot) {
  const viewport = typeof shot.viewport === "string" ? VIEWPORTS[shot.viewport] : shot.viewport ?? VIEWPORTS.desktop;
  if (!viewport) throw new Error(`shot "${shot.name}": unknown viewport ${shot.viewport}`);
  const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
  try {
    // A visible window renders only its front tab.
    await cdp.send("Page.bringToFront", {}, sessionId);
    await cdp.send("Page.enable", {}, sessionId);
    await cdp.send("Emulation.setDeviceMetricsOverride", { width: viewport.width, height: viewport.height, deviceScaleFactor: 1,
      mobile: !!viewport.mobile }, sessionId);
    const loaded = cdp.once("Page.loadEventFired", sessionId, LOAD_TIMEOUT_MS);
    const { errorText } = await cdp.send("Page.navigate", { url: shot.url }, sessionId);
    if (errorText) throw new Error(`${shot.url}: ${errorText}`);
    await loaded;
    await settle(cdp, sessionId);
    // The status applies to the page the shot shows, which is the loaded one unless a step opens another.
    await requireGoodStatus(cdp, sessionId, shot.steps?.length ? undefined : shot.status);
    for (const step of shot.steps ?? []) await runStep(cdp, sessionId, step);
    // A step can load another page.
    await requireGoodStatus(cdp, sessionId, shot.status);
    const banner = await evaluate(cdp, sessionId, `[...document.querySelectorAll("[id],[class]")].some(e =>
      /consent|cookie/i.test(e.id + " " + e.className) && e.getClientRects().length > 0)`);
    if (banner) console.warn(`capture: shot "${shot.name}": a consent or cookie banner is visible; it was not dismissed`);
    if (shot.redact?.length) await redact(cdp, sessionId, shot.redact);
    const params = { format: "png", clip: await clipArea(cdp, sessionId, shot, viewport) };
    // A clipped element can reach below the fold; without this the part outside the viewport comes out blank.
    if (shot.fullPage || shot.clip) params.captureBeyondViewport = true;
    const { data } = await cdp.send("Page.captureScreenshot", params, sessionId);
    const out = resolve(shot.path);
    mkdirSync(dirname(out), { recursive: true });
    writeFileSync(out, Buffer.from(data, "base64"));
    console.log(`${shot.name} -> ${shot.path}`);
  } catch (error) {
    throw new Error(`shot "${shot.name}": ${error.message}`);
  } finally {
    await cdp.send("Target.closeTarget", { targetId }).catch(() => {});
  }
}

/**
 * The page area a shot captures, in page coordinates: the clip element's box (with its visible descendants and padding), the whole
 * page, or the visible viewport.
 * @param {any} cdp The connection. @param {string} session The page session. @param {any} shot The shot. @param {any} viewport Its size.
 * @returns {Promise<{ x: number, y: number, width: number, height: number, scale: number }>} The area and the shot's scale.
 * Throws when the clip selector matches nothing.
 */
async function clipArea(cdp, session, shot, viewport) {
  const scale = shot.scale ?? 1;
  if (shot.clip) {
    const { selector, padding, descendants = true } = typeof shot.clip === "string" ? { selector: shot.clip } : shot.clip;
    const pad = Number(padding) || 0;
    // Descendants count, so a popup positioned outside the element (an open listbox) is in the box; zero-size boxes do not.
    // Without them the box is the element's own, so content scrolled out of a container cannot widen it.
    const box = await evaluate(cdp, session, `(() => { const e = document.querySelector(${JSON.stringify(selector)}); if (!e) return null;
      const rects = [e, ...(${descendants} ? e.querySelectorAll("*") : [])].flatMap(n => [...n.getClientRects()]).filter(r => r.width > 0 && r.height > 0);
      if (!rects.length) rects.push(e.getBoundingClientRect());
      const left = Math.max(0, Math.min(...rects.map(r => r.left)) + scrollX - ${pad});
      const top = Math.max(0, Math.min(...rects.map(r => r.top)) + scrollY - ${pad});
      const right = Math.max(...rects.map(r => r.right)) + scrollX + ${pad};
      const bottom = Math.max(...rects.map(r => r.bottom)) + scrollY + ${pad};
      return { x: left, y: top, width: right - left, height: bottom - top }; })()`);
    if (!box) throw new Error(`selector not found: ${selector}`);
    return { ...box, scale };
  }
  if (shot.fullPage) {
    const { cssContentSize } = await cdp.send("Page.getLayoutMetrics", {}, session);
    return { x: 0, y: 0, width: cssContentSize.width, height: cssContentSize.height, scale };
  }
  const { x, y } = await evaluate(cdp, session, "({ x: scrollX, y: scrollY })");
  return { x, y, width: viewport.width, height: viewport.height, scale };
}

/**
 * Checks the shot list and the sign-in URL, starts the browser (visible when a person signs in), waits for the sign-in, takes every shot in
 * order and closes the browser. Exits non-zero naming the wait or every shot that failed, or when the browser closes early; the
 * browser and its profile are removed either way.
 */
async function main() {
  const { list, profileRoot, only, signIn } = parseArgs();
  const shots = loadShots(list, only);
  if (signIn) requireLocal(signIn.url, "--sign-in");
  const { child, profile } = launch(findBrowser(), profileRoot, !!signIn && !signIn.user, signIn?.passwordVariable);
  // A closed window would leave every DevTools call waiting forever.
  const closedEarly = (code) => fail(`the browser closed before the shots were done (exit code ${code}; 0 means the window was closed)`);
  child.once("exit", closedEarly);
  const cdp = await connect(child);
  const failed = [];
  try {
    if (signIn) await waitForSignIn(cdp, signIn);
    // A failed shot does not stop the others: a person's sign-in is good for one run only.
    for (const shot of shots) await takeShot(cdp, shot).catch((error) => { failed.push(shot.name); console.error(`capture: ${error.message}`); });
  } finally {
    child.off("exit", closedEarly);
    await cdp.send("Browser.close").catch(() => {});
    cdp.close();
    if (child.exitCode === null) await Promise.race([new Promise((r) => child.once("exit", r)), delay(5000)]);
    cleanup(child, profile);
  }
  if (failed.length) fail(`${failed.length} of ${shots.length} shots failed: ${failed.join(",")}`);
}

// Exiting runs the cleanup that closes the browser and removes the profile. SIGBREAK is Ctrl+Break on Windows, SIGHUP a closed
// console window.
for (const [signal, code] of [["SIGINT", 130], ["SIGTERM", 143], ["SIGBREAK", 149], ["SIGHUP", 129]]) process.on(signal, () => process.exit(code));
main().catch((error) => fail(error.message));
