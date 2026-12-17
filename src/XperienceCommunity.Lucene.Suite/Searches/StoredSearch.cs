using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Kentico.Xperience.Lucene.Core;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Searches;

/// <summary>The settings of a search stored in the admin, as its versioned JSON holds them.</summary>
internal sealed class StoredSearchModel
{
    /// <summary>The JSON version this build reads and writes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The JSON version; required.</summary>
    [JsonPropertyName("v")]
    public int Version { get; init; }

    /// <summary>Results per page (1–100); null uses the site's default.</summary>
    public int? PageSize { get; init; }

    /// <summary>Whether searches are recorded in Search reports. Default true.</summary>
    public bool Track { get; init; } = true;

    /// <summary>Which stored fields a hit shows; null for the defaults.</summary>
    public StoredSearchHits? Hits { get; init; }

    /// <summary>The fixed restriction every result must match; null or empty for all documents.</summary>
    public IReadOnlyList<SuiteShowOnlyRow?>? ShowOnly { get; init; }

    /// <summary>The filters visitors get, in display order; null or empty for none.</summary>
    public IReadOnlyList<StoredSearchFilter?>? Filters { get; init; }

    /// <summary>The sort options besides relevance, in display order; null or empty for no sort control.</summary>
    public IReadOnlyList<StoredSearchSort?>? Sorts { get; init; }
}

/// <summary>The stored fields a hit's title, link and summary come from.</summary>
internal sealed class StoredSearchHits
{
    /// <summary>The title field. Default <c>Title</c>.</summary>
    public string? Title { get; init; } = StoredSearch.DefaultTitleField;

    /// <summary>The link field. Default Kentico's <c>Url</c>.</summary>
    public string? Url { get; init; } = BaseDocumentProperties.URL;

    /// <summary>The summary field; null for no summary.</summary>
    public string? Summary { get; init; }
}

/// <summary>One filter visitors get.</summary>
/// <param name="Key">The URL key.</param>
/// <param name="Field">The field's Lucene name.</param>
/// <param name="Kind">One of <see cref="SuiteFilterKinds.Values"/>, <see cref="SuiteFilterKinds.Range"/> or <see cref="SuiteFilterKinds.YesNo"/>.</param>
/// <param name="Label">The heading visitors see; null or empty for the field's display name.</param>
/// <param name="Min">A range's lowest bound; null for none. Range only.</param>
/// <param name="Max">A range's highest bound; null for none. Range only.</param>
internal sealed record StoredSearchFilter(string? Key, string? Field, SuiteFilterKinds Kind, string? Label, decimal? Min, decimal? Max);

/// <summary>One sort option besides relevance.</summary>
/// <param name="Key">The option's URL value.</param>
/// <param name="Field">The field's Lucene name.</param>
/// <param name="Direction">The sort direction.</param>
/// <param name="Label">The option text visitors see; null or empty for the field's display name.</param>
internal sealed record StoredSearchSort(string? Key, string? Field, StoredSortDirection Direction, string? Label);

/// <summary>The direction of a stored sort option.</summary>
internal enum StoredSortDirection
{
    /// <summary>Lowest first.</summary>
    Ascending,

    /// <summary>Highest first.</summary>
    Descending,
}

/// <summary>A stored search's definition, read but not yet checked.</summary>
/// <param name="Model">The settings; null when the JSON could not be read.</param>
/// <param name="Errors">Why it could not be read; empty when <paramref name="Model"/> is set.</param>
internal sealed record StoredSearchRead(StoredSearchModel? Model, IReadOnlyList<RuleError> Errors);

/// <summary>A stored search written as JSON.</summary>
/// <param name="Json">The JSON; null when it could not be written.</param>
/// <param name="Errors">Why it could not be written; empty when <paramref name="Json"/> is set.</param>
internal sealed record StoredSearchWrite(string? Json, IReadOnlyList<RuleError> Errors);

/// <summary>A stored search checked against its index's document catalog.</summary>
/// <param name="Errors">Every problem, by JSON path; empty when the search is valid.</param>
/// <param name="Servable">Whether the search may be served: true unless a problem lies outside the visitor filters and sort options.</param>
/// <param name="Filters">The visitor filters without problems, which a served search offers.</param>
/// <param name="Sorts">The sort options without problems, which a served search offers.</param>
internal sealed record StoredSearchCheck(IReadOnlyList<RuleError> Errors, bool Servable, IReadOnlyList<StoredSearchFilter> Filters, IReadOnlyList<StoredSearchSort> Sorts);

/// <summary>Reads, checks and builds searches stored in the admin; nothing here throws on bad stored data.</summary>
internal static class StoredSearch
{
    /// <summary>The default title field, as on code searches.</summary>
    public const string DefaultTitleField = "Title";

    /// <summary>The URL key of a stored search's sort control.</summary>
    public const string SortKey = "sort";

    /// <summary>The heading of a stored search's sort control.</summary>
    private const string SortHeading = "Sort by";

    /// <summary>Why a definition over <see cref="StoredSearchLimits.MaxJsonBytes"/> is refused.</summary>
    private static readonly string TooLargeMessage = $"Is larger than {StoredSearchLimits.MaxJsonBytes / 1024} KB.";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Writing only: an absent member reads as its default, so nulls are left out.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>
    /// Reads stored JSON. It is refused, with an error, when it is larger than <see cref="StoredSearchLimits.MaxJsonBytes"/> (before parsing), is
    /// not a JSON object, has no version or a version other than <see cref="StoredSearchModel.CurrentVersion"/>, or has a member the model does not know.
    /// </summary>
    /// <param name="json">The stored definition.</param>
    /// <returns>The model, or the errors that prevent reading it.</returns>
    public static StoredSearchRead Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Refused("definition", "Is empty.");
        }

        if (Encoding.UTF8.GetByteCount(json) > StoredSearchLimits.MaxJsonBytes)
        {
            return Refused("definition", TooLargeMessage);
        }

        try
        {
            // The version is read first, so a definition written by a newer build is reported as such rather than as unknown members.
            using (var document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Refused("definition", "Must be an object.");
                }

                if (!document.RootElement.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v))
                {
                    return Refused("v", "Required: the definition version.");
                }

                if (v != StoredSearchModel.CurrentVersion)
                {
                    return Refused("v", v > StoredSearchModel.CurrentVersion
                        ? $"Version {v} is newer than this site reads ({StoredSearchModel.CurrentVersion}); update the Lucene Suite packages."
                        : $"Version {v} is not a definition version.");
                }
            }

            return new(JsonSerializer.Deserialize<StoredSearchModel>(json, Options), []);
        }
        catch (JsonException exception)
        {
            // A syntax error belongs to the whole document; a member error keeps its path ("$.filters[0].kind" → "filters[0].kind").
            return exception.InnerException is JsonException || exception.Path is null or "$"
                ? Refused("definition", "Is not valid JSON or has a member this site does not know.")
                : Refused(exception.Path.TrimStart('$', '.'), "Has the wrong type or is not a known member.");
        }
    }

    /// <summary>
    /// Writes a model as stored JSON that <see cref="Read"/> reads back as the same model: always version <see cref="StoredSearchModel.CurrentVersion"/>,
    /// only the model's own members, without null members or null rows. It is refused, with an error at <c>definition</c>, when the UTF-8 JSON is
    /// larger than <see cref="StoredSearchLimits.MaxJsonBytes"/>, which <see cref="Read"/> would refuse.
    /// </summary>
    /// <param name="model">The settings; its version is ignored.</param>
    /// <returns>The JSON, or the error that prevents storing it.</returns>
    public static StoredSearchWrite Write(StoredSearchModel model)
    {
        string json = JsonSerializer.Serialize(
            new StoredSearchModel
            {
                Version = StoredSearchModel.CurrentVersion,
                PageSize = model.PageSize,
                Track = model.Track,
                Hits = model.Hits,
                ShowOnly = model.ShowOnly?.Where(row => row is not null).ToList(),
                Filters = model.Filters?.Where(row => row is not null).ToList(),
                Sorts = model.Sorts?.Where(row => row is not null).ToList(),
            },
            Options);
        return Encoding.UTF8.GetByteCount(json) > StoredSearchLimits.MaxJsonBytes
            ? new(null, [new RuleError("definition", TooLargeMessage)])
            : new(json, []);
    }

    /// <summary>
    /// Checks a stored search against its index's catalog. Problems in the visitor filters and sort options leave only that row out; every other
    /// problem (page size, hit mapping, show-only restriction) makes the search unservable, so it is never served wider than set up.
    /// </summary>
    /// <param name="model">The settings.</param>
    /// <param name="catalog">The index's catalog: the registered document's, or <see cref="SuiteDocumentCatalog.Fallback"/> without a registration.</param>
    /// <returns>Every problem by JSON path, whether the search is servable, and its rows without problems.</returns>
    public static StoredSearchCheck Check(StoredSearchModel model, SuiteDocumentCatalog catalog)
    {
        var errors = new List<RuleError>();
        bool registered = !ReferenceEquals(catalog, SuiteDocumentCatalog.Fallback);
        if (model.PageSize is < 1 or > SearchExecutor.MaxPageSize)
        {
            errors.Add(new("pageSize", $"Must be 1–{SearchExecutor.MaxPageSize}."));
        }

        CheckHits(model.Hits ?? new(), catalog, registered, errors);

        var showOnly = model.ShowOnly ?? [];
        if (showOnly.Count > 0 && !registered)
        {
            errors.Add(new("showOnly", "Needs this index's document definition; ask a developer to register it for the index's indexing strategy."));
        }
        else
        {
            errors.AddRange(SuiteShowOnly.Problems(catalog, showOnly));
        }

        // Everything so far stops the search; the rows below only drop themselves.
        bool servable = errors.Count == 0;
        var filters = CheckFilters(model.Filters ?? [], catalog, errors);
        var sorts = CheckSorts(model.Sorts ?? [], catalog, errors);
        return new(errors, servable, filters, sorts);
    }

    /// <summary>Builds the search definition of a checked stored search: its valid visitor filters and sort options, by field name.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="catalog">The index's catalog, whose document type the definition is over.</param>
    /// <param name="check">The stored search's check; only its valid rows are declared.</param>
    /// <returns>The definition; problems the filter types themselves find are reported when it is first bound, as for code searches.</returns>
    public static SuiteSearchDefinition Definition(string indexName, SuiteDocumentCatalog catalog, StoredSearchCheck check) =>
        catalog.Invoke(new DefinitionBuilder(indexName, catalog, check));

    /// <summary>
    /// Checks the hit mapping: stored string fields of the registered document that its developer marked for display, or <c>Url</c>; without a
    /// registration, only the defaults.
    /// </summary>
    /// <param name="hits">The mapping.</param>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="registered">Whether the index's strategy has a registered document.</param>
    /// <param name="errors">Receives the problems.</param>
    private static void CheckHits(StoredSearchHits hits, SuiteDocumentCatalog catalog, bool registered, List<RuleError> errors)
    {
        // Only fields the developer marked for display may reach visitors; Url always goes through the safe-link rule.
        bool Allowed(string field) => field == BaseDocumentProperties.URL || (registered && catalog.Field(field) is { HitText: true });

        foreach (var (path, field, required, fallback) in new[]
        {
            ("hits.title", hits.Title, true, (string?)DefaultTitleField),
            ("hits.url", hits.Url, true, BaseDocumentProperties.URL),
            ("hits.summary", hits.Summary, false, null),
        })
        {
            if (string.IsNullOrEmpty(field))
            {
                if (required)
                {
                    errors.Add(new(path, "Required."));
                }
            }
            else if (!registered && field != fallback)
            {
                errors.Add(new(path, "Needs this index's document definition to change; ask a developer to register it for the index's indexing strategy."));
            }
            else if (registered && !Allowed(field))
            {
                errors.Add(new(path, $"{field} is not a text field this index's document definition shows to visitors; ask a developer to mark it for display."));
            }
        }
    }

    /// <summary>Checks the visitor filters, recording each problem at its row.</summary>
    /// <param name="rows">The stored filters.</param>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="errors">Receives the problems.</param>
    /// <returns>The rows without problems, in order.</returns>
    private static List<StoredSearchFilter> CheckFilters(IReadOnlyList<StoredSearchFilter?> rows, SuiteDocumentCatalog catalog, List<RuleError> errors)
    {
        var valid = new List<StoredSearchFilter>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            string path = $"filters[{i}]";
            int before = errors.Count;
            if (rows[i] is not { } row)
            {
                errors.Add(new(path, "Must be an object."));
                continue;
            }

            if (i >= StoredSearchLimits.MaxFilters)
            {
                errors.Add(new(path, $"A search can have up to {StoredSearchLimits.MaxFilters} filters."));
                continue;
            }

            if (SuiteFilterKeys.Problem(row.Key) is { } keyProblem)
            {
                errors.Add(new($"{path}.key", keyProblem));
            }
            else if (row.Key == SortKey)
            {
                errors.Add(new($"{path}.key", "The name is used by the sort options; choose another."));
            }
            else if (!keys.Add(row.Key!))
            {
                errors.Add(new($"{path}.key", $"Another filter already uses the key \"{row.Key}\"."));
            }

            var field = FieldOf(row.Field, catalog, $"{path}.field", errors);
            if (row.Kind is not (SuiteFilterKinds.Values or SuiteFilterKinds.Range or SuiteFilterKinds.YesNo))
            {
                errors.Add(new($"{path}.kind", "Must be values, range or yesNo."));
            }
            else if (field is not null && !field.Allowed.HasFlag(row.Kind))
            {
                errors.Add(new($"{path}.kind", $"{field.DisplayName} does not support this kind of filter."));
            }

            CheckLabel(row.Label, $"{path}.label", errors);
            if (row.Kind != SuiteFilterKinds.Range && (row.Min is not null || row.Max is not null))
            {
                errors.Add(new($"{path}.min", "Only a range filter has bounds."));
            }
            else if (row is { Min: { } min, Max: { } max } && min > max)
            {
                errors.Add(new($"{path}.min", "Must not be above the highest bound."));
            }

            // A bound the field's type cannot hold would make every visitor value clamped to it fail.
            if (row.Kind == SuiteFilterKinds.Range && field is not null)
            {
                CheckBound(row.Min, field.Field.ValueType, $"{path}.min", errors);
                CheckBound(row.Max, field.Field.ValueType, $"{path}.max", errors);
            }

            if (errors.Count == before)
            {
                valid.Add(row);
            }
        }

        return valid;
    }

    /// <summary>Checks that a range bound fits the field's value type, as <see cref="RangeFilter.Fits"/> decides.</summary>
    /// <param name="bound">The stored bound; null for none.</param>
    /// <param name="type">The field's value type.</param>
    /// <param name="path">The bound's JSON path, for the error.</param>
    /// <param name="errors">Receives the problem, stating the limit.</param>
    private static void CheckBound(decimal? bound, SuiteValueType type, string path, List<RuleError> errors)
    {
        if (bound is not { } value || RangeFilter.Fits(type, value))
        {
            return;
        }

        errors.Add(new(path, type switch
        {
            SuiteValueType.Int32 => FormattableString.Invariant($"Must be a whole number between {int.MinValue} and {int.MaxValue}."),
            SuiteValueType.DateTime => FormattableString.Invariant($"Must be a whole number of UTC ticks between {long.MinValue} and {long.MaxValue}."),
            _ => FormattableString.Invariant($"Must be a whole number between {long.MinValue} and {long.MaxValue}."),
        }));
    }

    /// <summary>Checks the sort options, recording each problem at its row.</summary>
    /// <param name="rows">The stored sort options.</param>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="errors">Receives the problems.</param>
    /// <returns>The rows without problems, in order.</returns>
    private static List<StoredSearchSort> CheckSorts(IReadOnlyList<StoredSearchSort?> rows, SuiteDocumentCatalog catalog, List<RuleError> errors)
    {
        var valid = new List<StoredSearchSort>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            string path = $"sorts[{i}]";
            int before = errors.Count;
            if (rows[i] is not { } row)
            {
                errors.Add(new(path, "Must be an object."));
                continue;
            }

            if (i >= StoredSearchLimits.MaxSorts)
            {
                errors.Add(new(path, $"A search can have up to {StoredSearchLimits.MaxSorts} sort options besides relevance."));
                continue;
            }

            if (SuiteFilterKeys.Problem(row.Key) is { } keyProblem)
            {
                errors.Add(new($"{path}.key", keyProblem));
            }
            else if (!keys.Add(row.Key!))
            {
                errors.Add(new($"{path}.key", $"Another sort option already uses the key \"{row.Key}\"."));
            }

            if (FieldOf(row.Field, catalog, $"{path}.field", errors) is { } field && !field.Allowed.HasFlag(SuiteFilterKinds.Sort))
            {
                errors.Add(new($"{path}.field", $"{field.DisplayName} cannot be sorted on."));
            }

            CheckLabel(row.Label, $"{path}.label", errors);
            if (errors.Count == before)
            {
                valid.Add(row);
            }
        }

        return valid;
    }

    /// <summary>Finds a row's field in the catalog.</summary>
    /// <param name="name">The stored field name.</param>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="path">The field's JSON path, for the error.</param>
    /// <param name="errors">Receives the problem.</param>
    /// <returns>The field, or null after recording that it is blank or no longer in the document definition.</returns>
    private static SuiteCatalogField? FieldOf(string? name, SuiteDocumentCatalog catalog, string path, List<RuleError> errors)
    {
        if (string.IsNullOrEmpty(name))
        {
            errors.Add(new(path, "Required."));
            return null;
        }

        var field = catalog.Field(name);
        if (field is null)
        {
            errors.Add(new(path, $"{name} is no longer in this index's document definition. Choose another field or remove this row."));
        }

        return field;
    }

    /// <summary>Checks a label: empty for the field's display name, else 1–100 characters, not blank, without control characters.</summary>
    /// <param name="label">The stored label.</param>
    /// <param name="path">The label's JSON path, for the error.</param>
    /// <param name="errors">Receives the problem.</param>
    private static void CheckLabel(string? label, string path, List<RuleError> errors)
    {
        if (string.IsNullOrEmpty(label))
        {
            return;
        }

        if (label.Length > StoredSearchLimits.MaxLabelLength || string.IsNullOrWhiteSpace(label) || label.Any(char.IsControl))
        {
            errors.Add(new(path, $"Must be 1–{StoredSearchLimits.MaxLabelLength} characters, not blank, without control characters."));
        }
    }

    /// <summary>A read that failed with one error.</summary>
    /// <param name="path">Where.</param>
    /// <param name="message">What.</param>
    /// <returns>The failed read.</returns>
    private static StoredSearchRead Refused(string path, string message) => new(null, [new RuleError(path, message)]);

    /// <summary>Declares a checked stored search's rows on its catalog's document type.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="catalog">The index's catalog, for display names.</param>
    /// <param name="check">The checked search.</param>
    private sealed class DefinitionBuilder(string indexName, SuiteDocumentCatalog catalog, StoredSearchCheck check) : ISuiteDocumentFunc<SuiteSearchDefinition>
    {
        /// <inheritdoc />
        public SuiteSearchDefinition Invoke<TDocument>()
            where TDocument : SuiteDocument, new() =>
            SuiteSearchDefinition<TDocument>.Create(indexName, builder =>
            {
                foreach (var filter in check.Filters)
                {
                    var (type, properties) = filter.Kind switch
                    {
                        SuiteFilterKinds.Range => (typeof(RangeFilter), (object?)new RangeFilterProperties { Min = filter.Min, Max = filter.Max }),
                        SuiteFilterKinds.YesNo => (typeof(BooleanFilter), null),
                        _ => (typeof(FacetFilter), null),
                    };
                    builder.Filter(type, filter.Key!, filter.Field, properties).Label(filter.Key!, LabelOf(filter.Label, filter.Field!));
                }

                if (check.Sorts.Count > 0)
                {
                    var sort = new SortFilterProperties();
                    foreach (var option in check.Sorts)
                    {
                        sort.Option(option.Key!, option.Field!, option.Direction == StoredSortDirection.Descending, LabelOf(option.Label, option.Field!));
                    }

                    builder.Filter(typeof(SortFilter), SortKey, null, sort).Label(SortKey, SortHeading);
                }
            });

        /// <summary>The label visitors see: the stored one, else the field's display name.</summary>
        /// <param name="label">The stored label.</param>
        /// <param name="field">The field's Lucene name, which the check found in the catalog.</param>
        /// <returns>The label.</returns>
        private string LabelOf(string? label, string field) => string.IsNullOrEmpty(label) ? catalog.Field(field)!.DisplayName : label;
    }
}
