using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Lucene.Core;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;

namespace XperienceCommunity.Lucene.Suite.Admin.Searches;

/// <summary>The search editor form: native fields for the settings, custom components for the rows, the sample and the status.</summary>
[FormCategory(Label = "{$lucenesuite.admin.searches.category.search$}", Order = 1)]
[FormCategory(Label = "{$lucenesuite.admin.searches.category.results$}", Order = 10)]
[FormCategory(Label = "{$lucenesuite.admin.searches.field.showonly$}", Order = 20)]
[FormCategory(Label = "{$lucenesuite.admin.searches.field.filters$}", Order = 30)]
[FormCategory(Label = "{$lucenesuite.admin.searches.field.sort$}", Order = 40)]
public sealed class SearchEditModel
{
    /// <summary>Display only: the messages above the form. Never mapped to or from the stored search.</summary>
    [SearchStatusComponent(Order = 0)]
    public string? Status { get; set; }

    /// <summary>The name search widgets pick the search by.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.searches.field.name.required$}")]
    [MaxLengthValidationRule(SearchDefinitionInfo.SearchNameMaxLength)]
    [TextInputComponent(Label = "{$lucenesuite.admin.searches.field.name$}", Order = 2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Results per page; required, so the stored search never depends on the widgets' site default.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.searches.field.pagesize.required$}")]
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(SearchExecutor.MaxPageSize)]
    [NumberInputComponent(Label = "{$lucenesuite.admin.searches.field.pagesize$}", Order = 3)]
    public int? PageSize { get; set; } = SearchEditMapping.DefaultPageSize;

    /// <summary>Whether searches are recorded in Search reports.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.searches.field.track$}", Order = 4)]
    public bool Track { get; set; } = true;

    /// <summary>The stored field a result's title comes from.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.searches.field.title.required$}")]
    [DropDownComponent(Label = "{$lucenesuite.admin.searches.field.title$}", Order = 11)]
    public string? TitleField { get; set; } = StoredSearch.DefaultTitleField;

    /// <summary>The stored field a result's link comes from.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.searches.field.url.required$}")]
    [DropDownComponent(Label = "{$lucenesuite.admin.searches.field.url$}", Order = 12)]
    public string? UrlField { get; set; } = BaseDocumentProperties.URL;

    /// <summary>The stored field a result's summary comes from; empty for no summary.</summary>
    [DropDownComponent(Label = "{$lucenesuite.admin.searches.field.summary$}", Order = 13)]
    public string? SummaryField { get; set; }

    /// <summary>Display only: the sample results and Preview. Never mapped to or from the stored search.</summary>
    [SearchSampleComponent(Label = "{$lucenesuite.admin.searches.field.sample$}", Order = 14)]
    public string? Sample { get; set; }

    /// <summary>The show-only rows' JSON (array).</summary>
    [SearchShowOnlyComponent(Label = "{$lucenesuite.admin.searches.field.showonly$}", Order = 21)]
    public string ShowOnly { get; set; } = "[]";

    /// <summary>The visitor filters' JSON (array); keys are derived on save, never typed.</summary>
    [SearchFiltersComponent(Label = "{$lucenesuite.admin.searches.field.filters$}", Order = 31)]
    public string Filters { get; set; } = "[]";

    /// <summary>The sort options' JSON (array); keys are derived on save, never typed.</summary>
    [SearchSortsComponent(Label = "{$lucenesuite.admin.searches.field.sortoptions$}", Order = 41)]
    public string Sorts { get; set; } = "[]";

    /// <summary>The stored row's LastModified when the form was loaded; a mismatch at save means someone else changed the search.</summary>
    [RuleHiddenComponent(Order = 50)]
    public string? LoadedVersion { get; set; }
}

/// <summary>The stored fields of a search, decoupled from <see cref="SearchDefinitionInfo"/> (which needs a running Kentico instance).</summary>
/// <param name="Id">Primary key; 0 for an unsaved search.</param>
/// <param name="Name">The search name.</param>
/// <param name="Definition">The stored JSON, as written.</param>
/// <param name="LastModified">Last change, the concurrency token.</param>
internal sealed record StoredSearchRow(int Id, string Name, string Definition, DateTime LastModified)
{
    /// <summary>Reads the stored fields of a row.</summary>
    /// <param name="info">The row.</param>
    /// <returns>Its stored fields.</returns>
    public static StoredSearchRow From(SearchDefinitionInfo info) => new(info.SearchDefinitionID, info.SearchName, info.Definition, info.LastModified);
}

/// <summary>An edited search mapped, written, read back and checked, exactly as it would be stored.</summary>
/// <param name="Model">The model read back from <paramref name="Json"/>; null when the form could not be written.</param>
/// <param name="Json">The JSON a save stores; null when the form could not be written.</param>
/// <param name="Check">The check of <paramref name="Model"/> against the index's catalog; null when the form could not be written.</param>
/// <param name="Errors">Every problem by JSON path; empty when the search may be saved.</param>
internal sealed record SearchDraft(StoredSearchModel? Model, string? Json, StoredSearchCheck? Check, IReadOnlyList<RuleError> Errors)
{
    /// <summary>Whether the runtime would serve the search: written, servable and with a page size.</summary>
    public bool Servable => Check is { Servable: true } && Model is { PageSize: not null };
}

/// <summary>How a stored search fares at runtime, as the listing shows it.</summary>
internal enum SearchStatus
{
    /// <summary>Served as set up.</summary>
    Active,

    /// <summary>Served without the visitor filters or sort options that have problems.</summary>
    NeedsAttention,

    /// <summary>Not served: unreadable, or a problem in the page size, result fields or show-only rows.</summary>
    NotServed,

    /// <summary>Not served: a search declared in code has the same name.</summary>
    Shadowed,
}

/// <summary>A stored search as the listing's columns show it; plain text.</summary>
/// <param name="Shows">The show-only values, or "All documents".</param>
/// <param name="Status">The status text.</param>
internal sealed record SearchSummary(string Shows, string Status);

/// <summary>Maps between the stored search and <see cref="SearchEditModel"/>, derives URL keys and works out the status.</summary>
internal static partial class SearchEditMapping
{
    /// <summary>Results per page of a new search.</summary>
    public const int DefaultPageSize = 10;

    /// <summary>Longest derived URL key, the key rule's limit.</summary>
    private const int MaxKeyLength = 40;

    /// <summary>How the form holds a date bound.</summary>
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Version token compared at save (round-trip format of LastModified).</summary>
    /// <param name="row">Stored search.</param>
    /// <returns>The token.</returns>
    public static string VersionOf(StoredSearchRow row) => row.LastModified.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>True when the row changed after the form loaded it (or the form carries no version).</summary>
    /// <param name="loadedVersion">Token the form loaded with.</param>
    /// <param name="stored">The row as it is now.</param>
    /// <returns>Whether saving would overwrite someone else's change.</returns>
    public static bool IsStale(string? loadedVersion, StoredSearchRow stored) => loadedVersion != VersionOf(stored);

    /// <summary>The form values of a stored search; an unreadable definition loads only the name and version.</summary>
    /// <param name="row">Stored search.</param>
    /// <param name="read">The row's definition as <see cref="StoredSearch.Read"/> read it.</param>
    /// <param name="catalog">The page index's catalog, which tells the date fields, whose bounds the form holds as dates.</param>
    /// <returns>The form model.</returns>
    public static SearchEditModel FromStored(StoredSearchRow row, StoredSearchRead read, SuiteDocumentCatalog catalog)
    {
        if (read.Model is not { } model)
        {
            return new SearchEditModel { Name = row.Name, PageSize = null, LoadedVersion = VersionOf(row) };
        }

        // Rows are shown as the writer writes them, so the components get the stored names, enum casing and keys.
        string written = StoredSearch.Write(model).Json ?? "{}";
        var hits = model.Hits ?? new StoredSearchHits();
        return new SearchEditModel
        {
            Name = row.Name,
            PageSize = model.PageSize,
            Track = model.Track,
            TitleField = hits.Title,
            UrlField = hits.Url,
            SummaryField = hits.Summary,
            ShowOnly = Member(written, "showOnly"),
            Filters = WithDates(Member(written, "filters"), catalog),
            Sorts = Member(written, "sorts"),
            LoadedVersion = VersionOf(row),
        };
    }

    /// <summary>
    /// Maps the form to a stored model, derives the URL keys, writes it with <see cref="StoredSearch.Write"/>, reads it back with
    /// <see cref="StoredSearch.Read"/> and checks it with <see cref="StoredSearch.Check"/>: the same steps for saving, validating and Preview.
    /// </summary>
    /// <param name="form">The form values.</param>
    /// <param name="previous">The stored model being edited, whose rows keep their keys while their fields are unchanged; null for a new search.</param>
    /// <param name="catalog">The page index's catalog.</param>
    /// <returns>The written search and its check, or the problems that prevent writing it.</returns>
    public static SearchDraft Prepare(SearchDraftArguments form, StoredSearchModel? previous, SuiteDocumentCatalog catalog)
    {
        var mapped = Map(form, catalog);
        if (mapped.Model is not { } model)
        {
            return new(null, null, null, mapped.Errors);
        }

        var written = StoredSearch.Write(WithKeys(model, previous));
        if (written.Json is not { } json)
        {
            return new(null, null, null, written.Errors);
        }

        var read = StoredSearch.Read(json);
        if (read.Model is not { } stored)
        {
            return new(null, null, null, read.Errors);
        }

        var check = StoredSearch.Check(stored, catalog);
        // The stored model allows no page size (the widgets' site default), but the editor requires one.
        IReadOnlyList<RuleError> errors = stored.PageSize is null ? [new RuleError("pageSize", LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.pagesize.missing")), .. check.Errors] : check.Errors;
        return new(stored, json, check, errors);
    }

    /// <summary>The form's values as command arguments, for saving through the same steps as the commands.</summary>
    /// <param name="model">The bound form.</param>
    /// <returns>The arguments.</returns>
    public static SearchDraftArguments ToArguments(SearchEditModel model) => new()
    {
        Name = model.Name,
        PageSize = model.PageSize,
        Track = model.Track,
        TitleField = model.TitleField,
        UrlField = model.UrlField,
        SummaryField = model.SummaryField,
        ShowOnly = model.ShowOnly,
        Filters = model.Filters,
        Sorts = model.Sorts,
    };

    /// <summary>
    /// Gives every filter row and sort option a URL key. A row keeps the key it brought when the previous model has a row with that key on the
    /// same field (so bookmarked URLs keep working); any other row gets <see cref="DeriveKey"/>. Filters and sort options are keyed separately.
    /// </summary>
    /// <param name="model">The model; its keys are only kept when proven.</param>
    /// <param name="previous">The stored model being edited, or null.</param>
    /// <returns>The model with every row keyed.</returns>
    public static StoredSearchModel WithKeys(StoredSearchModel model, StoredSearchModel? previous) => new()
    {
        Version = model.Version,
        PageSize = model.PageSize,
        Track = model.Track,
        Hits = model.Hits,
        ShowOnly = model.ShowOnly,
        Filters = Keyed(model.Filters, previous?.Filters, row => row.Key, row => row.Field, (row, key) => row with { Key = key }),
        Sorts = Keyed(model.Sorts, previous?.Sorts, row => row.Key, row => row.Field, (row, key) => row with { Key = key }),
    };

    /// <summary>
    /// A URL key for a row on <paramref name="field"/>: the field name in lower case with each run of other characters turned into "-", starting
    /// with a letter ("f-" is put in front otherwise), cut to 40 characters; "-2", "-3"… is appended while it is taken, reserved by the Suite's
    /// page search or is "sort".
    /// </summary>
    /// <param name="field">The row's field name; null or empty gives "f".</param>
    /// <param name="taken">Keys already used by the other rows.</param>
    /// <returns>A key that follows the key rule and is not in <paramref name="taken"/>.</returns>
    public static string DeriveKey(string? field, IReadOnlySet<string> taken)
    {
        string slug = NonKeyCharacters().Replace((field ?? string.Empty).ToLowerInvariant(), "-").Trim('-');
        if (slug.Length == 0 || !char.IsAsciiLetterLower(slug[0]))
        {
            slug = ("f-" + slug).TrimEnd('-');
        }

        string candidate = Cut(slug, MaxKeyLength);
        for (int n = 2; !Usable(candidate) || taken.Contains(candidate); n++)
        {
            string suffix = $"-{n.ToString(CultureInfo.InvariantCulture)}";
            candidate = Cut(slug, MaxKeyLength - suffix.Length) + suffix;
        }

        return candidate;
    }

    /// <summary>The status of a stored search, by precedence: shadowed by code, then not served, then needs attention, else active.</summary>
    /// <param name="name">The search name.</param>
    /// <param name="read">The definition as <see cref="StoredSearch.Read"/> read it.</param>
    /// <param name="check">The check of the read model; null when it could not be read.</param>
    /// <param name="code">The names declared in code.</param>
    /// <returns>The status.</returns>
    public static SearchStatus StatusOf(string? name, StoredSearchRead read, StoredSearchCheck? check, SuiteCodeSearchNames code) =>
        name is not null && code.Names.Contains(name) ? SearchStatus.Shadowed
        : read.Model is null || check is not { Servable: true } ? SearchStatus.NotServed
        : check.Errors.Count > 0 ? SearchStatus.NeedsAttention
        : SearchStatus.Active;

    /// <summary>The listing text of a status.</summary>
    /// <param name="status">The status.</param>
    /// <returns>"Active", "Needs attention", "Not served" or "Shadowed by code".</returns>
    public static string Text(SearchStatus status) => status switch
    {
        SearchStatus.Shadowed => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.status.shadowed"),
        SearchStatus.NotServed => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.status.notserved"),
        SearchStatus.NeedsAttention => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.status.needsattention"),
        _ => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.status.active"),
    };

    /// <summary>The listing's columns for one stored row; never throws on a bad definition.</summary>
    /// <param name="name">The search name.</param>
    /// <param name="json">The stored definition.</param>
    /// <param name="catalog">The page index's catalog, read once per page load.</param>
    /// <param name="code">The names declared in code.</param>
    /// <returns>The column texts; an unreadable definition shows only its status.</returns>
    public static SearchSummary Summarize(string? name, string? json, SuiteDocumentCatalog catalog, SuiteCodeSearchNames code)
    {
        var read = StoredSearch.Read(json);
        var check = read.Model is { } checkedModel ? StoredSearch.Check(checkedModel, catalog) : null;
        string status = Text(StatusOf(name, read, check, code));
        if (read.Model is not { } model)
        {
            return new(string.Empty, status);
        }

        var values = (model.ShowOnly ?? []).SelectMany(row => row?.Values ?? []).Where(value => !string.IsNullOrEmpty(value)).ToList();
        return new(values.Count == 0 ? LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.shows.all") : string.Join(", ", values), status);
    }

    /// <summary>
    /// The result fields the admin may show: the draft's mapping when it passes the check, else the default mapping (Title, Url, no summary),
    /// so no field outside the catalog's allow-list reaches the admin.
    /// </summary>
    /// <param name="draft">The checked draft.</param>
    /// <returns>The title, link and summary fields.</returns>
    public static (string Title, string Url, string? Summary) HitFields(SearchDraft draft) =>
        draft is { Model.Hits: { Title: { } title, Url: { } url } hits, Check: { } check } && !check.Errors.Any(error => error.Path.StartsWith("hits.", StringComparison.Ordinal))
            ? (title, url, string.IsNullOrEmpty(hits.Summary) ? null : hits.Summary)
            : (StoredSearch.DefaultTitleField, BaseDocumentProperties.URL, null);

    /// <summary>A hit as the admin shows it: only the given fields, and the link only when it is safe.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="fields">The allowed title, link and summary fields.</param>
    /// <returns>The view.</returns>
    public static SearchHitView View(SuiteSearchHit hit, (string Title, string Url, string? Summary) fields)
    {
        string? First(string? field) =>
            field is not null && hit.Fields.TryGetValue(field, out var values) ? values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) : null;

        return new(First(fields.Title) ?? hit.ItemGuid?.ToString() ?? string.Empty, SafeLink(First(fields.Url)), First(fields.Summary));
    }

    /// <summary>
    /// Keeps only links a browser may follow from the admin: a root-relative path (not "//" or "/\", which browsers treat as another host) or an
    /// absolute http or https URL. Kentico's "~/" form becomes a root path; a value with a control character or a leading or trailing space is refused.
    /// </summary>
    /// <param name="value">The stored link.</param>
    /// <returns>The link, or null when missing or unsafe.</returns>
    public static string? SafeLink(string? value)
    {
        if (value is not null && value.StartsWith("~/", StringComparison.Ordinal))
        {
            value = value[1..];
        }

        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value[0] == ' ' || value[^1] == ' ')
        {
            return null;
        }

        if (value.StartsWith('/'))
        {
            return value.Length > 1 && value[1] is '/' or '\\' ? null : value;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri.AbsoluteUri : null;
    }

    /// <summary>Builds the stored JSON shape from the form and reads it with <see cref="StoredSearch.Read"/>, so names, kinds and unknown members follow one rule.</summary>
    /// <param name="form">The form values.</param>
    /// <param name="catalog">The page index's catalog, which tells the date fields.</param>
    /// <returns>The model, or the problems by JSON path.</returns>
    private static StoredSearchRead Map(SearchDraftArguments form, SuiteDocumentCatalog catalog)
    {
        var errors = new List<RuleError>();
        var root = new JsonObject
        {
            ["v"] = StoredSearchModel.CurrentVersion,
            ["pageSize"] = form.PageSize,
            ["track"] = form.Track,
            ["hits"] = new JsonObject
            {
                ["title"] = Blank(form.TitleField),
                ["url"] = Blank(form.UrlField),
                ["summary"] = Blank(form.SummaryField),
            },
        };
        AddRows(root, "showOnly", form.ShowOnly, errors);
        AddRows(root, "filters", form.Filters, errors);
        ReadDates(root["filters"] as JsonArray, catalog, errors);
        AddRows(root, "sorts", form.Sorts, errors);
        return errors.Count > 0 ? new StoredSearchRead(null, errors) : StoredSearch.Read(root.ToJsonString());
    }

    /// <summary>Adds a row component's JSON array to the stored shape.</summary>
    /// <param name="root">The stored shape.</param>
    /// <param name="member">The JSON member.</param>
    /// <param name="json">The component's JSON; blank for no rows.</param>
    /// <param name="errors">Receives the problem when it is not a JSON array.</param>
    private static void AddRows(JsonObject root, string member, string? json, List<RuleError> errors)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            // A repeated member would otherwise throw when the row is first read.
            if (JsonNode.Parse(json, documentOptions: new() { AllowDuplicateProperties = false }) is JsonArray rows)
            {
                root[member] = rows;
                return;
            }
        }
        catch (JsonException)
        {
            // Reported below, like any other value that is not an array.
        }

        errors.Add(new RuleError(member, LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.rows.notalist")));
    }

    /// <summary>Whether a field holds dates, whose range bounds are stored as UTC ticks and edited as ISO dates.</summary>
    /// <param name="field">The catalog's field; null for a field it does not have.</param>
    /// <returns>True for a date field.</returns>
    public static bool IsDate(SuiteCatalogField? field) => field is { Field.ValueType: SuiteValueType.DateTime };

    /// <summary>
    /// The filter rows' JSON for the form: the bounds of ranges on date fields as ISO dates (<c>yyyy-MM-dd</c>), the UTC day each lies in. JavaScript
    /// numbers cannot hold ticks exactly, so ticks stay on the server; only a bound that is no date at all is left as stored, for the save to refuse.
    /// </summary>
    /// <param name="filters">The stored rows' JSON.</param>
    /// <param name="catalog">The page index's catalog.</param>
    /// <returns>The form's JSON.</returns>
    private static string WithDates(string filters, SuiteDocumentCatalog catalog)
    {
        var rows = JsonNode.Parse(filters)!.AsArray();
        ConvertDateBounds(rows, catalog, (_, bound, _) =>
            bound.GetValue<decimal>() is var ticks && decimal.Truncate(ticks) == ticks && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks
                ? new DateTime((long)ticks).ToString(DateFormat, CultureInfo.InvariantCulture)
                : null);
        return rows.ToJsonString();
    }

    /// <summary>
    /// Turns the form's ISO dates back into the ticks a stored range holds: the lowest bound is its day's first tick and the highest, which is
    /// inclusive, its day's last, as for a date a visitor enters.
    /// </summary>
    /// <param name="rows">The filter rows, changed in place; null for none.</param>
    /// <param name="catalog">The page index's catalog.</param>
    /// <param name="errors">Receives a problem at each bound that is not an ISO date or is before the year 1000.</param>
    private static void ReadDates(JsonArray? rows, SuiteDocumentCatalog catalog, List<RuleError> errors) =>
        ConvertDateBounds(rows ?? [], catalog, (path, bound, isMax) =>
        {
            if (DateOnly.TryParseExact(Text(bound), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                // Typing a year reports 0002, 0020 and 0202 before 2026; a limit in such a year would match nothing or everything.
                if (day.Year < 1000)
                {
                    errors.Add(new RuleError(path, LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.rows.year")));
                    return null;
                }

                long first = day.ToDateTime(TimeOnly.MinValue).Ticks;
                return isMax ? first + TimeSpan.TicksPerDay - 1 : first;
            }

            errors.Add(new RuleError(path, LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.rows.date")));
            return null;
        });

    /// <summary>Replaces the bounds of every range filter on a date field.</summary>
    /// <param name="rows">The filter rows, changed in place.</param>
    /// <param name="catalog">The page index's catalog.</param>
    /// <param name="convert">Gives a bound's new value from its JSON path, its value and whether it is the highest; null keeps it as it is.</param>
    private static void ConvertDateBounds(JsonArray rows, SuiteDocumentCatalog catalog, Func<string, JsonNode, bool, JsonNode?> convert)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            // Kinds are read ignoring case.
            if (rows[i] is not JsonObject row || !string.Equals(Text(row["kind"]), "range", StringComparison.OrdinalIgnoreCase)
                || Text(row["field"]) is not { } field || !IsDate(catalog.Field(field)))
            {
                continue;
            }

            foreach (string member in new[] { "min", "max" })
            {
                if (row[member] is { } bound && convert($"filters[{i}].{member}", bound, member == "max") is { } converted)
                {
                    row[member] = converted;
                }
            }
        }
    }

    /// <summary>The text of a JSON string.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The text; null for anything but a string.</returns>
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>One member of written JSON, as JSON.</summary>
    /// <param name="json">JSON written by <see cref="StoredSearch.Write"/>.</param>
    /// <param name="member">The member.</param>
    /// <returns>The member's JSON; "[]" when it is absent.</returns>
    private static string Member(string json, string member) => JsonNode.Parse(json)?[member]?.ToJsonString() ?? "[]";

    /// <summary>Keys the rows of one list; see <see cref="WithKeys"/>.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="rows">The rows; null rows stay null.</param>
    /// <param name="previous">The stored rows being edited, or null.</param>
    /// <param name="key">A row's key.</param>
    /// <param name="field">A row's field.</param>
    /// <param name="withKey">A row with another key.</param>
    /// <returns>The keyed rows; null when <paramref name="rows"/> is null.</returns>
    private static List<T?>? Keyed<T>(IReadOnlyList<T?>? rows, IReadOnlyList<T?>? previous, Func<T, string?> key, Func<T, string?> field, Func<T, string, T> withKey)
        where T : class
    {
        if (rows is null)
        {
            return null;
        }

        var keys = new string?[rows.Count];
        var taken = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is { } row && key(row) is { Length: > 0 } brought && Usable(brought)
                && (previous ?? []).Any(old => old is not null && key(old) == brought && field(old) == field(row)) && taken.Add(brought))
            {
                keys[i] = brought;
            }
        }

        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is { } row && keys[i] is null)
            {
                keys[i] = DeriveKey(field(row), taken);
                taken.Add(keys[i]!);
            }
        }

        return [.. rows.Select((row, i) => row is null ? null : withKey(row, keys[i]!))];
    }

    /// <summary>Whether a key follows the key rule, is not reserved by the Suite's page search and is not the sort control's key.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when a row may use it.</returns>
    private static bool Usable(string key) => SuiteFilterKeys.Problem(key) is null && key != StoredSearch.SortKey;

    /// <summary>The first characters of a key, without a trailing "-".</summary>
    /// <param name="key">The key.</param>
    /// <param name="length">Most characters.</param>
    /// <returns>The cut key.</returns>
    private static string Cut(string key, int length) => key.Length <= length ? key : key[..length].TrimEnd('-');

    /// <summary>A form value as stored: null when blank.</summary>
    /// <param name="value">The form value.</param>
    /// <returns>The value, or null.</returns>
    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Runs of characters a URL key cannot hold.</summary>
    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonKeyCharacters();
}
