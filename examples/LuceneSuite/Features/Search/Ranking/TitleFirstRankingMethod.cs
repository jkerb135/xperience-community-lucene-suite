using Heartwood.Features.Search.Ranking;

using Kentico.Xperience.Admin.Base;

using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Ranking;

[assembly: RegisterRankingMethod<TitleFirstRankingMethod>(TitleFirstRankingMethod.Identifier, "{$heartwood.ranking.titlefirst.name$}",
    Description = "{$heartwood.ranking.titlefirst.description$}", IconName = Icons.ArrowUp)]

namespace Heartwood.Features.Search.Ranking;

/// <summary>
/// Heartwood's own ranking method: the standard ranking plus a strong bonus for each of the visitor's words found in the title, so results whose
/// title matches rank above results that match only in their text. A browse search, without words, keeps the standard ranking.
/// </summary>
public sealed class TitleFirstRankingMethod : RankingMethod
{
    /// <summary>The identifier A/B test variants and index settings store the method under.</summary>
    public const string Identifier = "Heartwood.TitleFirst";

    /// <summary>The index field holding the title.</summary>
    public const string TitleField = "Title";

    /// <summary>Weight of the title bonus, well above the title's weight in the standard ranking.</summary>
    private const float TitleBoost = 10f;

    /// <summary>Returns the standard query, required, with an optional boosted clause per analyzed word of the text on the title field.</summary>
    /// <param name="context">The search.</param>
    /// <param name="cancellationToken">Not used: the query is built without I/O.</param>
    /// <returns>The scoring query; the standard query itself when the text has no words.</returns>
    public override Query Rank(RankingContext context, CancellationToken cancellationToken)
    {
        var title = new BooleanQuery { Boost = TitleBoost };

        // The text is analyzed as the index analyzed the title, so its words match the indexed terms.
        using (var stream = context.Analyzer.GetTokenStream(TitleField, context.Query))
        {
            var term = stream.AddAttribute<ICharTermAttribute>();
            stream.Reset();
            while (stream.IncrementToken())
            {
                title.Add(new TermQuery(new Term(TitleField, term.ToString())), Occur.SHOULD);
            }

            stream.End();
        }

        // The standard query stays required, so the method reorders the standard results and never adds or drops one.
        return title.Clauses.Count == 0 ? context.DefaultQuery : new BooleanQuery
        {
            { context.DefaultQuery, Occur.MUST },
            { title, Occur.SHOULD },
        };
    }
}
