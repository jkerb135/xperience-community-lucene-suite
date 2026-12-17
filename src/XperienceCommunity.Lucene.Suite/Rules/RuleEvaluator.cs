using System.Text.Json;

using Lucene.Net.Analysis;
using Lucene.Net.Index;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Finishes one search's rules after the engine evaluated the built-in ones: evaluates the rules holding custom conditions or actions with
/// their group semantics, applies the actions of those that fire and merges everything into one outcome. A rule whose type is not registered,
/// whose settings cannot be read, whose condition or action throws, or that runs out of the search's time budget is skipped; the search goes on.
/// </summary>
/// <param name="rules">The rules loaded for the searched index.</param>
/// <param name="input">The search the rules are matched against.</param>
/// <param name="languageName">The searched language, or null for every language.</param>
/// <param name="outcome">What the engine resolved; its unevaluated rules are the ones finished here.</param>
/// <param name="registry">The registered conditions and actions.</param>
/// <param name="requestServices">The current request's services, or null outside a request.</param>
/// <param name="scopeFactory">Creates a scope for the custom types when there is no request; the scope is disposed when evaluation ends.</param>
/// <param name="budget">Total time the search's custom conditions and actions may take.</param>
/// <param name="timeProvider">The clock the budget runs on.</param>
/// <param name="requestAborted">Canceled when the request is aborted; cancels the custom conditions and actions.</param>
/// <param name="skipped">Told about each skipped rule, except rules skipped because the request was aborted.</param>
internal sealed class RuleEvaluator(
    IReadOnlyList<RuleDefinition> rules,
    RuleInput input,
    string? languageName,
    RuleOutcome outcome,
    RuleTypeRegistry registry,
    IServiceProvider? requestServices,
    IServiceScopeFactory scopeFactory,
    TimeSpan budget,
    TimeProvider timeProvider,
    CancellationToken requestAborted,
    Action<SuiteSkippedRule> skipped)
{
    private readonly string query = RuleSerializer.NormalizeText(input.Query);
    private readonly Dictionary<Type, object> instances = [];
    private CancellationTokenSource? timeout;
    private CancellationTokenSource? linked;
    private AsyncServiceScope? scope;

    /// <summary>Evaluates the unevaluated rules against the searched index and returns the search's final outcome.</summary>
    /// <param name="reader">Reader of the searched index.</param>
    /// <param name="analyzer">The index's analyzer.</param>
    /// <returns>The engine's outcome with the custom rules that fired merged in, no unevaluated rules, and the skipped rules listed.</returns>
    /// <remarks>Blocks until the custom code finishes or the budget runs out; the search API is synchronous.</remarks>
    public RuleOutcome Finish(IndexReader reader, Analyzer analyzer) => FinishAsync(reader).GetAwaiter().GetResult();

    /// <summary>Evaluates the unevaluated rules in run order, then resolves all fired rules together.</summary>
    /// <param name="reader">Reader of the searched index.</param>
    /// <returns>The final outcome.</returns>
    private async Task<RuleOutcome> FinishAsync(IndexReader reader)
    {
        var fired = rules.Where(rule => outcome.FiredRuleIds.Contains(rule.Id)).Select(rule => new FiredRule(rule, rule.Actions, [])).ToList();
        var skips = new List<SuiteSkippedRule>();
        var pending = rules.Where(rule => outcome.UnevaluatedRuleIds.Contains(rule.Id)).OrderBy(rule => rule.Priority).ThenBy(rule => rule.Id);
        try
        {
            foreach (var rule in pending)
            {
                try
                {
                    if (await EvaluateAsync(rule, reader) is { } result)
                    {
                        fired.Add(result);
                    }
                }
                catch (RuleSkippedException skip)
                {
                    var skippedRule = new SuiteSkippedRule(rule.Id, skip.Type, skip.Reason);
                    skips.Add(skippedRule);

                    // An aborted request is not a failure: nobody reads the results, so nothing is logged.
                    if (!(skip.Reason == SuiteRuleSkipReason.Timeout && requestAborted.IsCancellationRequested))
                    {
                        skipped(skippedRule);
                    }
                }
            }
        }
        finally
        {
            linked?.Dispose();
            timeout?.Dispose();
            if (scope is { } created)
            {
                await created.DisposeAsync();
            }
        }

        return RuleEngine.Resolve(fired, []) with { Skipped = skips };
    }

    /// <summary>Evaluates one rule and, when it fires, applies its actions.</summary>
    /// <param name="rule">A rule holding custom conditions or actions.</param>
    /// <param name="reader">Reader of the searched index.</param>
    /// <returns>The fired rule with its merged actions, or null when its groups do not match.</returns>
    /// <exception cref="RuleSkippedException">When the rule must be skipped.</exception>
    private async Task<FiredRule?> EvaluateAsync(RuleDefinition rule, IndexReader reader)
    {
        // Every custom entry is resolved first, so a missing type or unreadable settings skip the rule whatever the other conditions decide.
        var groups = rule.Groups.Select(group => group.Typed.Select(entry => Resolve(RuleTypeKind.Condition, entry)).ToList()).ToList();
        var actions = rule.TypedActions.Select(entry => Resolve(RuleTypeKind.Action, entry)).ToList();

        var context = new RuleConditionContext(input.IndexName, languageName, input.Query, input.Facets, input.Contexts, rule.Id);
        if (!await MatchesAsync(rule, groups, context))
        {
            return null;
        }

        var builder = new RuleActionBuilder();
        var actionContext = new RuleActionContext(input.IndexName, languageName, input.Query, rule.Id);
        var fields = MultiFields.GetMergedFieldInfos(reader);
        int checkedFilters = 0;
        foreach (var action in actions)
        {
            await RunAsync(action.Entry.Type, token => ((RuleActionBase)Instance(action.Registration)).ApplyCore(action.Properties, actionContext, builder, token));

            // A filter on a field the index does not index would hide every result.
            for (; checkedFilters < builder.Filters.Count; checkedFilters++)
            {
                if (fields.FieldInfo(builder.Filters[checkedFilters].Field) is not { IsIndexed: true })
                {
                    throw new RuleSkippedException(action.Entry.Type, SuiteRuleSkipReason.Failed);
                }
            }
        }

        var own = rule.Actions;
        return new FiredRule(
            rule,
            own with
            {
                Pins = [.. own.Pins, .. builder.Pins],
                Hides = [.. own.Hides, .. builder.Hides],
                Boosts = [.. own.Boosts, .. builder.Boosts],
                UserData = builder.Data ?? own.UserData,
            },
            [.. builder.Filters]);
    }

    /// <summary>Whether the rule's groups match, built-in conditions decided first so custom code runs only when it can change the result.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="groups">The resolved custom conditions of each group, in group order.</param>
    /// <param name="context">The search, as custom conditions see it.</param>
    /// <returns>True when no groups exist, or any or all of them (as the rule says) match.</returns>
    private async Task<bool> MatchesAsync(RuleDefinition rule, List<List<ResolvedEntry>> groups, RuleConditionContext context)
    {
        bool any = rule.Match == RuleMatch.Any;
        for (int i = 0; i < rule.Groups.Count; i++)
        {
            if (await MatchesAsync(rule.Groups[i], groups[i], context) == any)
            {
                return any;
            }
        }

        return rule.Groups.Count == 0 || !any;
    }

    /// <summary>Whether a group matches: empty, or any or all (as the group says) of its built-in and custom conditions.</summary>
    /// <param name="group">The group.</param>
    /// <param name="typed">Its resolved custom conditions.</param>
    /// <param name="context">The search, as custom conditions see it.</param>
    /// <returns>Whether the group matches.</returns>
    private async Task<bool> MatchesAsync(RuleGroup group, List<ResolvedEntry> typed, RuleConditionContext context)
    {
        bool any = group.Match == RuleMatch.Any;
        if (group.Conditions.Any(condition => RuleEngine.Matches(condition, input, query) == any))
        {
            return any;
        }

        foreach (var condition in typed)
        {
            if (await RunAsync(condition.Entry.Type, token => ((RuleConditionBase)Instance(condition.Registration)).EvaluateCore(condition.Properties, context, token)) == any)
            {
                return any;
            }
        }

        return group.Conditions.Count + typed.Count == 0 || !any;
    }

    /// <summary>Finds the registration of a stored entry and reads its settings into the registered properties class.</summary>
    /// <param name="kind">Whether the entry is a condition or an action.</param>
    /// <param name="entry">The stored entry.</param>
    /// <returns>The registration and the settings (null for a type without settings).</returns>
    /// <exception cref="RuleSkippedException">When the type is not registered or its settings cannot be read.</exception>
    private ResolvedEntry Resolve(RuleTypeKind kind, RuleTypedEntry entry)
    {
        var registration = registry.Find(kind, entry.Type) ?? throw new RuleSkippedException(entry.Type, SuiteRuleSkipReason.Unregistered);
        if (registration.PropertiesType is not { } type)
        {
            return new ResolvedEntry(entry, registration, null);
        }

        try
        {
            // Missing or null settings are the properties class's defaults.
            return new ResolvedEntry(entry, registration, entry.Properties?.Deserialize(type, RuleSerializer.Options) ?? Activator.CreateInstance(type));
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            throw new RuleSkippedException(entry.Type, SuiteRuleSkipReason.InvalidProperties);
        }
    }

    /// <summary>Runs one custom condition or action under the search's budget.</summary>
    /// <typeparam name="T">What the code returns.</typeparam>
    /// <param name="type">The entry's type identifier, named when the rule is skipped.</param>
    /// <param name="run">Creates and calls the custom code with the budget's token.</param>
    /// <returns>What the code returned.</returns>
    /// <exception cref="RuleSkippedException">When the budget ran out or the request was aborted (timeout), or the code threw (failed).</exception>
    private async Task<T> RunAsync<T>(string type, Func<CancellationToken, ValueTask<T>> run)
    {
        var token = Token();
        try
        {
            token.ThrowIfCancellationRequested();

            // Waiting on the token too stops at the budget even when the code ignores the token; the abandoned call keeps running unobserved.
            return await run(token).AsTask().WaitAsync(token);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            throw new RuleSkippedException(type, SuiteRuleSkipReason.Timeout);
        }
        catch (Exception)
        {
            throw new RuleSkippedException(type, SuiteRuleSkipReason.Failed);
        }
    }

    /// <summary>Runs one custom action under the search's budget.</summary>
    /// <param name="type">The action's type identifier, named when the rule is skipped.</param>
    /// <param name="run">Creates and calls the action with the budget's token.</param>
    /// <returns>A task that completes when the action has recorded its effects.</returns>
    /// <exception cref="RuleSkippedException">When the budget ran out or the request was aborted (timeout), or the action threw (failed).</exception>
    private Task RunAsync(string type, Func<CancellationToken, ValueTask> run) =>
        RunAsync(type, async token =>
        {
            await run(token);
            return true;
        });

    /// <summary>The token of the search's budget, linked to the request; the budget starts when the first custom code runs.</summary>
    /// <returns>The token.</returns>
    private CancellationToken Token()
    {
        if (linked is null)
        {
            timeout = new CancellationTokenSource(budget, timeProvider);
            linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, requestAborted);
        }

        return linked.Token;
    }

    /// <summary>The search's instance of a registered condition or action, created on first use from the request's services or a new scope.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The instance.</returns>
    /// <exception cref="InvalidOperationException">When a constructor dependency is not registered.</exception>
    private object Instance(RuleTypeRegistration registration)
    {
        if (!instances.TryGetValue(registration.Type, out var instance))
        {
            var services = requestServices ?? (scope ??= scopeFactory.CreateAsyncScope()).ServiceProvider;
            instance = registration.Create(services);
            instances[registration.Type] = instance;
        }

        return instance;
    }

    /// <summary>A stored custom entry with its registration and settings.</summary>
    /// <param name="Entry">The stored entry.</param>
    /// <param name="Registration">Its registration.</param>
    /// <param name="Properties">Its settings, or null for a type without settings.</param>
    private sealed record ResolvedEntry(RuleTypedEntry Entry, RuleTypeRegistration Registration, object? Properties);

    /// <summary>Thrown inside the evaluator to skip the rule being evaluated.</summary>
    /// <param name="type">The type identifier that caused the skip.</param>
    /// <param name="reason">Why the rule is skipped.</param>
    private sealed class RuleSkippedException(string type, SuiteRuleSkipReason reason) : Exception
    {
        /// <summary>The type identifier that caused the skip.</summary>
        public string Type { get; } = type;

        /// <summary>Why the rule is skipped.</summary>
        public SuiteRuleSkipReason Reason { get; } = reason;
    }
}
