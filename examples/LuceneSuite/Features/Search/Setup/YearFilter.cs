using System.Globalization;

using Heartwood.Features.Search.Setup;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: RegisterSearchFilter(YearFilter.Identifier, typeof(YearFilter), "Year")]

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// Heartwood's own filter type: <c>year=2026</c> keeps documents whose date field falls in that calendar year (UTC).
/// Declared on a <see cref="DateTime"/> field, for example the journal's publication date.
/// </summary>
public sealed class YearFilter : SearchFilterType<int, NoFilterProperties>
{
    /// <summary>Filter type identifier.</summary>
    public const string Identifier = "Heartwood.Year";

    /// <summary>Earliest year accepted.</summary>
    private const int MinYear = 1900;

    /// <summary>Latest year accepted.</summary>
    private const int MaxYear = 2100;

    /// <summary>Requires a single-valued <see cref="DateTime"/> number field.</summary>
    /// <param name="declaration">The filter's declaration.</param>
    /// <param name="errors">Receives one sentence per problem.</param>
    public override void Validate(SearchFilterDeclaration<NoFilterProperties> declaration, ICollection<string> errors)
    {
        if (declaration.Field is not { Kind: SuiteFieldKind.Number, ValueType: SuiteValueType.DateTime, MultiValued: false })
        {
            errors.Add($"Filter \"{declaration.Name}\" needs a single-valued DateTime field.");
        }
    }

    /// <summary>Binds the first value as a four-digit year from 1900 to 2100.</summary>
    /// <param name="declaration">The filter's declaration.</param>
    /// <param name="raw">The request values; the first one is used.</param>
    /// <param name="value">The year when it binds.</param>
    /// <returns>False for anything else, so the filter adds nothing.</returns>
    public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out int value) =>
        int.TryParse(raw[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= MinYear and <= MaxYear;

    /// <summary>Keeps documents from January 1 of <paramref name="value"/> up to, not including, January 1 of the next year (UTC).</summary>
    /// <param name="declaration">The filter's declaration.</param>
    /// <param name="value">The bound year.</param>
    /// <returns>A long range on the field's UTC ticks, the way the Suite indexes dates.</returns>
    public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, int value) =>
        new()
        {
            Filters =
            [
                SuiteFilter.LongRange(declaration.Field!.Name,
                    new DateTime(value, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks,
                    new DateTime(value + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks,
                    maxInclusive: false)
            ]
        };
}
