using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>One-line summaries of stored rule JSON, in either shape, for the rules listing and the query tester.</summary>
internal static class RuleSummaries
{
    // Each side is read on its own, so a placeholder stands in for the other and for the fields outside the JSON.
    private static readonly RuleMetadata Placeholder = new(0, "summary", 1, Publication.Draft);
    private const string PlaceholderActions = """{"userData":{}}""";

    /// <summary>The summary of stored JSON that cannot be read.</summary>
    internal static string Invalid => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.invalid");

    /// <summary>The conditions in words: the first one's sentence and how many more there are across all groups.</summary>
    /// <param name="json">The stored conditions JSON.</param>
    /// <param name="registry">The registered types, which name developers' conditions.</param>
    /// <returns>"Every search" without conditions, such as "Query is 'coffee' +2" with them, or the invalid text for unreadable JSON.</returns>
    public static string Conditions(string? json, RuleTypeRegistry registry)
    {
        if (RuleSerializer.Parse(Placeholder, json, PlaceholderActions).Definition is not { } definition)
        {
            return Invalid;
        }

        var stored = JsonSerializer.Deserialize<RuleSerializer.StoredConditions>(RuleSerializer.Write(definition).Conditions, RuleSerializer.Options)!;
        var conditions = stored.Groups!.SelectMany(group => group!.Conditions!).ToList();
        if (conditions.Count == 0)
        {
            return LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.everysearch");
        }

        string first = Describe(conditions[0]!, registry);
        return conditions.Count == 1 ? first : LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.more", first, conditions.Count - 1);
    }

    /// <summary>The actions in words: counts of the built-in ones, then developers' types by name, then unregistered ones.</summary>
    /// <param name="json">The stored actions JSON.</param>
    /// <param name="registry">The registered types, which name developers' actions.</param>
    /// <returns>Such as "2 pins, 1 boost, Free shipping banner"; "None" without actions; the invalid text for unreadable JSON.</returns>
    public static string Actions(string? json, RuleTypeRegistry registry)
    {
        var parsed = RuleSerializer.Parse(Placeholder, "[]", json);
        if (parsed.Definition is not { } definition)
        {
            return parsed.Errors is [{ Code: var code }] && code == ValidationTexts.NoActions.Code
                ? LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.none")
                : Invalid;
        }

        var parts = new List<string>();
        void Count(int count, string one, string other)
        {
            if (count > 0)
            {
                parts.Add(count == 1 ? LuceneSuiteAdminResources.Get(one) : LuceneSuiteAdminResources.Format(other, count));
            }
        }

        var actions = definition.Actions;
        Count(actions.Pins.Count, "lucenesuite.admin.rules.summary.pins.one", "lucenesuite.admin.rules.summary.pins.other");
        Count(actions.Hides.Count, "lucenesuite.admin.rules.summary.hides.one", "lucenesuite.admin.rules.summary.hides.other");
        Count(actions.Boosts.Count, "lucenesuite.admin.rules.summary.boosts.one", "lucenesuite.admin.rules.summary.boosts.other");
        if (actions.UserData is not null)
        {
            parts.Add(LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.data"));
        }

        var typed = definition.TypedActions.GroupBy(action => registry.Find(RuleTypeKind.Action, action.Type)).ToList();
        foreach (var group in typed.Where(group => group.Key is not null))
        {
            string name = RuleTypes.Name(group.Key!);
            parts.Add(group.Count() == 1 ? name : LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.typed", name, group.Count()));
        }

        Count(typed.Where(group => group.Key is null).Sum(group => group.Count()), "lucenesuite.admin.rules.summary.unknown.one", "lucenesuite.admin.rules.summary.unknown.other");
        return string.Join(", ", parts);
    }

    /// <summary>The action a fired-rule chip shows: "pin", "boost", "hide" or "data", first that applies; null for no built-in actions or invalid JSON, never throws.</summary>
    public static string? PrimaryAction(string? json)
    {
        if (RuleSerializer.Parse(Placeholder, "[]", json).Definition?.Actions is not { } actions)
        {
            return null;
        }

        return actions.Pins.Count > 0 ? "pin"
            : actions.Boosts.Count > 0 ? "boost"
            : actions.Hides.Count > 0 ? "hide"
            : actions.UserData is not null ? "data"
            : null;
    }

    /// <summary>One stored condition in words.</summary>
    /// <param name="condition">The condition as <see cref="RuleSerializer.Write"/> stores it, its settings already checked.</param>
    /// <param name="registry">The registered types.</param>
    /// <returns>Such as "Query is 'coffee'", "Facet Brand is 'Acme'", a developer type's name or "Unknown type 'Acme.Cart'".</returns>
    private static string Describe(RuleSerializer.StoredEntry condition, RuleTypeRegistry registry)
    {
        string type = condition.Type!;
        if (Is(type, RulePresets.QueryText) && Read<QueryTextConditionProperties>(condition) is var text)
        {
            return text.Anchoring switch
            {
                null => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.anyquery"),
                RuleAnchoring.Is when string.IsNullOrEmpty(text.Pattern) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.emptyquery"),
                RuleAnchoring.Is => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.is", text.Pattern),
                RuleAnchoring.StartsWith => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.startswith", text.Pattern),
                RuleAnchoring.EndsWith => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.endswith", text.Pattern),
                _ => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.contains", text.Pattern),
            };
        }

        if (Is(type, RulePresets.Facet) && Read<FacetConditionProperties>(condition) is var facet)
        {
            return LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.facet", facet.Dimension, facet.Value);
        }

        if (Is(type, RulePresets.ContactGroup) && Read<ContactGroupConditionProperties>(condition).ContactGroups is var contactGroups)
        {
            return contactGroups.Count switch
            {
                0 => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.nocontactgroup"),
                1 => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.contactgroup.one", contactGroups[0]),
                _ => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.contactgroup.other", contactGroups[0], contactGroups.Count - 1),
            };
        }

        if (Is(type, RulePresets.SignedInMember))
        {
            return LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.signedinmember");
        }

        if (Is(type, RulePresets.MemberRole) && Read<MemberRoleConditionProperties>(condition).MemberRoles is var memberRoles)
        {
            return memberRoles.Count switch
            {
                0 => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.nomemberrole"),
                1 => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.memberrole.one", memberRoles[0]),
                _ => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.memberrole.other", memberRoles[0], memberRoles.Count - 1),
            };
        }

        if (Is(type, RulePresets.QueryMatchesField))
        {
            return LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.field", Read<QueryMatchesFieldConditionProperties>(condition).Field);
        }

        return registry.Find(RuleTypeKind.Condition, type) is { } registration
            ? RuleTypes.Name(registration)
            : LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.unknown", type);
    }

    /// <summary>A built-in condition's checked settings.</summary>
    /// <typeparam name="T">The settings class.</typeparam>
    /// <param name="condition">The stored condition.</param>
    /// <returns>The settings; the class's defaults when none are stored.</returns>
    private static T Read<T>(RuleSerializer.StoredEntry condition)
        where T : class, new() =>
        condition.Properties?.Deserialize<T>(RuleSerializer.Options) ?? new T();

    /// <summary>Whether a stored type is the built-in identifier, ignoring case as the registry does.</summary>
    private static bool Is(string type, string identifier) => string.Equals(type, identifier, StringComparison.OrdinalIgnoreCase);
}
