// A minimal fake DOM for the node tests: elements with attributes, children, text and listeners, and a document that creates them.
// Selectors support only tag names and [attribute] or [attribute="value"] parts, which is all the modules under test use.

/** A text node. */
class FakeText {
  textContent: string;
  parentNode: any = null;
  /** @param text The text. */
  constructor(text: string) {
    this.textContent = text;
  }
}

/** A document fragment: its children move to the parent they are appended to. */
class FakeFragment {
  children: any[] = [];
  /** Appends nodes or strings (as text). */
  append(...nodes: any[]) {
    this.children.push(...nodes.map((node) => (typeof node === "string" ? new FakeText(node) : node)));
  }
}

/**
 * Adds a listener to a fake's listener lists; a `signal` option removes it when aborted.
 * @param listeners The lists by type. @param type The event type. @param listener The listener.
 * @param options The listener options.
 */
function listen(listeners: Record<string, Function[]>, type: string, listener: Function, options?: { signal?: AbortSignal }) {
  if (options?.signal?.aborted) return;
  const list = (listeners[type] ??= []);
  list.push(listener);
  options?.signal?.addEventListener("abort", () => list.splice(list.indexOf(listener), 1));
}

/** Errors thrown by listeners during `dispatchEvent`, which a browser reports instead of throwing to the dispatcher. */
export const reportedErrors = [];

/** Creates elements, fragments and text nodes for the fakes, and takes document-level listeners. */
export const fakeDocument: any = {
  listeners: {},
  /** The element `focus()` was last called on, or null once it left the page. A browser gives the body then. */
  get activeElement() { return this.focused?.isConnected ? this.focused : null; },
  /** No element is attached to the fake document, so document queries find nothing. */
  querySelectorAll: (): never[] => [],
  /** Adds a document-level listener. */
  addEventListener(type: string, listener: Function, options?: { signal?: AbortSignal }) { listen(this.listeners, type, listener, options); },
  /** Calls the document-level listeners of a type. */
  dispatch(type: string, event: any) { (this.listeners[type] ?? []).forEach((listener) => listener(event)); },
  /** Creates an element without attributes. */
  createElement: (tag: string): FakeElement => new FakeElement({}, [], tag),
  /** Creates an empty fragment. */
  createDocumentFragment: (): FakeFragment => new FakeFragment(),
  /** Creates a text node. */
  createTextNode: (text: string): FakeText => new FakeText(text),
};

/**
 * Whether an element matches a selector list whose parts are an optional tag name followed by [attribute] or [attribute="value"] parts.
 * @param element The element. @param selector The selector list.
 */
const matches = (element: FakeElement, selector: string): boolean => selector.split(",").some((part) => {
  const tag = /^\s*([a-z]+)/i.exec(part)?.[1];
  const conditions = [...part.matchAll(/\[([\w-]+)(?:="([^"]*)")?\]/g)];
  return (!tag || element.tagName === tag.toUpperCase())
    && conditions.every(([, name, value]) => element.attributes.has(name) && (value === undefined || element.attributes.get(name) === value));
});

/** A minimal element: attributes, child nodes, text, listeners; selectors match descendants by tag and [attribute]. */
class FakeElement {
  tagName: string;
  attributes: Map<string, string>;
  children: any[];
  parentNode: any;
  removed?: boolean;
  listeners: Record<string, Function[]>;
  ownerDocument: any;
  /**
   * @param attributes The attributes. @param children Child elements (the array is kept and owned).
   * @param tag The tag name.
   */
  constructor(attributes: Record<string, string> = {}, children: any[] = [], tag: string = "div") {
    this.tagName = tag.toUpperCase();
    this.attributes = new Map(Object.entries(attributes));
    this.children = children;
    this.parentNode = null;
    this.listeners = {};
    this.ownerDocument = fakeDocument;
    for (const child of children) child.parentNode = this;
  }
  getAttribute(name: string) { return this.attributes.has(name) ? this.attributes.get(name) : null; }
  setAttribute(name: string, value: unknown) { this.attributes.set(name, String(value)); }
  hasAttribute(name: string) { return this.attributes.has(name); }
  removeAttribute(name: string) { this.attributes.delete(name); }
  /** False once this element or an ancestor was removed; elements a test never removes count as in the page. */
  get isConnected() {
    for (let element: any = this; element; element = element.parentNode) if (element.removed) return false;
    return true;
  }
  /** The concatenated text of the child nodes; setting it replaces them with one text node. */
  get textContent() { return this.children.map((child) => child.textContent ?? "").join(""); }
  set textContent(text) { this.replaceChildren(String(text)); }
  /** Appends nodes, strings (as text) and the children of fragments. */
  append(...nodes: any[]) {
    for (const node of nodes) {
      const added = typeof node === "string" ? [new FakeText(node)] : node instanceof FakeFragment ? node.children.splice(0) : [node];
      for (const child of added) {
        child.parentNode = this;
        child.removed = false;
        this.children.push(child);
      }
    }
  }
  /** Removes every child node from the page, then appends the given ones. */
  replaceChildren(...nodes: any[]) {
    for (const child of this.children.splice(0)) if (child instanceof FakeElement) child.removed = true;
    this.append(...nodes);
  }
  /** The element children, in order. */
  get elements() { return this.children.filter((child) => child instanceof FakeElement); }
  /** @returns The matching descendants, in document order. */
  querySelectorAll(selector: string): FakeElement[] {
    const found = [];
    const walk = (element) => element.elements.forEach((child) => {
      if (matches(child, selector)) found.push(child);
      walk(child);
    });
    walk(this);
    return found;
  }
  /** @returns The first matching descendant. */
  querySelector(selector: string): FakeElement | null { return this.querySelectorAll(selector)[0] ?? null; }
  /** @returns This element or the nearest ancestor that matches. */
  closest(selector: string): FakeElement | null {
    for (let element: any = this; element instanceof FakeElement; element = element.parentNode) if (matches(element, selector)) return element;
    return null;
  }
  addEventListener(type: string, listener: Function, options?: { signal?: AbortSignal }) { listen(this.listeners, type, listener, options); }
  dispatch(type: string, event: any) { (this.listeners[type] ?? []).forEach((listener) => listener(event)); }
  /**
   * Dispatches an event as `EventTarget.dispatchEvent` does: to this element's listeners and, when it bubbles, to each ancestor's and the
   * document's. A listener that throws is reported to `reportedErrors` and the others still run.
   * @param event The event. @returns Whether no listener prevented the default.
   */
  dispatchEvent(event: Event): boolean {
    const path = [];
    for (let element: any = this; element instanceof FakeElement; element = element.parentNode) {
      path.push(element);
      if (!event.bubbles) break;
    }
    for (const target of event.bubbles ? [...path, this.ownerDocument] : path) {
      for (const listener of [...(target.listeners[event.type] ?? [])]) {
        try {
          listener(event);
        } catch (error) {
          reportedErrors.push(error);
        }
      }
    }
    return !event.defaultPrevented;
  }
  /** @returns Whether a node is this element or one of its descendants. */
  contains(node: any): boolean {
    for (let current = node; current; current = current.parentNode) if (current === this) return true;
    return false;
  }
  /** Makes this the document's active element when it can take focus: a link with `href`, a button, or an element with `tabindex`. */
  focus() {
    if (this.tagName === "BUTTON" || (this.tagName === "A" && this.hasAttribute("href")) || this.hasAttribute("tabindex")) this.ownerDocument.focused = this;
  }
  /** Removes this element from its parent and from the page. */
  remove() {
    this.parentNode?.children.splice(this.parentNode.children.indexOf(this), 1);
    this.parentNode = null;
    this.removed = true;
  }
  /** Dispatches a click that bubbles through the ancestors to the document, as `HTMLElement.click()` does. */
  click() {
    const event = { type: "click", target: this, button: 0, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } };
    for (let element: any = this; element instanceof FakeElement; element = element.parentNode) element.dispatch("click", event);
    this.ownerDocument.dispatch("click", event);
  }
  /** Dispatches a submit event on this form, as `HTMLFormElement.requestSubmit()` does. */
  requestSubmit() {
    this.dispatch("submit", { type: "submit", target: this, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } });
  }
}

/** A minimal `FormData` over a fake form: the name and value of each named, enabled descendant, in document order. */
export class FakeFormData {
  entries: string[][];
  /** @param form The form. */
  constructor(form: any) {
    this.entries = form.querySelectorAll("[name]").filter((field) => !field.disabled).map((field) => [field.getAttribute("name"), field.value ?? field.getAttribute("value") ?? ""]);
  }
  [Symbol.iterator]() { return this.entries[Symbol.iterator](); }
}

/** `FakeElement` with instances typed `any`, so a test can pass one where the modules take a real element and set members freely. */
const AnyFakeElement = FakeElement as new (attributes?: Record<string, any>, children?: any[], tag?: string) => any;
export { AnyFakeElement as FakeElement };
