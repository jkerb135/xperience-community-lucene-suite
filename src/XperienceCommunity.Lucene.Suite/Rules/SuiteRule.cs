using System.Text.Json;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// A search rule as code creates, reads and updates it through <see cref="ISuiteRuleService"/>: when its condition groups match a search on
/// <see cref="IndexName"/>, its actions apply.
/// </summary>
public sealed record SuiteRule
{
    /// <summary>The rule's stable identifier; <see cref="System.Guid.Empty"/> on a rule to create gives it a new one.</summary>
    public Guid Guid { get; init; }

    /// <summary>The Kentico Lucene index the rule applies to.</summary>
    public string IndexName { get; init; } = string.Empty;

    /// <summary>The name editors see in the admin; required, at most <see cref="RuleInfo.DisplayNameMaxLength"/> characters.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Optional notes.</summary>
    public string? Description { get; init; }

    /// <summary>1 or greater; 1 runs first, and earlier rules win pin conflicts.</summary>
    public int Priority { get; init; } = 10;

    /// <summary>
    /// When the rule goes live (inclusive), in UTC; null keeps it a draft that never fires. A date in the future schedules it. A local time is
    /// refused.
    /// </summary>
    public DateTime? PublishedFromUtc { get; init; }

    /// <summary>
    /// When the rule stops firing (exclusive), in UTC, later than <see cref="PublishedFromUtc"/>; null keeps it live. Needs
    /// <see cref="PublishedFromUtc"/>. A local time is refused.
    /// </summary>
    public DateTime? PublishedUntilUtc { get; init; }

    /// <summary>Whether any or all of <see cref="Groups"/> must match.</summary>
    public RuleMatch Match { get; init; } = RuleMatch.Any;

    /// <summary>The condition groups; none fires the rule on every search of the index.</summary>
    public IReadOnlyList<SuiteRuleGroup> Groups { get; init; } = [];

    /// <summary>What the rule does when it fires; at least one is required.</summary>
    public IReadOnlyList<SuiteRuleAction> Actions { get; init; } = [];
}

/// <summary>A group of conditions of a <see cref="SuiteRule"/>; an empty group matches every search.</summary>
public sealed record SuiteRuleGroup
{
    /// <summary>Whether any or all of <see cref="Conditions"/> must match.</summary>
    public RuleMatch Match { get; init; } = RuleMatch.All;

    /// <summary>The conditions.</summary>
    public IReadOnlyList<SuiteRuleCondition> Conditions { get; init; } = [];
}

/// <summary>
/// One condition of a <see cref="SuiteRuleGroup"/>: a registered condition class and its settings. Created through the factories, which take the
/// class as a type argument, never an identifier.
/// </summary>
public sealed record SuiteRuleCondition
{
    /// <summary>Creates a condition entry.</summary>
    /// <param name="type">The condition class, or null for a stored entry whose identifier is no longer registered.</param>
    /// <param name="identifier">The stored identifier, or null for an entry created in code.</param>
    /// <param name="properties">The settings object, or the stored settings JSON of an entry whose identifier is no longer registered.</param>
    internal SuiteRuleCondition(Type? type, string? identifier, object? properties) => (Type, Identifier, Properties) = (type, identifier, properties);

    /// <summary>The condition class, or null for a stored condition whose identifier is no longer registered, which an update keeps as stored.</summary>
    public Type? Type { get; }

    /// <summary>The identifier the condition is stored under; null on a condition created in code and not yet saved.</summary>
    public string? Identifier { get; }

    /// <summary>
    /// The settings: an instance of the condition's properties class, null for a condition without one, or a <see cref="JsonElement"/> of the
    /// stored settings when <see cref="Type"/> is null.
    /// </summary>
    public object? Properties { get; }

    /// <summary>A condition without settings.</summary>
    /// <typeparam name="TCondition">The condition class, registered with <see cref="RegisterRuleConditionAttribute{TCondition}"/>.</typeparam>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition Of<TCondition>()
        where TCondition : RuleCondition => new(typeof(TCondition), null, null);

    /// <summary>A condition with its settings.</summary>
    /// <typeparam name="TCondition">The condition class, registered with <see cref="RegisterRuleConditionAttribute{TCondition}"/>.</typeparam>
    /// <typeparam name="TProperties">Its settings class.</typeparam>
    /// <param name="properties">The settings of this use of the condition.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="properties"/> is null.</exception>
    public static SuiteRuleCondition Of<TCondition, TProperties>(TProperties properties)
        where TCondition : RuleCondition<TProperties>
        where TProperties : class, IRuleConditionProperties, new() =>
        new(typeof(TCondition), null, properties ?? throw new ArgumentNullException(nameof(properties)));

    /// <summary>The built-in condition that the query is, starts with, ends with or contains words.</summary>
    /// <param name="anchoring">How the pattern is compared with the query.</param>
    /// <param name="pattern">The words; stored normalized. Empty with <see cref="RuleAnchoring.Is"/> is the empty (browse) query.</param>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition QueryText(RuleAnchoring anchoring, string pattern) =>
        Of<QueryTextCondition, QueryTextConditionProperties>(new() { Anchoring = anchoring, Pattern = pattern });

    /// <summary>The built-in condition that a facet value is applied.</summary>
    /// <param name="dimension">The facet dimension, compared ordinally.</param>
    /// <param name="value">The facet value, compared ordinally.</param>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition Facet(string dimension, string value) =>
        Of<FacetCondition, FacetConditionProperties>(new() { Dimension = dimension, Value = value });

    /// <summary>The built-in condition that the current contact is in at least one of the contact groups.</summary>
    /// <param name="contactGroups">Contact group code names, 1 to 20, each naming an existing contact group when the rule is saved.</param>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition ContactGroup(params string[] contactGroups) =>
        Of<ContactGroupCondition, ContactGroupConditionProperties>(new() { ContactGroups = contactGroups });

    /// <summary>The built-in condition that the visitor is signed in as a member.</summary>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition SignedInMember() => Of<SignedInMemberCondition>();

    /// <summary>The built-in condition that the visitor is a signed-in member with at least one of the member roles.</summary>
    /// <param name="memberRoles">Member role code names, 1 to 20, each naming an existing member role when the rule is saved.</param>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition MemberRole(params string[] memberRoles) =>
        Of<MemberRoleCondition, MemberRoleConditionProperties>(new() { MemberRoles = memberRoles });

    /// <summary>The built-in condition that the normalized query equals a value stored in a field, for example a brand name.</summary>
    /// <param name="field">The index field.</param>
    /// <returns>The condition.</returns>
    public static SuiteRuleCondition QueryMatchesField(string field) =>
        Of<QueryMatchesFieldCondition, QueryMatchesFieldConditionProperties>(new() { Field = field });
}

/// <summary>
/// One action of a <see cref="SuiteRule"/>: a registered action class and its settings. Created through the factories, which take the class
/// as a type argument, never an identifier.
/// </summary>
public sealed record SuiteRuleAction
{
    /// <summary>Creates an action entry.</summary>
    /// <param name="type">The action class, or null for a stored entry whose identifier is no longer registered.</param>
    /// <param name="identifier">The stored identifier, or null for an entry created in code.</param>
    /// <param name="properties">The settings object, or the stored settings JSON of an entry whose identifier is no longer registered.</param>
    internal SuiteRuleAction(Type? type, string? identifier, object? properties) => (Type, Identifier, Properties) = (type, identifier, properties);

    /// <summary>The action class, or null for a stored action whose identifier is no longer registered, which an update keeps as stored.</summary>
    public Type? Type { get; }

    /// <summary>The identifier the action is stored under; null on an action created in code and not yet saved.</summary>
    public string? Identifier { get; }

    /// <summary>
    /// The settings: an instance of the action's properties class, null for an action without one, or a <see cref="JsonElement"/> of the stored
    /// settings when <see cref="Type"/> is null.
    /// </summary>
    public object? Properties { get; }

    /// <summary>An action without settings.</summary>
    /// <typeparam name="TAction">The action class, registered with <see cref="RegisterRuleActionAttribute{TAction}"/>.</typeparam>
    /// <returns>The action.</returns>
    public static SuiteRuleAction Of<TAction>()
        where TAction : RuleAction => new(typeof(TAction), null, null);

    /// <summary>An action with its settings.</summary>
    /// <typeparam name="TAction">The action class, registered with <see cref="RegisterRuleActionAttribute{TAction}"/>.</typeparam>
    /// <typeparam name="TProperties">Its settings class.</typeparam>
    /// <param name="properties">The settings of this use of the action.</param>
    /// <returns>The action.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="properties"/> is null.</exception>
    public static SuiteRuleAction Of<TAction, TProperties>(TProperties properties)
        where TAction : RuleAction<TProperties>
        where TProperties : class, IRuleActionProperties, new() =>
        new(typeof(TAction), null, properties ?? throw new ArgumentNullException(nameof(properties)));

    /// <summary>The built-in action that places an item at a fixed position.</summary>
    /// <param name="itemGuid">The content item.</param>
    /// <param name="position">The 1-based position, at most 300.</param>
    /// <param name="respectFilters">Whether the item must still match the applied facets to be shown.</param>
    /// <returns>The action.</returns>
    public static SuiteRuleAction Pin(Guid itemGuid, int position, bool respectFilters = true) =>
        Of<PinAction, PinActionProperties>(new() { ItemGuid = itemGuid, Position = position, RespectFilters = respectFilters });

    /// <summary>The built-in action that removes an item from the results.</summary>
    /// <param name="itemGuid">The content item.</param>
    /// <returns>The action.</returns>
    public static SuiteRuleAction Hide(Guid itemGuid) => Of<HideAction, HideActionProperties>(new() { ItemGuid = itemGuid });

    /// <summary>The built-in action that raises or lowers documents whose field has a value.</summary>
    /// <param name="field">The index field.</param>
    /// <param name="value">The field value.</param>
    /// <param name="strength">−100 to 100, not 0; a negative strength buries the documents.</param>
    /// <returns>The action.</returns>
    public static SuiteRuleAction Boost(string field, string value, int strength) =>
        Of<BoostAction, BoostActionProperties>(new() { Field = field, Value = value, Strength = strength });

    /// <summary>The built-in action that returns a JSON object with the results; a rule has at most one.</summary>
    /// <param name="data">An object serialized to a JSON object of at most 1 KB, with camel-case member names; or a <see cref="JsonElement"/>.</param>
    /// <returns>The action.</returns>
    /// <exception cref="NotSupportedException">When <paramref name="data"/> cannot be serialized to JSON.</exception>
    public static SuiteRuleAction CustomData(object data) =>
        Of<CustomDataAction, CustomDataActionProperties>(new() { Data = JsonSerializer.SerializeToElement(data, RuleSerializer.Options) });
}

/// <summary>A reason a rule cannot be saved.</summary>
/// <param name="Path">Where in the <see cref="SuiteRule"/>, for example <c>name</c> or <c>groups[0].conditions[1].properties.pattern</c>.</param>
/// <param name="Code">The reason's stable code, for example <c>pattern.empty</c>; empty for a reason without one.</param>
/// <param name="Message">The reason in English, as the admin's English text words it.</param>
public sealed record SuiteRuleError(string Path, string Code, string Message);

/// <summary>The outcome of saving a rule.</summary>
/// <param name="Rule">The rule as saved, with its GUID and normalized values; null when it was not saved.</param>
/// <param name="Errors">Every reason the rule was not saved; empty on success.</param>
public sealed record SuiteRuleResult(SuiteRule? Rule, IReadOnlyList<SuiteRuleError> Errors)
{
    /// <summary>Whether the rule was saved.</summary>
    public bool Succeeded => Errors.Count == 0;
}
