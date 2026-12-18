using System.Text.Json;
using System.Text.Json.Serialization;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>A validated search rule: when its condition groups match a search on <paramref name="IndexName"/>, its actions apply.</summary>
/// <param name="Id">Rule id; tie-break after <paramref name="Priority"/>.</param>
/// <param name="IndexName">Kentico Lucene index the rule targets (case-insensitive).</param>
/// <param name="Priority">1 runs first; earlier rules win pin conflicts.</param>
/// <param name="Enabled">Whether the rule can fire.</param>
/// <param name="ValidFromUtc">Inclusive start of the validity window; null is unbounded.</param>
/// <param name="ValidUntilUtc">Exclusive end of the validity window; null is unbounded.</param>
/// <param name="Match">Whether any or all of <paramref name="Groups"/> must match.</param>
/// <param name="Groups">Condition groups; empty fires on every search of the index.</param>
/// <param name="Actions">What the built-in actions do when the rule fires.</param>
/// <param name="TypedActions">Actions of other registered types, or of types no longer registered, in stored order.</param>
internal sealed record RuleDefinition(
    int Id,
    string IndexName,
    int Priority,
    bool Enabled,
    DateTime? ValidFromUtc,
    DateTime? ValidUntilUtc,
    RuleMatch Match,
    IReadOnlyList<RuleGroup> Groups,
    RuleActions Actions,
    IReadOnlyList<RuleTypedEntry> TypedActions)
{
    /// <summary>
    /// Creates a rule from conditions of which any must match: each condition becomes a group of its own, the groups combined with Any, so the
    /// rule fires on exactly the searches it fired on before groups existed.
    /// </summary>
    /// <param name="id">Rule id.</param>
    /// <param name="indexName">Targeted index.</param>
    /// <param name="priority">1 runs first.</param>
    /// <param name="enabled">Whether the rule can fire.</param>
    /// <param name="validFromUtc">Inclusive start; null is unbounded.</param>
    /// <param name="validUntilUtc">Exclusive end; null is unbounded.</param>
    /// <param name="conditions">OR'd conditions; empty fires on every search of the index.</param>
    /// <param name="actions">What the rule does when it fires.</param>
    public RuleDefinition(
        int id,
        string indexName,
        int priority,
        bool enabled,
        DateTime? validFromUtc,
        DateTime? validUntilUtc,
        IReadOnlyList<RuleQueryCondition> conditions,
        RuleActions actions)
        : this(id, indexName, priority, enabled, validFromUtc, validUntilUtc, RuleMatch.Any,
            [.. conditions.Select(condition => new RuleGroup(RuleMatch.All, [condition], []))], actions, [])
    {
    }

    /// <summary>The rule's GUID, which A/B test variants refer to; empty for a rule not read from the database (an unsaved preview).</summary>
    public Guid Guid { get; init; }
}

/// <summary>Whether any or all parts must match.</summary>
public enum RuleMatch
{
    /// <summary>At least one part matches.</summary>
    Any,

    /// <summary>Every part matches.</summary>
    All,
}

/// <summary>A group of conditions; an empty group matches every search.</summary>
/// <param name="Match">Whether any or all of the conditions must match.</param>
/// <param name="Conditions">Built-in conditions.</param>
/// <param name="Typed">Conditions of other registered types, or of types no longer registered, in stored order.</param>
internal sealed record RuleGroup(RuleMatch Match, IReadOnlyList<RuleQueryCondition> Conditions, IReadOnlyList<RuleTypedEntry> Typed);

/// <summary>A stored condition or action that is not built in: its type identifier and its settings as stored.</summary>
/// <param name="Type">The registered identifier, kept as stored even when no type is registered under it.</param>
/// <param name="Properties">The settings object, or null when none was stored.</param>
internal sealed record RuleTypedEntry(string Type, JsonElement? Properties);

/// <summary>Stored rule fields outside the conditions and actions JSON.</summary>
/// <param name="Id">Rule id.</param>
/// <param name="IndexName">Targeted index.</param>
/// <param name="Priority">1 runs first.</param>
/// <param name="Enabled">Whether the rule can fire.</param>
/// <param name="ValidFromUtc">Inclusive start; Unspecified kind is read as UTC.</param>
/// <param name="ValidUntilUtc">Exclusive end; Unspecified kind is read as UTC.</param>
internal sealed record RuleMetadata(int Id, string IndexName, int Priority, bool Enabled, DateTime? ValidFromUtc, DateTime? ValidUntilUtc);

/// <summary>A built-in condition; every present part must match.</summary>
/// <param name="Anchoring">How <paramref name="Pattern"/> is compared; null together with a null pattern means any query.</param>
/// <param name="Pattern">Normalized pattern; null means any query, "" with <see cref="RuleAnchoring.Is"/> means the empty (browse) query.</param>
/// <param name="Facets">Facet pairs that must all be applied.</param>
/// <param name="ContactGroups">
/// Contact group code names of which the current contact must be in at least one; null asks nothing of the visitor, and an empty list never
/// matches. Read from <c>contexts</c> in rules stored as a condition array.
/// </param>
internal sealed record RuleQueryCondition(
    RuleAnchoring? Anchoring,
    string? Pattern,
    IReadOnlyList<RuleFacet> Facets,
    [property: JsonPropertyName("contexts")] IReadOnlyList<string>? ContactGroups)
{
    /// <summary>What the visitor must be as a member; null asks nothing. Only the grouped shape stores it.</summary>
    [JsonIgnore]
    public RuleMember? Member { get; init; }
}

/// <summary>A built-in member condition: the visitor is a signed-in member, optionally in one of the member roles.</summary>
/// <param name="Roles">Member role code names of which the member must have at least one; null asks only for a signed-in member, and an empty list never matches.</param>
internal sealed record RuleMember(IReadOnlyList<string>? Roles);

/// <summary>An applied facet value.</summary>
/// <param name="Dimension">Facet dimension (ordinal).</param>
/// <param name="Value">Facet value (ordinal).</param>
internal sealed record RuleFacet(string Dimension, string Value);

/// <summary>How a pattern is compared with the query, on whole words.</summary>
public enum RuleAnchoring
{
    /// <summary>Same word sequence.</summary>
    Is,

    /// <summary>Query starts with the pattern's words.</summary>
    StartsWith,

    /// <summary>Query ends with the pattern's words.</summary>
    EndsWith,

    /// <summary>Pattern's words appear contiguously in the query.</summary>
    Contains,
}

/// <summary>What a fired rule does.</summary>
/// <param name="Pins">Items placed at fixed 1-based positions.</param>
/// <param name="Hides">Items removed from results.</param>
/// <param name="Boosts">Field/value score adjustments; negative buries.</param>
/// <param name="UserData">Custom JSON object returned with the results.</param>
/// <param name="PinsRespectFilters">Whether pinned items without their own setting must still match the applied facets.</param>
internal sealed record RuleActions(
    IReadOnlyList<RulePin> Pins,
    IReadOnlyList<Guid> Hides,
    IReadOnlyList<RuleBoost> Boosts,
    JsonElement? UserData,
    bool PinsRespectFilters = true);

/// <summary>An item pinned at a 1-based position.</summary>
/// <param name="ItemGuid">Pinned item.</param>
/// <param name="Position">1-based position.</param>
/// <param name="RespectFilters">Whether the item must still match the applied facets; null follows <see cref="RuleActions.PinsRespectFilters"/>.</param>
internal sealed record RulePin(Guid ItemGuid, int Position, bool? RespectFilters = null);

/// <summary>A score adjustment for documents whose field has the value.</summary>
/// <param name="Field">Index field name.</param>
/// <param name="Value">Field value.</param>
/// <param name="Strength">−100..100, not 0; negative buries.</param>
internal sealed record RuleBoost(string Field, string Value, int Strength);

/// <summary>A restriction of the results to documents whose field has the value.</summary>
/// <param name="Field">Index field name.</param>
/// <param name="Value">Field value.</param>
internal sealed record RuleFilter(string Field, string Value);

/// <summary>Size limits enforced by <see cref="RuleSerializer"/> and <see cref="RuleActionBuilder"/>.</summary>
internal static class RuleLimits
{
    /// <summary>Conditions per rule in the shape without groups, and conditions per group.</summary>
    public const int Conditions = 25;

    /// <summary>Condition groups per rule.</summary>
    public const int Groups = 25;

    /// <summary>Characters per normalized pattern.</summary>
    public const int PatternLength = 200;

    /// <summary>Facet pairs per condition.</summary>
    public const int Facets = 10;

    /// <summary>Contact groups per condition.</summary>
    public const int ContactGroups = 20;

    /// <summary>Member roles per condition.</summary>
    public const int MemberRoles = 20;

    /// <summary>Pins per rule.</summary>
    public const int Pins = 300;

    /// <summary>Highest pin position.</summary>
    public const int MaxPosition = 300;

    /// <summary>Hides per rule.</summary>
    public const int Hides = 50;

    /// <summary>Boosts per rule.</summary>
    public const int Boosts = 50;

    /// <summary>Actions of types other than the built-in ones, per rule.</summary>
    public const int TypedActions = 25;

    /// <summary>Filters per rule.</summary>
    public const int Filters = 10;

    /// <summary>Highest absolute boost strength.</summary>
    public const int MaxStrength = 100;

    /// <summary>Characters per boost or filter field name.</summary>
    public const int BoostFieldLength = 100;

    /// <summary>Characters per boost or filter value, facet dimension and facet value.</summary>
    public const int ValueLength = 200;

    /// <summary>Characters per index name.</summary>
    public const int IndexNameLength = 200;

    /// <summary>UTF-8 bytes of the compact userData JSON.</summary>
    public const int UserDataBytes = 1024;

    /// <summary>UTF-8 bytes of the compact settings JSON of one condition or action.</summary>
    public const int PropertiesBytes = 4096;
}
