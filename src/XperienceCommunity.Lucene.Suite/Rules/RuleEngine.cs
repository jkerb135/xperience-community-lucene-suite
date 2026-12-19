using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>What the engine matches rules against.</summary>
/// <param name="IndexName">Searched index.</param>
/// <param name="Query">Raw query text; normalized by the engine.</param>
/// <param name="Facets">Applied facets: dimension → values.</param>
/// <param name="ContactGroups">
/// Code names of the current contact's contact groups, read on first use, so a search whose rules ask nothing of the visitor never reads them.
/// </param>
/// <param name="NowUtc">Evaluation time for validity windows.</param>
/// <param name="SignedInMember">Whether the visitor is a signed-in member, read on first use.</param>
/// <param name="MemberRoles">Code names of the signed-in member's roles, read on first use; empty without a member.</param>
/// <remarks><see cref="Assumed"/> holds the conditions the query tester treats as met; empty for every other search.</remarks>
internal sealed record RuleInput(
    string IndexName,
    string? Query,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Facets,
    Lazy<IReadOnlySet<string>> ContactGroups,
    DateTime NowUtc,
    Lazy<bool> SignedInMember,
    Lazy<IReadOnlySet<string>> MemberRoles)
{
    /// <summary>
    /// Developers' conditions treated as met without being evaluated: a rule condition of the same type with equal settings matches. Built-in
    /// member conditions are not listed here; they set the simulated member instead.
    /// </summary>
    public IReadOnlyList<RuleTypedEntry> Assumed { get; init; } = [];

    /// <summary>Whether a condition of <paramref name="type"/> with <paramref name="properties"/> is assumed met.</summary>
    /// <param name="type">The condition's type identifier, compared ignoring case.</param>
    /// <param name="properties">The condition's settings, compared as canonical JSON.</param>
    /// <returns>True when an assumed condition has the same type and equal settings.</returns>
    public bool Assumes(string type, JsonElement? properties)
    {
        if (Assumed.Count == 0)
        {
            return false;
        }

        string settings = RuleSerializer.Canonical(properties);
        return Assumed.Any(assumed => string.Equals(assumed.Type, type, StringComparison.OrdinalIgnoreCase) && RuleSerializer.Canonical(assumed.Properties) == settings);
    }

    /// <summary>The input of a search, with the visitor's contact groups and membership read on first use.</summary>
    /// <param name="request">The search; an admin search or a preview is never the visitor's, so it has no contact groups and no member.</param>
    /// <param name="nowUtc">Evaluation time for validity windows.</param>
    /// <param name="services">Resolves <see cref="ContactGroupReader"/> and <see cref="MemberRoleReader"/> on first use.</param>
    /// <returns>
    /// The input; the request's own contact groups, when set, replace the visitor's. An admin search's assumed member conditions make the
    /// visitor a signed-in member with the union of their roles; its other assumed conditions are kept in <see cref="Assumed"/>.
    /// </returns>
    public static RuleInput Of(SuiteSearchRequest request, DateTime nowUtc, IServiceProvider services)
    {
        bool noVisitor = request.IsAdminSearch || request.IsPreview;
        // Only the admin's own searches may assume conditions; a visitor's search never does, whatever its request holds.
        var assumed = request.IsAdminSearch ? request.AssumedConditions ?? [] : [];
        var members = assumed.Where(IsMember).ToList();
        // The query tester's simulated member: signed in, in every role an assumed Member is in role condition names.
        IReadOnlySet<string>? assumedRoles = members.Count > 0 ? members.SelectMany(Roles).ToHashSet(StringComparer.Ordinal) : null;
        return new(
            request.IndexName,
            request.Query,
            request.Facets,
            new Lazy<IReadOnlySet<string>>(() => request.ContactGroups
                ?? (noVisitor ? new HashSet<string>(StringComparer.Ordinal) : services.GetRequiredService<ContactGroupReader>().Get())),
            nowUtc,
            new Lazy<bool>(() => assumedRoles is not null || (!noVisitor && services.GetRequiredService<MemberRoleReader>().SignedIn())),
            new Lazy<IReadOnlySet<string>>(() => assumedRoles
                ?? (noVisitor ? new HashSet<string>(StringComparer.Ordinal) : services.GetRequiredService<MemberRoleReader>().Roles())))
        {
            Assumed = [.. assumed.Where(entry => !IsMember(entry))],
        };
    }

    /// <summary>Whether an assumed condition is a built-in member condition (Signed-in member or Member is in role).</summary>
    /// <param name="entry">The assumed condition.</param>
    /// <returns>True for a member condition.</returns>
    private static bool IsMember(RuleTypedEntry entry) =>
        string.Equals(entry.Type, RulePresets.SignedInMember, StringComparison.OrdinalIgnoreCase)
        || string.Equals(entry.Type, RulePresets.MemberRole, StringComparison.OrdinalIgnoreCase);

    /// <summary>The role code names an assumed Member is in role condition names; none for Signed-in member or unreadable settings.</summary>
    /// <param name="entry">The assumed member condition.</param>
    /// <returns>The non-blank role names.</returns>
    private static IEnumerable<string> Roles(RuleTypedEntry entry) =>
        entry.Properties is { ValueKind: JsonValueKind.Object } properties
        && properties.TryGetProperty("memberRoles", out var roles) && roles.ValueKind == JsonValueKind.Array
            ? roles.EnumerateArray().Where(role => role.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(role.GetString())).Select(role => role.GetString()!)
            : [];
}

/// <summary>A pin after conflict resolution.</summary>
internal sealed record ResolvedPin(Guid ItemGuid, int Position, bool RespectFilters, int RuleId);

/// <summary>User data of one fired rule.</summary>
internal sealed record RuleUserData(int RuleId, JsonElement Data);

/// <summary>The fired rules and their single resolved outcome.</summary>
/// <param name="FiredRuleIds">Fired rules in run order.</param>
/// <param name="Pins">Placed pins ordered by position.</param>
/// <param name="Hides">Hidden items ordered by Guid.</param>
/// <param name="Boosts">Summed, clamped, non-zero boosts ordered by field then value.</param>
/// <param name="UserData">User data in run order.</param>
/// <param name="UnevaluatedRuleIds">
/// Rules that apply to the search but hold a condition or action the engine does not evaluate, by id; they never fire.
/// </param>
internal sealed record RuleOutcome(
    IReadOnlyList<int> FiredRuleIds,
    IReadOnlyList<ResolvedPin> Pins,
    IReadOnlyList<Guid> Hides,
    IReadOnlyList<RuleBoost> Boosts,
    IReadOnlyList<RuleUserData> UserData,
    IReadOnlyList<int> UnevaluatedRuleIds)
{
    /// <summary>Restrictions of the results to a field value, from the fired rules' custom actions, in run order without duplicates.</summary>
    public IReadOnlyList<RuleFilter> Filters { get; init; } = [];

    /// <summary>Rules that applied to the search but were skipped, in the order they were evaluated.</summary>
    public IReadOnlyList<SuiteSkippedRule> Skipped { get; init; } = [];
}

/// <summary>A rule that fired, with what it does to the results.</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Actions">Its built-in actions together with what its custom actions recorded.</param>
/// <param name="Filters">The field-value restrictions its custom actions recorded.</param>
internal sealed record FiredRule(RuleDefinition Rule, RuleActions Actions, IReadOnlyList<RuleFilter> Filters);

/// <summary>Pure, deterministic rule matching and conflict resolution: no I/O, no clock.</summary>
internal static class RuleEngine
{
    /// <summary>
    /// The rules an A/B test variant searches with: without the rules it turns off, and with the disabled rules it turns on enabled. Their
    /// validity windows, priorities and conditions still apply. The given list (the cached rules) is not changed.
    /// </summary>
    /// <param name="rules">The index's rules.</param>
    /// <param name="off">GUIDs of the rules the variant turns off.</param>
    /// <param name="on">GUIDs of the disabled rules the variant turns on.</param>
    /// <returns>The variant's rules; <paramref name="rules"/> itself when the variant changes none.</returns>
    public static IReadOnlyList<RuleDefinition> ForVariant(IReadOnlyList<RuleDefinition> rules, IReadOnlyList<Guid> off, IReadOnlyList<Guid> on) =>
        off.Count == 0 && on.Count == 0
            ? rules
            : [.. rules.Where(rule => !off.Contains(rule.Guid)).Select(rule => on.Contains(rule.Guid) && !rule.Enabled ? rule with { Enabled = true } : rule)];

    /// <summary>Returns the rules that fire for <paramref name="input"/> and their resolved outcome.</summary>
    public static RuleOutcome Evaluate(IEnumerable<RuleDefinition> rules, RuleInput input)
    {
        string query = RuleSerializer.NormalizeText(input.Query);
        Func<RuleQueryCondition, bool> matches = condition => Matches(condition, input, query);

        var fired = new List<RuleDefinition>();
        var unevaluated = new List<int>();
        foreach (var rule in rules)
        {
            if (!Applies(rule, input))
            {
                continue;
            }

            // A rule is evaluated whole or not at all: one with a typed entry never fires on its built-in parts alone.
            if (HasTypedEntries(rule))
            {
                unevaluated.Add(rule.Id);
            }
            else if (Matches(rule, matches))
            {
                fired.Add(rule);
            }
        }

        unevaluated.Sort();
        return Resolve(fired.ConvertAll(rule => new FiredRule(rule, rule.Actions, [])), unevaluated);
    }

    /// <summary>Resolves what the fired rules do together: run order, pin conflicts, hides, summed boosts, user data and filters.</summary>
    /// <param name="fired">The fired rules in any order.</param>
    /// <param name="unevaluated">Rules that apply but were not evaluated, by id, ascending.</param>
    /// <returns>The outcome; rules run by priority, then id.</returns>
    internal static RuleOutcome Resolve(IEnumerable<FiredRule> fired, IReadOnlyList<int> unevaluated)
    {
        var ordered = fired.OrderBy(rule => rule.Rule.Priority).ThenBy(rule => rule.Rule.Id).ToList();
        var hides = new SortedSet<Guid>(ordered.SelectMany(rule => rule.Actions.Hides));
        return new RuleOutcome(
            ordered.ConvertAll(rule => rule.Rule.Id),
            ResolvePins(ordered, hides),
            [.. hides],
            ResolveBoosts(ordered),
            [.. ordered.Where(rule => rule.Actions.UserData is not null).Select(rule => new RuleUserData(rule.Rule.Id, rule.Actions.UserData!.Value))],
            unevaluated)
        {
            Filters = [.. ordered.SelectMany(rule => rule.Filters).Distinct()],
        };
    }

    /// <summary>Whether the rule's groups match when each built-in condition matches as <paramref name="matches"/> says; typed entries are ignored.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="matches">Decides one built-in condition.</param>
    /// <returns>True when the rule has no groups, or any or all of them (as the rule says) match.</returns>
    internal static bool Matches(RuleDefinition rule, Func<RuleQueryCondition, bool> matches)
    {
        // Loops rather than LINQ: this runs for every rule of every search, and lambdas and enumerators allocate.
        var groups = rule.Groups;
        if (groups.Count == 0)
        {
            return true;
        }

        bool any = rule.Match == RuleMatch.Any;
        for (int i = 0; i < groups.Count; i++)
        {
            if (Matches(groups[i], matches) == any)
            {
                return any;
            }
        }

        return !any;
    }

    /// <summary>Whether the rule holds a condition or action that is not built in.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>True when a group has a typed condition or the rule has a typed action.</returns>
    internal static bool HasTypedEntries(RuleDefinition rule)
    {
        if (rule.TypedActions.Count > 0)
        {
            return true;
        }

        for (int i = 0; i < rule.Groups.Count; i++)
        {
            if (rule.Groups[i].Typed.Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the rule is enabled, targets the searched index and is inside its validity window.</summary>
    internal static bool Applies(RuleDefinition rule, RuleInput input) =>
        rule.Enabled
        && string.Equals(rule.IndexName, input.IndexName, StringComparison.OrdinalIgnoreCase)
        && (rule.ValidFromUtc is null || input.NowUtc >= rule.ValidFromUtc)
        && (rule.ValidUntilUtc is null || input.NowUtc < rule.ValidUntilUtc);

    /// <summary>Whether an empty group, or any or all of its built-in conditions (as the group says), match.</summary>
    private static bool Matches(RuleGroup group, Func<RuleQueryCondition, bool> matches)
    {
        var conditions = group.Conditions;
        if (conditions.Count == 0)
        {
            return true;
        }

        bool any = group.Match == RuleMatch.Any;
        for (int i = 0; i < conditions.Count; i++)
        {
            if (matches(conditions[i]) == any)
            {
                return any;
            }
        }

        return !any;
    }

    /// <summary>Whether a built-in condition matches the search.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="input">The search.</param>
    /// <param name="query">The search's query, normalized with <see cref="RuleSerializer.NormalizeText"/>.</param>
    /// <returns>True when its pattern, facets, contact groups and member requirement all match.</returns>
    internal static bool Matches(RuleQueryCondition condition, RuleInput input, string query) =>
        MatchesPattern(condition, query)
        && MatchesFacets(condition.Facets, input.Facets)
        // Checked last, so the contact's groups are read only for a condition that would otherwise match. An empty list never matches,
        // so a rule whose groups were all removed targets nobody rather than every visitor.
        && (condition.ContactGroups is not { } groups || groups.Any(input.ContactGroups.Value.Contains))
        // Likewise last: the member's roles are read only for a role condition, after the cheaper signed-in check.
        && (condition.Member is not { } member
            || (input.SignedInMember.Value && (member.Roles is not { } roles || roles.Any(input.MemberRoles.Value.Contains))));

    /// <summary>Whether every facet value the condition names is applied to the search.</summary>
    /// <param name="facets">The condition's facets.</param>
    /// <param name="applied">The search's applied facets: dimension → values.</param>
    /// <returns>True when each facet's value is among its dimension's applied values, compared ordinally; true without facets.</returns>
    private static bool MatchesFacets(IReadOnlyList<RuleFacet> facets, IReadOnlyDictionary<string, IReadOnlyList<string>> applied)
    {
        for (int i = 0; i < facets.Count; i++)
        {
            if (!applied.TryGetValue(facets[i].Dimension, out var values) || !ContainsOrdinal(values, facets[i].Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="values"/> holds <paramref name="value"/>, compared ordinally.</summary>
    /// <param name="values">The values to search.</param>
    /// <param name="value">The value to find.</param>
    /// <returns>True when found.</returns>
    private static bool ContainsOrdinal(IReadOnlyList<string> values, string value)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (string.Equals(values[i], value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // Query and pattern are both normalized (single spaces, no edges), so whole-word matching is a substring
    // match bounded by a space or the string edge on both sides.
    private static bool MatchesPattern(RuleQueryCondition condition, string query)
    {
        if (condition.Pattern is not { } pattern || condition.Anchoring is null)
        {
            return true;
        }

        var q = query.AsSpan();
        return condition.Anchoring switch
        {
            RuleAnchoring.Is => q.SequenceEqual(pattern),
            RuleAnchoring.StartsWith => q.StartsWith(pattern, StringComparison.Ordinal) && IsWord(q, 0, pattern.Length),
            RuleAnchoring.EndsWith => q.EndsWith(pattern, StringComparison.Ordinal) && IsWord(q, q.Length - pattern.Length, pattern.Length),
            RuleAnchoring.Contains => ContainsWords(q, pattern),
            _ => false,
        };
    }

    private static bool ContainsWords(ReadOnlySpan<char> query, string pattern)
    {
        for (int from = 0; from <= query.Length - pattern.Length;)
        {
            int index = query[from..].IndexOf(pattern, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            if (IsWord(query, from + index, pattern.Length))
            {
                return true;
            }

            from += index + 1;
        }

        return false;
    }

    private static bool IsWord(ReadOnlySpan<char> query, int start, int length) =>
        length > 0
        && (start == 0 || query[start - 1] == ' ')
        && (start + length == query.Length || query[start + length] == ' ');

    private static List<ResolvedPin> ResolvePins(List<FiredRule> fired, SortedSet<Guid> hides)
    {
        var bySlot = new ResolvedPin?[RuleLimits.MaxPosition + 2];
        var pinned = new HashSet<Guid>();
        foreach (var rule in fired)
        {
            // Pins are usually stored in position order already; sorting only when they are not saves an allocation per fired rule.
            foreach (var pin in InPositionOrder(rule.Actions.Pins))
            {
                // Hide beats pin; an earlier rule's placement beats a later rule's position.
                if (hides.Contains(pin.ItemGuid) || pinned.Contains(pin.ItemGuid))
                {
                    continue;
                }

                int slot = pin.Position;
                while (slot <= RuleLimits.MaxPosition && bySlot[slot] is not null)
                {
                    slot++;
                }

                if (slot > RuleLimits.MaxPosition)
                {
                    continue;
                }

                bySlot[slot] = new ResolvedPin(pin.ItemGuid, slot, pin.RespectFilters ?? rule.Actions.PinsRespectFilters, rule.Rule.Id);
                pinned.Add(pin.ItemGuid);
            }
        }

        return [.. bySlot.OfType<ResolvedPin>()];
    }

    /// <summary>The pins ordered by position, ties in stored order.</summary>
    /// <param name="pins">A rule's pins.</param>
    /// <returns><paramref name="pins"/> itself when already in order; otherwise a sorted copy.</returns>
    private static IEnumerable<RulePin> InPositionOrder(IReadOnlyList<RulePin> pins)
    {
        for (int i = 1; i < pins.Count; i++)
        {
            if (pins[i].Position < pins[i - 1].Position)
            {
                return pins.OrderBy(pin => pin.Position);
            }
        }

        return pins;
    }

    private static List<RuleBoost> ResolveBoosts(List<FiredRule> fired)
    {
        var sums = new Dictionary<(string Field, string Value), int>();
        foreach (var boost in fired.SelectMany(rule => rule.Actions.Boosts))
        {
            sums[(boost.Field, boost.Value)] = sums.GetValueOrDefault((boost.Field, boost.Value)) + boost.Strength;
        }

        return
        [
            .. sums
                .Select(sum => new RuleBoost(sum.Key.Field, sum.Key.Value, Math.Clamp(sum.Value, -RuleLimits.MaxStrength, RuleLimits.MaxStrength)))
                .Where(boost => boost.Strength != 0)
                .OrderBy(boost => boost.Field, StringComparer.Ordinal)
                .ThenBy(boost => boost.Value, StringComparer.Ordinal),
        ];
    }
}
