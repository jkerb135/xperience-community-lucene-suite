using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>One field of a show-only restriction: every result must hold one of the values in it.</summary>
/// <param name="Field">The Lucene field name.</param>
/// <param name="Values">The values, matched exactly and case-sensitively; any one matches.</param>
internal sealed record SuiteShowOnlyRow(string Field, IReadOnlyList<string> Values);

/// <summary>
/// A search's show-only restriction: fixed values of Keyword fields that visitors never see or change. It is enforced like the access filter,
/// through <see cref="SuiteSearchRequest.ShowOnly"/>.
/// </summary>
internal static class SuiteShowOnly
{
    /// <summary>Most fields one restriction may test.</summary>
    public const int MaxFields = 5;

    /// <summary>Most values one field of a restriction may list.</summary>
    public const int MaxValues = 20;

    /// <summary>Longest value, in characters.</summary>
    public const int MaxValueLength = SearchExecutor.MaxTextLength;

    /// <summary>Checks a restriction against the fields of a document type.</summary>
    /// <param name="catalog">The searched document type's catalog.</param>
    /// <param name="rows">The restriction's fields and values; a null row or value list is reported, not thrown on.</param>
    /// <returns>One error per problem, at <c>showOnly</c> for the whole restriction or <c>showOnly[i]</c> for one row, each message naming its field; empty when the restriction is valid.</returns>
    public static List<RuleError> Problems(SuiteDocumentCatalog catalog, IReadOnlyList<SuiteShowOnlyRow?> rows)
    {
        var problems = new List<RuleError>();
        if (rows.Count > MaxFields)
        {
            problems.Add(new("showOnly", $"Show-only may test at most {MaxFields} fields."));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            string path = $"showOnly[{i}]";
            if (rows[i] is not { Field: var field, Values: var values } || string.IsNullOrWhiteSpace(field))
            {
                problems.Add(new(path, "A show-only field name is blank."));
                continue;
            }

            if (!seen.Add(field))
            {
                problems.Add(new(path, $"Show-only field '{field}' is given twice."));
            }

            // A term query cannot match analyzed text, so a Text field (even one with Facet) would hide every result.
            if (catalog.Field(field) is not { ShowOnly: true })
            {
                problems.Add(new(path, $"Show-only field '{field}' is not a Keyword string field of {catalog.DocumentType.Name} or ContentTypeName."));
            }

            if (values is null || values.Count is 0 or > MaxValues)
            {
                problems.Add(new(path, $"Show-only field '{field}' needs 1 to {MaxValues} values."));
            }
            else if (values.Any(value => string.IsNullOrEmpty(value) || value.Length > MaxValueLength))
            {
                problems.Add(new(path, $"Show-only field '{field}' has an empty value or one longer than {MaxValueLength} characters."));
            }
        }

        return problems;
    }

    /// <summary>The query every result of a restricted search must match: each field holds one of its values.</summary>
    /// <param name="rows">The restriction, already checked with <see cref="Problems"/>.</param>
    /// <returns>The query, or null when <paramref name="rows"/> is empty.</returns>
    public static Query? Query(IReadOnlyList<SuiteShowOnlyRow> rows)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        var all = new BooleanQuery();
        foreach (var (field, values) in rows)
        {
            var any = new BooleanQuery();
            foreach (var value in values.Distinct(StringComparer.Ordinal))
            {
                any.Add(new TermQuery(new Term(field, value)), Occur.SHOULD);
            }

            all.Add(any, Occur.MUST);
        }

        return all;
    }
}

/// <summary>Limits of a search stored in the admin, beyond the show-only limits it shares with code searches; the reader, the validator and the editor all use these.</summary>
internal static class StoredSearchLimits
{
    /// <summary>Most visitor filters one search may offer.</summary>
    public const int MaxFilters = 8;

    /// <summary>Most sort options one search may offer besides relevance.</summary>
    public const int MaxSorts = 6;

    /// <summary>Longest filter or sort label, in characters.</summary>
    public const int MaxLabelLength = 100;

    /// <summary>Largest stored definition, in UTF-8 bytes; a larger one is refused before it is parsed.</summary>
    public const int MaxJsonBytes = 64 * 1024;
}
