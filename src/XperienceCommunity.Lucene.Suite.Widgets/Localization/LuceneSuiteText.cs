using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Filters;

namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;

/// <summary>
/// The Suite's visitor strings for the current request, as HTML: each key from <c>IStringLocalizer&lt;LuceneSuiteStrings&gt;</c> in the page
/// language's culture, then in the website channel's primary language, then the shipped English. Placeholders are named (<c>{count}</c>,
/// <c>{query}</c>, …); the string and every value are HTML-encoded except values passed as <see cref="IHtmlContent"/>, and counts are written in
/// the page language's number format. The shipped views reach it as <c>Strings</c>; a site's copy of a view gets it with
/// <c>@inject XperienceCommunity.Lucene.Suite.Widgets.Localization.LuceneSuiteText Strings</c>.
/// </summary>
public sealed partial class LuceneSuiteText
{
    /// <summary>Encodes the strings' own text: markup characters only, so translated text keeps its letters and typographic quotes as written.</summary>
    private static readonly HtmlEncoder TextEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    /// <summary>The language of the shipped strings.</summary>
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    /// <summary>The keys of the strings the shipped scripts show, which the search box form hands them.</summary>
    internal static readonly string[] ScriptKeys =
    [
        LuceneSuiteStringKeys.SuggestionsAvailable,
        LuceneSuiteStringKeys.AutocompleteSuggestions,
        LuceneSuiteStringKeys.AutocompleteResults,
        LuceneSuiteStringKeys.AutocompleteDidYouMeanLabel,
        LuceneSuiteStringKeys.AutocompleteRecent,
        LuceneSuiteStringKeys.AutocompleteRecentCleared,
        LuceneSuiteStringKeys.DidYouMean,
    ];

    private readonly IServiceProvider services;
    private readonly IHttpContextAccessor accessor;
    private readonly SuiteCultureReader cultures;
    private readonly ILogger<LuceneSuiteText> logger;

    /// <summary>The culture and key of each invalid string already logged, so each is logged once.</summary>
    private readonly ConcurrentDictionary<(string Culture, string Key), bool> reported = new();

    /// <summary>Creates the text service; one per application.</summary>
    /// <param name="services">The root services, for the localizer outside a request.</param>
    /// <param name="accessor">The current request.</param>
    /// <param name="cultures">The request's cultures.</param>
    /// <param name="logger">Receives each invalid site string once per culture.</param>
    internal LuceneSuiteText(IServiceProvider services, IHttpContextAccessor accessor, SuiteCultureReader cultures, ILogger<LuceneSuiteText> logger) =>
        (this.services, this.accessor, this.cultures, this.logger) = (services, accessor, cultures, logger);

    /// <summary>The string <paramref name="key"/> with its placeholders filled.</summary>
    /// <param name="key">A key from <see cref="LuceneSuiteStringKeys"/> that is not a plural key.</param>
    /// <param name="arguments">The placeholder values by name; an <see cref="IHtmlContent"/> is written as is, an <see cref="int"/> or <see cref="long"/> as a number in the page culture, anything else as encoded text.</param>
    /// <returns>The HTML.</returns>
    /// <exception cref="ArgumentException">When the package ships no string <paramref name="key"/>.</exception>
    /// <remarks>A site string must name exactly the placeholders of the key's shipped English string; one that does not is logged once per culture and key, and the shipped English is used.</remarks>
    public IHtmlContent Text(string key, params (string Name, object? Value)[] arguments) => Render(key, null, arguments);

    /// <summary>The plural string <paramref name="key"/> for <paramref name="count"/>, with <c>{count}</c> and its other placeholders filled.</summary>
    /// <param name="key">A plural base key such as <see cref="LuceneSuiteStringKeys.ResultsCount"/>.</param>
    /// <param name="count">The count, which picks the CLDR plural category of the string's language; a set without that category uses its Other string.</param>
    /// <param name="arguments">The other placeholder values, as in <see cref="Text"/>.</param>
    /// <returns>The HTML.</returns>
    /// <exception cref="ArgumentException">When the package ships no plural string <paramref name="key"/>.</exception>
    /// <remarks>A site string must name exactly the placeholders of the key's shipped English Other string, <c>{count}</c> included; one that does not is logged once per culture and key, and the shipped English is used.</remarks>
    public IHtmlContent Count(string key, long count, params (string Name, object? Value)[] arguments) =>
        Render(key, count, [("count", count), .. arguments]);

    /// <summary>The items joined by <see cref="LuceneSuiteStringKeys.ListSeparator"/>, each encoded, as the value of a <c>{words}</c> placeholder.</summary>
    /// <param name="items">The items, in order.</param>
    /// <returns>The HTML.</returns>
    public IHtmlContent List(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var separator = Text(LuceneSuiteStringKeys.ListSeparator);
        var list = new HtmlContentBuilder();
        foreach (string item in items)
        {
            if (list.Count > 0)
            {
                list.AppendHtml(separator);
            }

            list.Append(item);
        }

        return list;
    }

    /// <summary>The plain text of a string without placeholders, for values that are not HTML: a label or a JSON value.</summary>
    /// <param name="key">A key from <see cref="LuceneSuiteStringKeys"/> that is not a plural key.</param>
    /// <returns>The text, not encoded.</returns>
    /// <exception cref="ArgumentException">When the package ships no string <paramref name="key"/>.</exception>
    internal string Plain(string key)
    {
        var request = cultures.Get(accessor.HttpContext).Request;
        return Find(key, null, request).Template;
    }

    /// <summary>
    /// The filters of a bound search with their labels in the request's language, as the Suite's pages and search endpoints show them. Each
    /// heading, and each option label of a sort or Boolean filter, is the site string whose key is the label as declared, else the label as
    /// declared. A sort declared without <see cref="SortFilterProperties.RelevanceLabel"/> labels its relevance option with
    /// <see cref="LuceneSuiteStringKeys.SortRelevance"/>. Other options, such as facet values, are data and stay as they are.
    /// </summary>
    /// <param name="bound">The bound search, whose definition tells which sorts declare a relevance label.</param>
    /// <param name="filters">The filters, as <see cref="ISuiteSearchBinder.Describe"/> or <see cref="SuiteBoundSearch.Filters"/> give them.</param>
    /// <returns>The filters, in the same order.</returns>
    public IReadOnlyList<SuiteFilterManifestEntry> Filters(SuiteBoundSearch bound, IEnumerable<SuiteFilterManifestEntry> filters)
    {
        ArgumentNullException.ThrowIfNull(bound);
        ArgumentNullException.ThrowIfNull(filters);
        var unlabeled = (bound.Definition?.Filters ?? []).OfType<SearchFilterDeclaration<SortFilterProperties>>()
            .Where(declaration => declaration.Properties.RelevanceLabel is null)
            .Select(declaration => declaration.Name)
            .ToHashSet(StringComparer.Ordinal);

        // Relevance order is the sort option with the empty value.
        string OptionLabel(SuiteFilterManifestEntry entry, SuiteFilterOption option) => option.Value.Length == 0 && unlabeled.Contains(entry.Name)
            ? Plain(LuceneSuiteStringKeys.SortRelevance)
            : Label(option.Label);

        // Sort and Boolean options carry declared labels; other types' options, such as facet values, are data.
        return [.. filters.Select(entry => entry with
        {
            Label = Label(entry.Label),
            Options = entry.Options is { } options && entry.Identifier is SortFilter.Identifier or BooleanFilter.Identifier
                ? [.. options.Select(option => option with { Label = OptionLabel(entry, option) })]
                : entry.Options,
        })];
    }

    /// <summary>
    /// A label the site declared, such as a filter heading or a sort option, in the request's language: the site string whose key is the label
    /// as written, found in the same cultures as the Suite's own strings; the label as written when no culture has one.
    /// </summary>
    /// <param name="label">The label as declared.</param>
    /// <returns>The text, not encoded.</returns>
    internal string Label(string label)
    {
        var localizer = Localizer();
        var request = cultures.Get(accessor.HttpContext).Request;
        return Candidates(request).Select(culture => Ask(localizer, culture, label)).FirstOrDefault(text => text is not null) ?? label;
    }

    /// <summary>
    /// The request's language and the templates of the strings the shipped scripts show, for the search box form's <c>lang</c> and
    /// <c>data-lucene-suite-strings</c> attributes. Each template is found as <see cref="Text"/> and <see cref="Count"/> find theirs, placeholders
    /// left unfilled.
    /// </summary>
    /// <returns>
    /// The request culture's name, or "en" for the invariant culture, whose strings are the shipped English; and a JSON object of each key in <see cref="ScriptKeys"/>: a string, or for a
    /// plural key an object of the lower-case CLDR categories of the language its strings came from that the strings define.
    /// </returns>
    /// <remarks>A site string must name exactly the placeholders of the key's shipped English string, as in <see cref="Text"/> and <see cref="Count"/>; one that does not is logged once per culture and key, and the shipped English is used.</remarks>
    internal (string Language, string Json) Script()
    {
        var request = cultures.Get(accessor.HttpContext).Request;
        var json = new JsonObject();
        foreach (string key in ScriptKeys)
        {
            json[key] = LuceneSuiteStringKeys.Plurals.Contains(key)
                ? PluralTemplates(key, request)
                : JsonValue.Create(Find(key, null, request).Template);
        }

        return (request.Name.Length > 0 ? request.Name : English.Name, json.ToJsonString());
    }

    /// <summary>
    /// Every category template of a plural string, from the first culture of the chain whose strings have its Other template, else the shipped
    /// English. Templates whose placeholders do not fit make the whole key fall back to the shipped English.
    /// </summary>
    /// <param name="key">The plural base key.</param>
    /// <param name="request">The request culture.</param>
    /// <returns>The templates by lower-case CLDR category.</returns>
    private JsonObject PluralTemplates(string key, CultureInfo request)
    {
        var localizer = Localizer();
        foreach (var culture in Candidates(request))
        {
            // A set without an Other template is not the language's set of the key, as in Find, which falls through for such a set.
            if (Ask(localizer, culture, $"{key}.{SuitePluralCategory.Other}") is null)
            {
                continue;
            }

            var templates = Templates(culture, key, name => Ask(localizer, culture, name));
            if (templates.TrueForAll(entry => Fits(entry.Template, key)))
            {
                return Categories(templates);
            }

            Report(culture, key);
            break;
        }

        return Categories(Templates(English, key, LuceneSuiteStrings.ShippedString));
    }

    /// <summary>The templates a lookup has for the categories of a culture's language.</summary>
    /// <param name="culture">The culture whose CLDR categories are looked up.</param>
    /// <param name="key">The plural base key.</param>
    /// <param name="lookup">Finds a template by full key; null when it has none.</param>
    /// <returns>The found templates by category.</returns>
    private static List<(SuitePluralCategory Category, string Template)> Templates(CultureInfo culture, string key, Func<string, string?> lookup) =>
        [.. SuitePluralRules.Categories(culture)
            .Select(category => (Category: category, Template: lookup($"{key}.{category}")))
            .Where(entry => entry.Template is not null)
            .Select(entry => (entry.Category, entry.Template!))];

    /// <summary>A JSON object of templates by lower-case CLDR category, as the browser's <c>Intl.PluralRules</c> names them.</summary>
    /// <param name="templates">The templates.</param>
    /// <returns>The object.</returns>
    private static JsonObject Categories(IEnumerable<(SuitePluralCategory Category, string Template)> templates) =>
        new(templates.Select(entry => KeyValuePair.Create(entry.Category.ToString().ToLowerInvariant(), (JsonNode?)JsonValue.Create(entry.Template))));

    /// <summary>The placeholders the shipped English string of a key names; for a plural key those of its Other string, <c>{count}</c> included.</summary>
    /// <param name="key">The key or plural base key.</param>
    /// <returns>The placeholder names; empty for a key the package ships no string for.</returns>
    private static HashSet<string> ShippedPlaceholders(string key) =>
        Names(LuceneSuiteStrings.ShippedString(key) ?? LuceneSuiteStrings.ShippedString($"{key}.{SuitePluralCategory.Other}") ?? string.Empty);

    /// <summary>The placeholder names a template names.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The names.</returns>
    private static HashSet<string> Names(string template) => [.. Placeholder().Matches(template).Select(match => match.Groups[1].Value)];

    /// <summary>Renders a string or a plural string with its arguments.</summary>
    /// <param name="key">The key or plural base key.</param>
    /// <param name="count">The count of a plural string; null otherwise.</param>
    /// <param name="arguments">The placeholder values, <c>count</c> included for a plural string.</param>
    /// <returns>The HTML.</returns>
    /// <exception cref="ArgumentException">When the package ships no such string.</exception>
    private IHtmlContent Render(string key, long? count, (string Name, object? Value)[] arguments)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(arguments);
        var request = cultures.Get(accessor.HttpContext).Request;
        string template = Find(key, count, request).Template;

        var html = new HtmlContentBuilder();
        int start = 0;
        foreach (Match match in Placeholder().Matches(template))
        {
            html.AppendHtml(TextEncoder.Encode(template[start..match.Index]));
            object? value = Array.Find(arguments, argument => argument.Name == match.Groups[1].Value).Value;
            if (value is IHtmlContent content)
            {
                html.AppendHtml(content);
            }
            else
            {
                html.Append(value switch
                {
                    long number => number.ToString("N0", request),
                    int number => number.ToString("N0", request),
                    _ => value?.ToString(),
                });
            }

            start = match.Index + match.Length;
        }

        return html.AppendHtml(TextEncoder.Encode(template[start..]));
    }

    /// <summary>
    /// The template of a string: from the localizer in the request culture, then in the site default culture unless the request's language is
    /// English, then the shipped English. A site string that does not name exactly the key's placeholders is skipped for the shipped English.
    /// </summary>
    /// <param name="key">The key or plural base key.</param>
    /// <param name="count">The count of a plural string; null otherwise.</param>
    /// <param name="request">The request culture.</param>
    /// <returns>The template and the culture it was found for.</returns>
    /// <exception cref="ArgumentException">When the package ships no such string.</exception>
    private (string Template, CultureInfo Culture) Find(string key, long? count, CultureInfo request)
    {
        var localizer = Localizer();
        foreach (var culture in Candidates(request))
        {
            string? template = count is { } n
                ? Ask(localizer, culture, $"{key}.{SuitePluralRules.Category(culture, n)}") ?? Ask(localizer, culture, $"{key}.{SuitePluralCategory.Other}")
                : Ask(localizer, culture, key);
            if (template is null)
            {
                continue;
            }

            if (Fits(template, key))
            {
                return (template, culture);
            }

            Report(culture, key);
            break;
        }

        string? shipped = count is { } c
            ? LuceneSuiteStrings.ShippedString($"{key}.{SuitePluralRules.Category(English, c)}") ?? LuceneSuiteStrings.ShippedString($"{key}.{SuitePluralCategory.Other}")
            : LuceneSuiteStrings.ShippedString(key);
        return (shipped ?? throw new ArgumentException($"'{key}' is not a Lucene Suite {(count is null ? string.Empty : "plural ")}string key.", nameof(key)), English);
    }

    /// <summary>The localizer of the site's strings: the request's, or the root services' outside a request.</summary>
    /// <returns>The localizer.</returns>
    private IStringLocalizer Localizer() =>
        (accessor.HttpContext?.RequestServices ?? services).GetRequiredService<IStringLocalizer<LuceneSuiteStrings>>();

    /// <summary>The cultures whose site strings are tried, in order: the request culture, then the site default unless the request's language is English.</summary>
    /// <param name="request">The request culture.</param>
    /// <returns>The cultures.</returns>
    private CultureInfo[] Candidates(CultureInfo request)
    {
        var siteDefault = cultures.Get(accessor.HttpContext).SiteDefault;

        // The shipped strings are English, so an English page never takes the site default language's strings.
        return siteDefault is null || IsEnglish(request) || siteDefault.Equals(request) ? [request] : [request, siteDefault];
    }

    /// <summary>Logs a site string with a missing or unknown placeholder, once per culture and key.</summary>
    /// <param name="culture">The culture whose string is invalid.</param>
    /// <param name="key">The key or plural base key.</param>
    private void Report(CultureInfo culture, string key)
    {
        if (reported.TryAdd((culture.Name, key), true))
        {
            logger.LogWarning("Lucene Suite string {Key} for culture {Culture} has a missing or unknown placeholder; the shipped English string is used.", key, culture.Name);
        }
    }

    /// <summary>
    /// A string from <paramref name="localizer"/> in <paramref name="culture"/>: the localizer is asked with <see cref="CultureInfo.CurrentUICulture"/>
    /// set to it, as every <see cref="IStringLocalizer"/> expects, and the current UI culture is restored afterwards.
    /// </summary>
    /// <param name="localizer">The site's localizer.</param>
    /// <param name="culture">The culture.</param>
    /// <param name="key">The full key.</param>
    /// <returns>The string, or null when the localizer has none.</returns>
    private static string? Ask(IStringLocalizer localizer, CultureInfo culture, string key)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = culture;
        try
        {
            var found = localizer[key];
            return found.ResourceNotFound ? null : found.Value;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Whether a site template names exactly the placeholders of its key's shipped English string, none missing and none unknown, as the
    /// shipped scripts require of the same strings.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="key">The key or plural base key.</param>
    /// <returns>True when the template fits.</returns>
    private static bool Fits(string template, string key) => Names(template).SetEquals(ShippedPlaceholders(key));

    /// <summary>Whether a culture's language is English, the language of the shipped strings.</summary>
    /// <param name="culture">The culture.</param>
    /// <returns>True for English cultures.</returns>
    internal static bool IsEnglish(CultureInfo culture) => culture.TwoLetterISOLanguageName == English.TwoLetterISOLanguageName;

    /// <summary>A named placeholder such as <c>{count}</c>.</summary>
    [GeneratedRegex(@"\{([a-z]+)\}")]
    private static partial Regex Placeholder();
}
