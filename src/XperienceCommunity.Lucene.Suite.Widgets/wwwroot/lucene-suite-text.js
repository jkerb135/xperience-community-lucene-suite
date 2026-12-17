// Lucene Suite visitor strings of the shipped scripts. Each string is looked up per key in the form's language: the page's `translations`
// option, then the search box form's server strings, then the shipped English. Values are inserted as text or as the caller's nodes; nothing
// is parsed as HTML.
/** The shipped English strings, the last source of every key; the en-US values of the package's LuceneSuiteStrings.resx. */
const ENGLISH = Object.freeze({
    "Suggestions.Available": { "one": "{count} suggestion available", "other": "{count} suggestions available" },
    "Autocomplete.Suggestions": "Suggested searches",
    "Autocomplete.Results": "Results",
    "Autocomplete.DidYouMeanLabel": "Did you mean",
    "Autocomplete.Recent": "Recent searches",
    "Autocomplete.RecentCleared": "Recent searches cleared",
    "DidYouMean": "Did you mean {suggestion}?"
});
/** A named placeholder such as `{count}`. */
const PLACEHOLDER = /\{([a-z]+)\}/g;
/**
 * The placeholder names of a template.
 * @param template The template.
 */
const names = (template) => [...template.matchAll(PLACEHOLDER)].map((match) => match[1]);
/**
 * Whether a value is an object of templates by plural category rather than a template or a function.
 * @param value The value.
 */
const isObject = (value) => typeof value === "object" && value !== null && !Array.isArray(value);
/**
 * Whether a value is a DOM node of this page.
 * @param value The value.
 */
const isNode = (value) => typeof Node === "function" && value instanceof Node;
/**
 * The language of a form: its nearest `lang` (the form's own included), else the document's, else English; canonicalized by `Intl.Locale`.
 * A tag that is not valid BCP 47 is skipped.
 * @param form The form.
 */
function languageOf(form) {
    for (const tag of [form.closest?.("[lang]")?.getAttribute("lang"), form.ownerDocument?.documentElement?.lang]) {
        if (!tag)
            continue;
        try {
            return new Intl.Locale(tag).baseName;
        }
        catch {
            // Not a language tag: the next candidate decides.
        }
    }
    return "en";
}
/**
 * Creates the strings of a form. The form's language and its `data-lucene-suite-strings` attribute are read once; every call resolves its key
 * again, in order: `translations` for the language and then each parent (`de-CH`, then `de`), the attribute, the shipped English. A source
 * whose value does not fit (a template naming other placeholders than the key's, a plural object on another key, a function that throws or
 * returns neither a string nor a Node) is skipped for the next one, with one console warning per source and key. Counts are written with
 * `Intl.NumberFormat` and pick their category with `Intl.PluralRules`, both for the form's language.
 * @param form The form. @param translations The page's translations.
 */
export function createText(form, translations = {}) {
    const lang = languageOf(form);
    const subtags = lang.split("-");
    // The language and its parents, most specific first: de-Latn-CH, de-Latn, de.
    const tags = subtags.map((_, i) => subtags.slice(0, subtags.length - i).join("-").toLowerCase());
    const own = new Map(Object.entries(translations ?? {}).map(([tag, set]) => [tag.toLowerCase(), set]));
    const numbers = new Intl.NumberFormat(lang);
    const plurals = new Intl.PluralRules(lang);
    const warned = new Set();
    /**
     * Warns once per id.
     * @param id What the warning is about. @param message The message. @param error The error, if any.
     */
    const warn = (id, message, error) => {
        if (warned.has(id))
            return;
        warned.add(id);
        console.warn(`Lucene Suite strings: ${message}`, ...(error === undefined ? [] : [error]));
    };
    let server = null;
    const attribute = form.getAttribute("data-lucene-suite-strings");
    if (attribute !== null) {
        try {
            const parsed = JSON.parse(attribute);
            if (isObject(parsed))
                server = parsed;
        }
        catch {
            // Reported below, as a value that is not an object.
        }
        if (!server)
            warn("attribute", "the form's data-lucene-suite-strings is not a JSON object; it is ignored.");
    }
    /**
     * The values of a key, sources in order, with where each came from.
     * @param key The key.
     */
    function* sources(key) {
        for (const tag of tags) {
            const set = own.get(tag);
            if (isObject(set) && Object.hasOwn(set, key))
                yield [`translations["${tag}"]`, set[key]];
        }
        if (server && Object.hasOwn(server, key))
            yield ["data-lucene-suite-strings", server[key]];
        yield ["the shipped English", ENGLISH[key]];
    }
    /**
     * The first fitting source of a key, with the values a template or function gets.
     * @param key The key. @param values The caller's values.
     * @throws {Error} For a key the package ships no string for.
     */
    function resolve(key, values) {
        const english = ENGLISH[key];
        if (english === undefined)
            throw new Error(`Lucene Suite strings: "${key}" is not a string key.`);
        const plural = isObject(english);
        const expected = names((plural ? english.other : english));
        const count = Number(values.count);
        const full = plural ? { ...values, formattedCount: numbers.format(count), category: plurals.select(count) } : { ...values };
        for (const [origin, value] of sources(key)) {
            if (typeof value === "function") {
                let result;
                try {
                    result = value(full);
                }
                catch (error) {
                    warn(`${origin} ${key} function`, `the ${origin} function for "${key}" failed; the next source is used.`, error);
                    continue;
                }
                if (typeof result === "string")
                    return { values: full, text: result };
                if (isNode(result))
                    return { values: full, node: result };
                warn(`${origin} ${key} result`, `the ${origin} function for "${key}" returned neither a string nor a Node; the next source is used.`);
                continue;
            }
            // A plural key's object answers with its category, else its other string; on any other key an object is not a template.
            const template = plural && isObject(value) ? value[full.category] ?? value.other : value;
            if (typeof template === "string") {
                const found = names(template);
                if (found.every((name) => expected.includes(name)) && expected.every((name) => found.includes(name)))
                    return { values: full, template };
            }
            warn(`${origin} ${key} template`, `the ${origin} string for "${key}" must be a template naming ${expected.length === 0 ? "no placeholder" : expected.map((name) => `{${name}}`).join(" and ")}; the next source is used.`);
        }
        throw new Error(`Lucene Suite strings: no source has a string for "${key}".`);
    }
    /**
     * The parts of a template: its text and each placeholder's value (a count in the form's number format) or node.
     * @param template The template. @param values The values. @param nodes Nodes by placeholder.
     */
    const parts = (template, values, nodes) => template.split(PLACEHOLDER).map((part, i) => {
        // split with a capturing group puts the placeholder names at the odd indexes.
        if (i % 2 === 0)
            return part;
        if (Object.hasOwn(nodes, part))
            return nodes[part];
        return String(part === "count" ? values.formattedCount : values[part] ?? "");
    });
    return {
        lang,
        text(key, values = {}) {
            const found = resolve(key, values);
            if (found.node)
                return found.node.textContent ?? "";
            return found.text ?? parts(found.template, found.values, {}).join("");
        },
        node(key, values = {}, nodes = {}) {
            const found = resolve(key, values);
            if (found.node)
                return found.node;
            const fragment = form.ownerDocument.createDocumentFragment();
            if (found.text !== undefined)
                fragment.append(found.text);
            else
                fragment.append(...parts(found.template, found.values, nodes));
            return fragment;
        },
    };
}
