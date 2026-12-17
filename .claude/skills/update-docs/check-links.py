"""Check the docs folder for broken relative links, missing heading anchors, unused images and front matter faults.

Usage:
    python check-links.py [docs-folder]   # defaults to ./docs; exits 1 when anything is reported
    python check-links.py --self-test     # checks the rules against known vectors

Heading anchors follow the auto-id rule of kramdown's GFM parser, which GitHub Pages' Jekyll
uses because docs/_config.yml sets no `kramdown:` options (Jekyll defaults to `input: GFM`):
lowercase the raw heading text, drop every character that is not a letter, mark, decimal digit,
connector punctuation, hyphen, space or tab, turn spaces and tabs into hyphens, and suffix
repeats on one page with -1, -2 and so on. An explicit `{#id}` on the heading wins.

GitHub Pages serves the docs folder only and compares paths case-sensitively, so a link must stay
inside the folder and match its target's letter case, also when the checkout ignores case.
"""

import posixpath
import re
import sys
import tempfile
import unicodedata
from collections import defaultdict
from pathlib import Path
from urllib.parse import unquote

FENCE = re.compile(r"^\s*(`{3,}|~{3,})(.*)$")
ATX_HEADING = re.compile(r"^(#{1,6})[ \t]+(.+?)[ \t]*$")
EXPLICIT_ID = re.compile(r"\s*\{:?\s*#([\w-]+)\s*\}\s*$")
HTML_ID = re.compile(r"""\bid=["']([^"']+)["']""")
CODE_SPAN = re.compile(r"(`+).*?\1")
LINK = re.compile(r"\]\(\s*<?([^)\s>]+)>?(?:\s+\"[^\"]*\")?\s*\)")
HTML_LINK = re.compile(r"""\b(?:src|href)=["']([^"']+)["']""")
LIQUID_URL = re.compile(r"""\{\{-?\s*["']/?([^"']*)["']\s*\|\s*(?:relative|absolute)_url\s*-?\}\}""")
IMAGES = {".png", ".jpg", ".jpeg", ".gif", ".svg", ".webp", ".avif"}
TEXT_FILES = {".html", ".scss", ".css", ".js", ".yml"}
SCHEME = re.compile(r"^[a-zA-Z][a-zA-Z0-9+.-]*:")


def gfm_slug(text):
    """Return the kramdown GFM auto id for a heading's raw text, before duplicate suffixes."""
    kept = [
        c for c in text.lower()
        if c in "- \t" or unicodedata.category(c)[0] in "LM" or unicodedata.category(c) in ("Nd", "Pc")
    ]
    return "".join(kept).replace(" ", "-").replace("\t", "-")


def prose_lines(text):
    """Yield (line number, line) for every line outside front matter and fenced code blocks."""
    lines = text.splitlines()
    start = 0
    if lines and lines[0].strip() == "---":
        end = next((i for i in range(1, len(lines)) if lines[i].strip() == "---"), 0)
        start = end + 1
    in_fence = None
    for number, line in enumerate(lines[start:], start + 1):
        fence = FENCE.match(line)
        if in_fence is None:
            # Backticks after an opening run make it a code span, not a fence.
            if fence and not (fence.group(1)[0] == "`" and "`" in fence.group(2)):
                in_fence = fence.group(1)
                continue
            yield number, line
        # The closing fence is at least as long as the opening one and has nothing after it.
        elif fence and fence.group(1).startswith(in_fence) and not fence.group(2).strip():
            in_fence = None


def link_targets(line):
    """Return the targets of the Markdown and HTML links and images in a prose line, with Liquid `relative_url` paths made relative to the docs folder."""
    line = LIQUID_URL.sub(r"\1", CODE_SPAN.sub("", line))
    return LINK.findall(line) + HTML_LINK.findall(line)


def anchors(text):
    """Return the set of anchor ids a page exposes: auto or explicit heading ids and HTML id attributes."""
    found = set()
    counts = defaultdict(int)
    for _, line in prose_lines(text):
        heading = ATX_HEADING.match(line)
        if heading:
            raw = re.sub(r"[ \t]+#+$", "", heading.group(2))
            explicit = EXPLICIT_ID.search(raw)
            if explicit:
                found.add(explicit.group(1))
            else:
                slug = gfm_slug(raw)
                counts[slug] += 1
                found.add(slug if counts[slug] == 1 else f"{slug}-{counts[slug] - 1}")
        found.update(HTML_ID.findall(CODE_SPAN.sub("", line)))
    return found


def front_matter(text):
    """Return the page's top-level front matter as a dict of strings, or None when it has none."""
    lines = text.splitlines()
    if not lines or lines[0].strip() != "---":
        return None
    values = {}
    for line in lines[1:]:
        if line.strip() == "---":
            return values
        match = re.match(r"^([A-Za-z_][\w-]*):\s*(.*?)\s*$", line)
        if match:
            values[match.group(1)] = match.group(2).strip("\"'")
    return None


def check(docs):
    """Return a list of findings (strings) for every Markdown page directly in the docs folder and every image under its assets folder."""
    findings = []
    # Compared as strings, so the letter case counts on every file system.
    files = {p.relative_to(docs).as_posix() for p in docs.rglob("*") if p.is_file()}
    by_lower_case = {f.lower(): f for f in files}
    used = set()
    pages = {p.name: p.read_text(encoding="utf-8") for p in sorted(docs.glob("*.md"))}
    page_anchors = {name: anchors(text) for name, text in pages.items()}
    matters = {}
    for name, text in pages.items():
        matter = front_matter(text)
        if matter is None:
            findings.append(f"{name}: no front matter")
            continue
        matters[name] = matter
        if not matter.get("title"):
            findings.append(f"{name}: front matter has no title")

    titles = {m.get("title") for m in matters.values()}
    orders = defaultdict(list)
    for name, matter in matters.items():
        parent = matter.get("parent")
        if parent and parent not in titles:
            findings.append(f"{name}: parent '{parent}' is no page's title")
        if matter.get("nav_order"):
            orders[(parent, matter["nav_order"])].append(name)
    for (parent, order), names in orders.items():
        if len(names) > 1:
            findings.append(f"nav_order {order} under '{parent or '(top level)'}' is used by {', '.join(names)}")

    for name, text in pages.items():
        for number, line in prose_lines(text):
            for target in link_targets(line):
                if SCHEME.match(target) or target.startswith(("//", "{{")):
                    continue
                path, _, anchor = target.partition("#")
                path = unquote(path.partition("?")[0])
                if not path:
                    page = name
                else:
                    resolved = posixpath.normpath(path)
                    if resolved.startswith(("/", "../")) or resolved == "..":
                        findings.append(f"{name}:{number}: link '{target}' leaves the docs folder")
                        continue
                    page = "index.md" if resolved == "." else re.sub(r"\.(md|html)$", "", resolved) + ".md"
                    if page not in pages:
                        actual = by_lower_case.get(resolved.lower()) or by_lower_case.get(page.lower())
                        # Also for a wrong letter case, so one fault gives one finding.
                        used.add(actual)
                        if resolved not in files:
                            hint = f" (wrong letter case: '{actual}')" if actual else ""
                            findings.append(f"{name}:{number}: link to missing page '{target}'{hint}")
                        continue
                if anchor and anchor not in page_anchors[page]:
                    findings.append(f"{name}:{number}: no heading '#{anchor}' in {page} (link '{target}')")

    # Layouts, stylesheets and scripts start an image path from different folders, so only its file name is looked for.
    other_text = "".join((docs / f).read_text(encoding="utf-8") for f in sorted(files) if posixpath.splitext(f)[1] in TEXT_FILES)
    for image in sorted(files - used):
        if image.startswith("assets/") and posixpath.splitext(image)[1].lower() in IMAGES:
            if not re.search(rf"(?<![\w-]){re.escape(posixpath.basename(image))}", other_text):
                findings.append(f"{image}: no page, stylesheet or layout uses this image")
    return findings


def self_test():
    """Assert the anchor rule against heading vectors and the link and image rules against a small docs folder; return 0 when all pass."""
    vectors = [
        ("Call `ISuiteSearchService` from your own code", "call-isuitesearchservice-from-your-own-code"),
        ("(a) Minimal setup", "a-minimal-setup"),
        ("Filters: access, filter and sort", "filters-access-filter-and-sort"),
        ("Rate limits / proxies", "rate-limits--proxies"),
        ("Customize the Suite's search", "customize-the-suites-search"),
        ('"Did you mean" in pages', "did-you-mean-in-pages"),
        ("Übersicht für Größen", "übersicht-für-größen"),
        ("1. Search requests", "1-search-requests"),
        ("snake_case and kebab-case", "snake_case-and-kebab-case"),
        ("Events, suggest & Did you mean", "events-suggest--did-you-mean"),
    ]
    failures = [(h, gfm_slug(h), want) for h, want in vectors if gfm_slug(h) != want]
    page = "# Setup\n## Setup\n```\n# Setup\n```\n### Setup\n## Custom {#own-id}\n"
    want_page = {"setup", "setup-1", "setup-2", "own-id"}
    if anchors(page) != want_page:
        failures.append(("duplicate headings", sorted(anchors(page)), sorted(want_page)))
    # Each page body, with the one finding it must give (None: no finding).
    body_vectors = [
        ("[a](other#top) [b](Other.md)", "link to missing page 'Other.md' (wrong letter case: 'other.md')"),
        ("![a](assets/Used.png)", "link to missing page 'assets/Used.png' (wrong letter case: 'assets/used.png')"),
        ("[a](../examples/README.md)", "link '../examples/README.md' leaves the docs folder"),
        ("[a](/other)", "link '/other' leaves the docs folder"),
        ('![a]({{ "/assets/none.png" | relative_url }})', "link to missing page 'assets/none.png'"),
        ('<img src="assets/none.png" alt="">', "link to missing page 'assets/none.png'"),
        ('![a]({{ "/assets/used.png" | relative_url }}) [b]({{ \'/other#top\' | relative_url }})', None),
        ("````markdown\n```\n[a](none)\n```\n[a](none)\n````", None),
        ("```\n```text\n[a](none)\n```\n[a](gone)", "link to missing page 'gone'"),
    ]
    with tempfile.TemporaryDirectory() as folder:
        docs = Path(folder)
        for name in ("used.png", "styled.png", "unused.png"):
            (docs / "assets").mkdir(exist_ok=True)
            (docs / "assets" / name).touch()
        (docs / "assets" / "site.css").write_text("a { background: url(styled.png) }", encoding="utf-8")
        (docs / "other.md").write_text("---\ntitle: Other\n---\n# Top\n![a](assets/used.png)\n", encoding="utf-8")
        for body, want in body_vectors:
            (docs / "page.md").write_text(f"---\ntitle: Page\n---\n{body}\n", encoding="utf-8")
            got = [re.sub(r"^page\.md:\d+: ", "", finding) for finding in check(docs)]
            wanted = ([want] if want else []) + ["assets/unused.png: no page, stylesheet or layout uses this image"]
            if got != wanted:
                failures.append((body, got, wanted))
    for heading, got, want in failures:
        print(f"FAIL {heading!r}: got {got!r}, want {want!r}")
    print("self-test passed" if not failures else f"{len(failures)} self-test failure(s)")
    return 1 if failures else 0


def main(argv):
    """Run the self-test or check the given docs folder; return the process exit code."""
    if argv[1:] == ["--self-test"]:
        return self_test()
    docs = Path(argv[1] if len(argv) > 1 else "docs")
    if not docs.is_dir():
        print(f"{docs} is not a folder")
        return 2
    findings = check(docs)
    for finding in findings:
        print(finding)
    print(f"{len(findings)} finding(s)" if findings else "no findings")
    return 1 if findings else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
