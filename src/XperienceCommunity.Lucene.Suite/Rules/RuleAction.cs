namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Marks the settings class of a <see cref="RuleAction{TProperties}"/>: the values an editor gives each use of the action in a rule.
/// Its public read-write properties carry Kentico editing-component attributes, the way automation action properties do.
/// </summary>
public interface IRuleActionProperties;

/// <summary>
/// Base of every rule action. Derive from <see cref="RuleAction"/> or <see cref="RuleAction{TProperties}"/>; this class only lets
/// registrations refer to both.
/// </summary>
public abstract class RuleActionBase
{
    /// <summary>Creates an action. Its internal members can only be implemented by <see cref="RuleAction"/> and <see cref="RuleAction{TProperties}"/>.</summary>
    protected RuleActionBase()
    {
    }

    /// <summary>Applies the action with its stored settings.</summary>
    /// <param name="properties">The settings: an instance of the action's properties class, or null for an action without one.</param>
    /// <param name="context">The search the rule fired for.</param>
    /// <param name="actions">Receives what the action does to the results.</param>
    /// <param name="cancellationToken">Cancels the action.</param>
    /// <returns>A task that completes when the action has recorded its effects.</returns>
    internal abstract ValueTask ApplyCore(object? properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken);
}

/// <summary>
/// A rule action without settings, decided entirely in code. Register it with <see cref="RegisterRuleActionAttribute{TAction}"/>. An instance is created through
/// dependency injection for each search, so constructor dependencies are injected.
/// </summary>
public abstract class RuleAction : RuleActionBase
{
    /// <summary>Records what the action does to the search's results.</summary>
    /// <param name="context">The search the rule fired for.</param>
    /// <param name="actions">Receives boosts, pins, hides, filters and custom data.</param>
    /// <param name="cancellationToken">
    /// Cancels the action when the request is aborted or the search's time for custom conditions and actions
    /// (<see cref="Search.SuiteRulesOptions.CustomConditionBudget"/>, <c>LuceneSuite:Rules:CustomConditionBudget</c>) runs out; the rule is
    /// then skipped.
    /// </param>
    /// <returns>A task that completes when the action has recorded its effects.</returns>
    public abstract ValueTask Apply(RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken);

    /// <inheritdoc />
    internal sealed override ValueTask ApplyCore(object? properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        Apply(context, actions, cancellationToken);
}

/// <summary>
/// A rule action with settings an editor gives each use of it in a rule. Register it with <see cref="RegisterRuleActionAttribute{TAction}"/>. An instance is created
/// through dependency injection for each search, so constructor dependencies are injected.
/// </summary>
/// <typeparam name="TProperties">The settings class.</typeparam>
public abstract class RuleAction<TProperties> : RuleActionBase
    where TProperties : class, IRuleActionProperties, new()
{
    /// <summary>Records what the action does to the search's results.</summary>
    /// <param name="properties">The settings stored with this use of the action.</param>
    /// <param name="context">The search the rule fired for.</param>
    /// <param name="actions">Receives boosts, pins, hides, filters and custom data.</param>
    /// <param name="cancellationToken">
    /// Cancels the action when the request is aborted or the search's time for custom conditions and actions
    /// (<see cref="Search.SuiteRulesOptions.CustomConditionBudget"/>, <c>LuceneSuite:Rules:CustomConditionBudget</c>) runs out; the rule is
    /// then skipped.
    /// </param>
    /// <returns>A task that completes when the action has recorded its effects.</returns>
    public abstract ValueTask Apply(TProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken);

    /// <inheritdoc />
    /// <exception cref="ArgumentException">When <paramref name="properties"/> is not a <typeparamref name="TProperties"/>.</exception>
    internal sealed override ValueTask ApplyCore(object? properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        Apply(
            properties as TProperties ?? throw new ArgumentException($"The settings must be a {typeof(TProperties).Name}.", nameof(properties)),
            context,
            actions,
            cancellationToken);
}

/// <summary>What a rule action knows about the search its rule fired for. Read-only.</summary>
public sealed class RuleActionContext
{
    /// <summary>Creates the context of one fired rule for one search.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="languageName">The searched language, or null when the search is not limited to one.</param>
    /// <param name="query">The query as the visitor typed it; null or empty for a browse search.</param>
    /// <param name="ruleId">The id of the rule that fired.</param>
    internal RuleActionContext(string indexName, string? languageName, string? query, int ruleId)
    {
        IndexName = indexName;
        LanguageName = languageName;
        Query = query ?? string.Empty;
        RuleId = ruleId;
    }

    /// <summary>The searched index.</summary>
    public string IndexName { get; }

    /// <summary>The searched language, or null when the search is not limited to one.</summary>
    public string? LanguageName { get; }

    /// <summary>The query as the visitor typed it; empty for a browse search.</summary>
    public string Query { get; }

    /// <summary>The id of the rule that fired.</summary>
    public int RuleId { get; }
}
