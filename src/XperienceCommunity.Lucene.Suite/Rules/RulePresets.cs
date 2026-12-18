using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Rules;

// Names and descriptions are admin resource keys, so editors read them in their admin language.
[assembly: RegisterRuleCondition<QueryTextCondition>(RulePresets.QueryText, "{$lucenesuite.rules.type.querytext.name$}", Description = "{$lucenesuite.rules.type.querytext.description$}", IconName = "xp-magnifier")]
[assembly: RegisterRuleCondition<FacetCondition>(RulePresets.Facet, "{$lucenesuite.rules.type.facet.name$}", Description = "{$lucenesuite.rules.type.facet.description$}", IconName = "xp-funnel")]
[assembly: RegisterRuleCondition<ContactGroupCondition>(RulePresets.ContactGroup, "{$lucenesuite.rules.type.contactgroup.name$}", Description = "{$lucenesuite.rules.type.contactgroup.description$}", IconName = "xp-users")]
[assembly: RegisterRuleCondition<SignedInMemberCondition>(RulePresets.SignedInMember, "{$lucenesuite.rules.type.signedinmember.name$}", Description = "{$lucenesuite.rules.type.signedinmember.description$}", IconName = "xp-user")]
[assembly: RegisterRuleCondition<MemberRoleCondition>(RulePresets.MemberRole, "{$lucenesuite.rules.type.memberrole.name$}", Description = "{$lucenesuite.rules.type.memberrole.description$}", IconName = "xp-user-checkbox")]
[assembly: RegisterRuleCondition<QueryMatchesFieldCondition>(RulePresets.QueryMatchesField, "{$lucenesuite.rules.type.querymatchesfield.name$}", Description = "{$lucenesuite.rules.type.querymatchesfield.description$}", IconName = "xp-tag")]
[assembly: RegisterRuleAction<PinAction>(RulePresets.Pin, "{$lucenesuite.rules.type.pin.name$}", Description = "{$lucenesuite.rules.type.pin.description$}", IconName = "xp-pin")]
[assembly: RegisterRuleAction<HideAction>(RulePresets.Hide, "{$lucenesuite.rules.type.hide.name$}", Description = "{$lucenesuite.rules.type.hide.description$}", IconName = "xp-eye-slash")]
[assembly: RegisterRuleAction<BoostAction>(RulePresets.Boost, "{$lucenesuite.rules.type.boost.name$}", Description = "{$lucenesuite.rules.type.boost.description$}", IconName = "xp-arrows-v")]
[assembly: RegisterRuleAction<CustomDataAction>(RulePresets.CustomData, "{$lucenesuite.rules.type.customdata.name$}", Description = "{$lucenesuite.rules.type.customdata.description$}", IconName = "xp-braces")]

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>Identifiers of the built-in conditions and actions, which the rule engine evaluates itself.</summary>
internal static class RulePresets
{
    /// <summary>The query text condition.</summary>
    public const string QueryText = "LuceneSuite.QueryText";

    /// <summary>The applied facet value condition.</summary>
    public const string Facet = "LuceneSuite.Facet";

    /// <summary>The contact group condition.</summary>
    public const string ContactGroup = "LuceneSuite.ContactGroup";

    /// <summary>The condition the contact group condition replaced; stored rules are rewritten to <see cref="ContactGroup"/> on upgrade.</summary>
    public const string LegacyVisitorContext = "LuceneSuite.VisitorContext";

    /// <summary>The signed-in member condition.</summary>
    public const string SignedInMember = "LuceneSuite.SignedInMember";

    /// <summary>The member role condition.</summary>
    public const string MemberRole = "LuceneSuite.MemberRole";

    /// <summary>The query-matches-a-field-value condition.</summary>
    public const string QueryMatchesField = "LuceneSuite.QueryMatchesField";

    /// <summary>The pin action.</summary>
    public const string Pin = "LuceneSuite.Pin";

    /// <summary>The hide action.</summary>
    public const string Hide = "LuceneSuite.Hide";

    /// <summary>The boost action.</summary>
    public const string Boost = "LuceneSuite.Boost";

    /// <summary>The custom data action.</summary>
    public const string CustomData = "LuceneSuite.CustomData";

    /// <summary>Every built-in identifier, conditions then actions, in the order editors are offered them.</summary>
    public static IReadOnlyList<string> All { get; } = [QueryText, Facet, ContactGroup, SignedInMember, MemberRole, QueryMatchesField, Pin, Hide, Boost, CustomData];

    /// <summary>The error a built-in condition or action throws when called like a custom one.</summary>
    /// <returns>The exception to throw.</returns>
    public static NotSupportedException EvaluatedByEngine() => new("Built-in rule conditions and actions are evaluated by the rule engine itself.");
}

/// <summary>Settings of the built-in query text condition: the query is, starts with, ends with or contains the pattern's words.</summary>
public sealed class QueryTextConditionProperties : IRuleConditionProperties
{
    /// <summary>How the pattern is compared with the query; null together with a null pattern matches any query.</summary>
    public RuleAnchoring? Anchoring { get; set; }

    /// <summary>The words to compare, normalized when stored; empty with <see cref="RuleAnchoring.Is"/> is the empty (browse) query.</summary>
    public string? Pattern { get; set; }
}

/// <summary>Settings of the built-in facet value condition: the facet value is applied.</summary>
public sealed class FacetConditionProperties : IRuleConditionProperties
{
    /// <summary>The facet dimension, compared ordinally.</summary>
    public string Dimension { get; set; } = string.Empty;

    /// <summary>The facet value, compared ordinally.</summary>
    public string Value { get; set; } = string.Empty;
}

/// <summary>Settings of the built-in contact group condition: the current contact is in at least one of the contact groups.</summary>
public sealed class ContactGroupConditionProperties : IRuleConditionProperties
{
    /// <summary>Contact group code names, 1 to 20; a rule with none cannot be saved, and a stored one with none never matches.</summary>
    public IReadOnlyList<string> ContactGroups { get; set; } = [];
}

/// <summary>Settings of the built-in member role condition: the visitor is a signed-in member with at least one of the member roles.</summary>
public sealed class MemberRoleConditionProperties : IRuleConditionProperties
{
    /// <summary>Member role code names, 1 to 20; a rule with none cannot be saved, and a stored one with none never matches.</summary>
    public IReadOnlyList<string> MemberRoles { get; set; } = [];
}

/// <summary>Settings of the built-in condition that matches when the normalized query equals a value stored in a field.</summary>
public sealed class QueryMatchesFieldConditionProperties : IRuleConditionProperties
{
    /// <summary>The index field whose stored values the query is compared with, for example a brand field.</summary>
    public string Field { get; set; } = string.Empty;
}

/// <summary>Settings of the built-in pin action: places an item at a fixed position.</summary>
public sealed class PinActionProperties : IRuleActionProperties
{
    /// <summary>The pinned content item.</summary>
    public Guid ItemGuid { get; set; }

    /// <summary>The 1-based position, at most 300.</summary>
    public int Position { get; set; }

    /// <summary>Whether the item must still match the applied facets to be shown.</summary>
    public bool RespectFilters { get; set; } = true;
}

/// <summary>Settings of the built-in hide action: removes an item from the results.</summary>
public sealed class HideActionProperties : IRuleActionProperties
{
    /// <summary>The hidden content item.</summary>
    public Guid ItemGuid { get; set; }
}

/// <summary>Settings of the built-in boost action: raises or lowers documents whose field has the value.</summary>
public sealed class BoostActionProperties : IRuleActionProperties
{
    /// <summary>The index field name.</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>The field value.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>−100 to 100, not 0; a negative strength buries the documents.</summary>
    public int Strength { get; set; }
}

/// <summary>Settings of the built-in custom data action: a JSON object returned with the results.</summary>
public sealed class CustomDataActionProperties : IRuleActionProperties
{
    /// <summary>The JSON object, at most 1 KB.</summary>
    public JsonElement? Data { get; set; }
}

/// <summary>The built-in query text condition; the rule engine evaluates it.</summary>
internal sealed class QueryTextCondition : RuleCondition<QueryTextConditionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask<bool> Evaluate(QueryTextConditionProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in facet value condition; the rule engine evaluates it.</summary>
internal sealed class FacetCondition : RuleCondition<FacetConditionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask<bool> Evaluate(FacetConditionProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in contact group condition; the rule engine evaluates it.</summary>
internal sealed class ContactGroupCondition : RuleCondition<ContactGroupConditionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask<bool> Evaluate(ContactGroupConditionProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in signed-in member condition, which has no settings; the rule engine evaluates it.</summary>
internal sealed class SignedInMemberCondition : RuleCondition
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in member role condition; the rule engine evaluates it.</summary>
internal sealed class MemberRoleCondition : RuleCondition<MemberRoleConditionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask<bool> Evaluate(MemberRoleConditionProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in query-matches-a-field-value condition; the rule engine evaluates it.</summary>
internal sealed class QueryMatchesFieldCondition : RuleCondition<QueryMatchesFieldConditionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask<bool> Evaluate(QueryMatchesFieldConditionProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in pin action; the rule engine applies it.</summary>
internal sealed class PinAction : RuleAction<PinActionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask Apply(PinActionProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in hide action; the rule engine applies it.</summary>
internal sealed class HideAction : RuleAction<HideActionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask Apply(HideActionProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in boost action; the rule engine applies it.</summary>
internal sealed class BoostAction : RuleAction<BoostActionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask Apply(BoostActionProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}

/// <summary>The built-in custom data action; the rule engine applies it.</summary>
internal sealed class CustomDataAction : RuleAction<CustomDataActionProperties>
{
    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always.</exception>
    public override ValueTask Apply(CustomDataActionProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        throw RulePresets.EvaluatedByEngine();
}
