namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Marks the settings class of a <see cref="RuleCondition{TProperties}"/>: the values an editor gives each use of the condition in a rule.
/// Its public read-write properties carry Kentico editing-component attributes, the way automation condition properties do.
/// </summary>
public interface IRuleConditionProperties;

/// <summary>
/// Base of every rule condition. Derive from <see cref="RuleCondition"/> or <see cref="RuleCondition{TProperties}"/>; this class only lets
/// registrations refer to both.
/// </summary>
public abstract class RuleConditionBase
{
    /// <summary>Creates a condition. Its internal members can only be implemented by <see cref="RuleCondition"/> and <see cref="RuleCondition{TProperties}"/>.</summary>
    protected RuleConditionBase()
    {
    }

    /// <summary>Evaluates the condition with its stored settings.</summary>
    /// <param name="properties">The settings: an instance of the condition's properties class, or null for a condition without one.</param>
    /// <param name="context">The search the rule is evaluated for.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <returns>Whether the condition matches.</returns>
    internal abstract ValueTask<bool> EvaluateCore(object? properties, RuleConditionContext context, CancellationToken cancellationToken);
}

/// <summary>
/// A rule condition without settings, decided entirely in code. Register it with <see cref="RegisterRuleConditionAttribute{TCondition}"/>.
/// An instance is created through dependency injection for each search, so constructor dependencies are injected.
/// </summary>
public abstract class RuleCondition : RuleConditionBase
{
    /// <summary>Decides whether the condition matches the search. Keep it read-only: it must not change data.</summary>
    /// <param name="context">The search the rule is evaluated for.</param>
    /// <param name="cancellationToken">
    /// Cancels the evaluation when the request is aborted or the search's time for custom conditions and actions
    /// (<see cref="Search.SuiteRulesOptions.CustomConditionBudget"/>, <c>LuceneSuite:Rules:CustomConditionBudget</c>) runs out; the rule is
    /// then skipped. Honor it: a call that ignores it is abandoned at the budget but keeps running.
    /// </param>
    /// <returns>Whether the condition matches.</returns>
    public abstract ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken);

    /// <inheritdoc />
    internal sealed override ValueTask<bool> EvaluateCore(object? properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        Evaluate(context, cancellationToken);
}

/// <summary>
/// A rule condition with settings an editor gives each use of it in a rule. Register it with
/// <see cref="RegisterRuleConditionAttribute{TCondition}"/>. An instance is created through dependency injection for each search, so
/// constructor dependencies are injected.
/// </summary>
/// <typeparam name="TProperties">The settings class.</typeparam>
public abstract class RuleCondition<TProperties> : RuleConditionBase
    where TProperties : class, IRuleConditionProperties, new()
{
    /// <summary>Decides whether the condition matches the search. Keep it read-only: it must not change data.</summary>
    /// <param name="properties">The settings stored with this use of the condition.</param>
    /// <param name="context">The search the rule is evaluated for.</param>
    /// <param name="cancellationToken">
    /// Cancels the evaluation when the request is aborted or the search's time for custom conditions and actions
    /// (<see cref="Search.SuiteRulesOptions.CustomConditionBudget"/>, <c>LuceneSuite:Rules:CustomConditionBudget</c>) runs out; the rule is
    /// then skipped. Honor it: a call that ignores it is abandoned at the budget but keeps running.
    /// </param>
    /// <returns>Whether the condition matches.</returns>
    public abstract ValueTask<bool> Evaluate(TProperties properties, RuleConditionContext context, CancellationToken cancellationToken);

    /// <inheritdoc />
    /// <exception cref="ArgumentException">When <paramref name="properties"/> is not a <typeparamref name="TProperties"/>.</exception>
    internal sealed override ValueTask<bool> EvaluateCore(object? properties, RuleConditionContext context, CancellationToken cancellationToken) =>
        Evaluate(
            properties as TProperties ?? throw new ArgumentException($"The settings must be a {typeof(TProperties).Name}.", nameof(properties)),
            context,
            cancellationToken);
}

/// <summary>What a rule condition knows about the search it is evaluated for. Read-only.</summary>
public sealed class RuleConditionContext
{
    private readonly Lazy<IReadOnlySet<string>> contactGroups;

    /// <summary>Creates the context of one rule for one search.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="languageName">The searched language, or null when the search is not limited to one.</param>
    /// <param name="query">The query as the visitor typed it; null or empty for a browse search.</param>
    /// <param name="facets">The applied facet values: dimension to values.</param>
    /// <param name="contactGroups">The current contact's contact groups, read on first use of <see cref="ContactGroups"/>.</param>
    /// <param name="ruleId">The id of the rule being evaluated.</param>
    internal RuleConditionContext(
        string indexName,
        string? languageName,
        string? query,
        IReadOnlyDictionary<string, IReadOnlyList<string>> facets,
        Lazy<IReadOnlySet<string>> contactGroups,
        int ruleId)
    {
        IndexName = indexName;
        LanguageName = languageName;
        Query = query ?? string.Empty;

        // The same normalization query-text conditions compare against, so custom conditions see the words the built-in ones see.
        Words = RuleSerializer.NormalizeText(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Facets = facets;
        this.contactGroups = contactGroups;
        RuleId = ruleId;
    }

    /// <summary>The searched index.</summary>
    public string IndexName { get; }

    /// <summary>The searched language, or null when the search is not limited to one.</summary>
    public string? LanguageName { get; }

    /// <summary>The query as the visitor typed it; empty for a browse search.</summary>
    public string Query { get; }

    /// <summary>
    /// The query's words as query-text conditions match them: trimmed, split on whitespace and lower-cased invariantly. Empty for a browse
    /// search.
    /// </summary>
    public IReadOnlyList<string> Words { get; }

    /// <summary>The applied facet values: dimension to values, both compared ordinally.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Facets { get; }

    /// <summary>
    /// Code names of the current contact's contact groups (recipient lists excluded), compared ordinally. Empty without a contact, under
    /// Kentico's customer data platform, in preview, for the admin's searches (the query tester supplies its simulated groups) and when
    /// they cannot be read. Read from the database (cached) on first use.
    /// </summary>
    public IReadOnlySet<string> ContactGroups => contactGroups.Value;

    /// <summary>The id of the rule being evaluated.</summary>
    public int RuleId { get; }
}
