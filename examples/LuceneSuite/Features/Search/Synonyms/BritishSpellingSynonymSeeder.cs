using System.Text.Json;

using CMS.DataEngine;

using Heartwood.Indexing;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Synonyms;

namespace Heartwood.Features.Search.Synonyms;

/// <summary>One synonym the seeder creates, in the form the Suite stores it.</summary>
/// <param name="Guid">The synonym's fixed GUID, which makes the creation run once.</param>
/// <param name="IndexName">The index whose searches it expands.</param>
/// <param name="Kind">The stored kind: "twoWay", so each term finds the others.</param>
/// <param name="Terms">The terms as the stored JSON array.</param>
public sealed record SeededSynonym(Guid Guid, string IndexName, string Kind, string Terms);

/// <summary>
/// Creates the British English index's two-way spelling synonyms (colour and color, centre and center, …) on startup when no synonym has
/// their GUID, so a visitor of the British English store who types the US spelling finds the British text, and the other way round. An
/// existing synonym is never changed, so an editor's later edits stay; a deleted one is created again on the next start. Never stops the site
/// from starting: failures are logged.
/// </summary>
/// <param name="synonyms">Reads and saves the synonyms.</param>
/// <param name="logger">Logs the creation and failures.</param>
internal sealed class BritishSpellingSynonymSeeder(IInfoProvider<SynonymInfo> synonyms, ILogger<BritishSpellingSynonymSeeder> logger) : IHostedService
{
    /// <summary>The synonyms: each British spelling the seeded British English text uses or a visitor may type, with its US spelling.</summary>
    public static IReadOnlyList<SeededSynonym> Synonyms { get; } =
    [
        Pair("3f6b8a51-2c4e-4d7a-9b1e-6a0c5d2f8e01", "colour", "color"),
        Pair("3f6b8a51-2c4e-4d7a-9b1e-6a0c5d2f8e02", "grey", "gray"),
        Pair("3f6b8a51-2c4e-4d7a-9b1e-6a0c5d2f8e03", "centre", "center"),
        Pair("3f6b8a51-2c4e-4d7a-9b1e-6a0c5d2f8e04", "centres", "centers"),
        Pair("3f6b8a51-2c4e-4d7a-9b1e-6a0c5d2f8e05", "centring", "centering"),
        Pair("3f6b8a51-2c4e-4d7a-9b1e-6a0c5d2f8e06", "stabilise", "stabilize"),
    ];

    /// <summary>Creates each synonym that no synonym has the GUID of; logs a failure instead of throwing.</summary>
    /// <param name="cancellationToken">Not used: the provider's calls take none.</param>
    /// <returns>A completed task.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var existing = synonyms.Get().Column(nameof(SynonymInfo.SynonymGuid)).GetListResult<Guid>().ToHashSet();
            var missing = Synonyms.Where(synonym => !existing.Contains(synonym.Guid)).ToList();
            foreach (var synonym in missing)
            {
                synonyms.Set(new SynonymInfo
                {
                    SynonymGuid = synonym.Guid,
                    IndexName = synonym.IndexName,
                    Kind = synonym.Kind,
                    Input = string.Empty,
                    Terms = synonym.Terms,
                    PublishedFromUtc = DateTime.UnixEpoch,
                });
            }

            if (missing.Count > 0)
            {
                logger.LogInformation("Created {Count} British spelling synonyms on the {IndexName} index.", missing.Count, HeartwoodMarket.BritishIndexName);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create the British spelling synonyms.");
        }

        return Task.CompletedTask;
    }

    /// <summary>Does nothing.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>A two-way synonym of the British English index between a British and a US spelling.</summary>
    /// <param name="guid">The synonym's fixed GUID.</param>
    /// <param name="british">The British spelling.</param>
    /// <param name="us">The US spelling.</param>
    private static SeededSynonym Pair(string guid, string british, string us) =>
        new(new Guid(guid), HeartwoodMarket.BritishIndexName, "twoWay", JsonSerializer.Serialize(new[] { british, us }));
}
