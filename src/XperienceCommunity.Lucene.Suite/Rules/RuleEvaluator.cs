using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Finishes one search's rules after the engine evaluated the built-in ones: evaluates the rules holding custom conditions or actions, or the
/// built-in query-matches-a-field-value condition (which needs the index), with their group semantics, applies the actions of those that fire
/// and merges everything into one outcome. A rule whose type is not registered,
/// whose settings cannot be read, whose condition or action throws, or that runs out of the search's time budget is skipped; the search goes on.
/// </summary>
/// <param name="rules">The rules loaded for the searched index.</param>
/// <param name="input">The search the rules are matched against.</param>
/// <param name="languageName">The searched language, or null for every language.</param>
/// <param name="outcome">What the engine resolved; its unevaluated rules are the ones finished here.</param>
/// <param name="registry">The registered conditions and actions.</param>
/// <param name="scopeFactory">
/// Creates the scope the custom types are resolved from, also inside a request; it is disposed when evaluation and every call it served have ended.
/// </param>
/// <param name="budget">Total time the search's custom conditions and actions may take.</param>
/// <param name="timeProvider">The clock the budget runs on.</param>
/// <param name="requestAborted">Canceled when the request is aborted; cancels the custom conditions and actions.</param>
/// <param name="skipped">
/// Told about each skipped rule and the full name of the exception type that caused it (null when none did), except rules skipped because the
/// request was aborted.
/// </param>
/// <param name="maxFieldValues">Most distinct values of a field the field-value condition compares ignoring case.</param>
/// <param name="maxFieldChars">Most characters of a field's indexed values the field-value condition reads to compare them ignoring case.</param>
/// <param name="fieldOverCap">
/// Told, once per index reader and field, the field whose values exceed <paramref name="maxFieldValues"/> or <paramref name="maxFieldChars"/>;
/// that field then matches its exact analyzed terms only.
/// </param>
/// <param name="abandoned">The calls abandoned at a budget and still running, counted for the whole process, and their cap.</param>
/// <param name="abandonedCap">Told each time a custom call is not started because <paramref name="abandoned"/> is at its cap.</param>
internal sealed class RuleEvaluator(
    IReadOnlyList<RuleDefinition> rules,
    RuleInput input,
    string? languageName,
    RuleOutcome outcome,
    RuleTypeRegistry registry,
    IServiceScopeFactory scopeFactory,
    TimeSpan budget,
    TimeProvider timeProvider,
    CancellationToken requestAborted,
    Action<SuiteSkippedRule, string?> skipped,
    int maxFieldValues,
    int maxFieldChars,
    Action<string> fieldOverCap,
    RuleEvaluator.AbandonedCalls abandoned,
    Action abandonedCap)
{
    /// <summary>Most custom calls abandoned at a budget that may still be running in the process before further custom calls are refused.</summary>
    internal const int MaxAbandonedCalls = 64;

    /// <summary>
    /// Most distinct normalized values of a field the field-value condition reads, bounding memory; a field with more matches its exact analyzed
    /// terms only.
    /// </summary>
    internal const int MaxFieldValues = 10_000;

    /// <summary>
    /// Most characters of a field's indexed values the field-value condition reads, bounding memory whatever the values' length; a field with more
    /// matches its exact analyzed terms only.
    /// </summary>
    internal const int MaxFieldChars = 1_000_000;

    // Normalized values (each with the indexed terms it came from) per field and caps, read once and kept as long as the reader they were read
    // from; a refreshed index gets a new reader.
    private static readonly ConditionalWeakTable<IndexReader, ConcurrentDictionary<(string Field, int MaxValues, int MaxChars), Lazy<FieldValues>>> FieldValueSets = new();

    private readonly string query = RuleSerializer.NormalizeText(input.Query);
    private readonly Dictionary<Type, object> instances = [];
    private readonly List<Task> started = [];
    private CancellationTokenSource? timeout;
    private CancellationTokenSource? linked;
    private AsyncServiceScope? scope;
    private IndexReader reader = null!;
    private Analyzer analyzer = null!;
    private Query? access;
    private FieldInfos? fields;

    /// <summary>Evaluates the unevaluated rules against the searched index and returns the search's final outcome.</summary>
    /// <param name="reader">Reader of the searched index.</param>
    /// <param name="analyzer">The index's analyzer.</param>
    /// <param name="access">The documents the search may return (its access filter, show-only restriction and language), or null for all.</param>
    /// <returns>The engine's outcome with the custom rules that fired merged in, no unevaluated rules, and the skipped rules listed.</returns>
    /// <remarks>Blocks until the custom code finishes or the budget runs out; the search API is synchronous.</remarks>
    public RuleOutcome Finish(IndexReader reader, Analyzer analyzer, Query? access)
    {
        (this.reader, this.analyzer, this.access) = (reader, analyzer, access);
        return FinishAsync().GetAwaiter().GetResult();
    }

    /// <summary>Whether a document the search may return holds the query as one of a field's indexed values.</summary>
    /// <param name="reader">Reader of the searched index.</param>
    /// <param name="analyzer">The index's analyzer.</param>
    /// <param name="access">The documents the search may return, or null for all.</param>
    /// <param name="field">The field.</param>
    /// <param name="query">The query as the visitor typed it.</param>
    /// <param name="maxValues">Most distinct normalized values compared ignoring case.</param>
    /// <param name="maxChars">Most characters of the field's indexed values read to compare them ignoring case.</param>
    /// <param name="overCap">
    /// Called the first time this reader's field is found to have more than <paramref name="maxValues"/> values or <paramref name="maxChars"/>
    /// characters.
    /// </param>
    /// <returns>
    /// True when a live document matching <paramref name="access"/> holds the query analyzed for the field as one term (a tokenized field), or a
    /// value of the field that equals the query ignoring case and whitespace (a keyword field within both caps); false for a blank query.
    /// </returns>
    internal static bool FieldHoldsQuery(
        IndexReader reader,
        Analyzer analyzer,
        Query? access,
        string field,
        string? query,
        int maxValues,
        int maxChars,
        Action overCap)
    {
        string normalized = RuleSerializer.NormalizeText(query);
        if (normalized.Length == 0)
        {
            return false;
        }

        // The reader does not tell how a field was indexed: a tokenized field holds the analyzed terms, found by an exact lookup...
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        string analyzed = Analyze(analyzer, field, normalized);
        if (analyzed.Length > 0)
        {
            candidates.Add(analyzed);
        }

        // ...and a keyword field holds values as given, so the terms whose normalized form is the query's match too, whatever their case. The
        // values are read once per reader, field and caps, even by concurrent first searches.
        var entry = FieldValueSets.GetValue(reader, _ => new())
            .GetOrAdd((field, maxValues, maxChars), key => new(() => new FieldValues(NormalizedValues(reader, key.Field, key.MaxValues, key.MaxChars))))
            .Value;
        if (entry.Values is null)
        {
            // Too many values or characters to hold: the field matches its exact analyzed terms only, said once per reader and field.
            if (Interlocked.Exchange(ref entry.Reported, 1) == 0)
            {
                overCap();
            }
        }
        else if (entry.Values.TryGetValue(normalized, out var terms))
        {
            candidates.UnionWith(terms);
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        // The terms dictionary also holds deleted documents and content the visitor may not see, so a document must match the search's own
        // restrictions; the searcher skips deleted documents.
        var holders = new ConstantScoreQuery(new TermsFilter([.. candidates.Select(term => new Term(field, term))]));
        return new IndexSearcher(reader).Search(SearchExecutor.Restricted(holders, access), 1).TotalHits > 0;
    }

    /// <summary>Reads the distinct values of a field, each trimmed, whitespace-collapsed and lower-cased invariantly.</summary>
    /// <param name="reader">Reader of the searched index.</param>
    /// <param name="field">The field.</param>
    /// <param name="maxValues">Most distinct normalized values read.</param>
    /// <param name="maxChars">Most characters of indexed terms read.</param>
    /// <returns>
    /// Each normalized value with the indexed terms that normalize to it (empty when the field has none), or null when there are more than
    /// <paramref name="maxValues"/> values or the terms have more than <paramref name="maxChars"/> characters together.
    /// </returns>
    private static Dictionary<string, List<string>>? NormalizedValues(IndexReader reader, string field, int maxValues, int maxChars)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        long chars = 0;
        if (MultiFields.GetTerms(reader, field) is { } terms)
        {
            var termsEnum = terms.GetEnumerator();
            while (termsEnum.MoveNext())
            {
                string term = termsEnum.Term.Utf8ToString();
                chars += term.Length;
                if (chars > maxChars)
                {
                    return null;
                }

                string normalized = RuleSerializer.NormalizeText(term);
                if (values.TryGetValue(normalized, out var originals))
                {
                    originals.Add(term);
                }
                else if (values.Count == maxValues)
                {
                    return null;
                }
                else
                {
                    values[normalized] = [term];
                }
            }
        }

        return values;
    }

    /// <summary>The text as the analyzer indexes it for the field: its tokens joined by single spaces.</summary>
    /// <param name="analyzer">The index's analyzer.</param>
    /// <param name="field">The field.</param>
    /// <param name="text">The text.</param>
    /// <returns>The tokens, or an empty string when the text analyzes to none.</returns>
    private static string Analyze(Analyzer analyzer, string field, string text)
    {
        // The analyzer reuses its components per thread, so the stream is consumed to its end and disposed.
        var tokens = new List<string>();
        using var stream = analyzer.GetTokenStream(field, text);
        var term = stream.AddAttribute<ICharTermAttribute>();
        stream.Reset();
        while (stream.IncrementToken())
        {
            tokens.Add(term.ToString());
        }

        stream.End();
        return string.Join(' ', tokens);
    }

    /// <summary>Evaluates the unevaluated rules in run order, then resolves all fired rules together.</summary>
    /// <returns>The final outcome.</returns>
    private async Task<RuleOutcome> FinishAsync()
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
                    if (await EvaluateAsync(rule) is { } result)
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
                        skipped(skippedRule, skip.Failure);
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
                // A call abandoned at the budget may still use the scope's services, so the scope outlives every call it served.
                Task[] running = [.. started.Where(task => !task.IsCompleted)];
                if (running.Length == 0)
                {
                    await created.DisposeAsync();
                }
                else
                {
                    _ = DisposeAfterAsync(created, running);
                }
            }
        }

        return RuleEngine.Resolve(fired, []) with { Skipped = skips };
    }

    /// <summary>Evaluates one rule and, when it fires, applies its actions.</summary>
    /// <param name="rule">A rule holding custom conditions or actions.</param>
    /// <returns>The fired rule with its merged actions, or null when its groups do not match.</returns>
    /// <exception cref="RuleSkippedException">When the rule must be skipped.</exception>
    private async Task<FiredRule?> EvaluateAsync(RuleDefinition rule)
    {
        // Every custom entry is resolved first, so a missing type or unreadable settings skip the rule whatever the other conditions decide.
        var groups = rule.Groups.Select(group => group.Typed.Select(entry => Resolve(RuleTypeKind.Condition, entry)).ToList()).ToList();
        var actions = rule.TypedActions.Select(entry => Resolve(RuleTypeKind.Action, entry)).ToList();

        var context = new RuleConditionContext(input.IndexName, languageName, input.Query, input.Facets, input.ContactGroups, rule.Id);
        if (!await MatchesAsync(rule, groups, context))
        {
            return null;
        }

        var builder = new RuleActionBuilder();
        var actionContext = new RuleActionContext(input.IndexName, languageName, input.Query, rule.Id);
        int checkedFilters = 0;
        foreach (var action in actions)
        {
            await RunAsync(action.Entry.Type, token => ((RuleActionBase)Instance(action.Registration!)).ApplyCore(action.Properties, actionContext, builder, token));

            // A filter on a field the index does not index would hide every result.
            for (; checkedFilters < builder.Filters.Count; checkedFilters++)
            {
                if (!IsIndexed(builder.Filters[checkedFilters].Field))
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

        // The built-in field lookup needs no custom code and no budget, so it decides before custom conditions run.
        foreach (var condition in typed.OrderBy(condition => condition.Registration is not null))
        {
            // An assumed condition counts as met without running its code.
            bool matches = input.Assumes(condition.Entry.Type, condition.Entry.Properties)
                || (condition.Properties is QueryMatchesFieldConditionProperties field && condition.Registration is null
                    ? HoldsQuery(condition.Entry.Type, field.Field)
                    : await RunAsync(condition.Entry.Type, token => ((RuleConditionBase)Instance(condition.Registration!)).EvaluateCore(condition.Properties, context, token)));
            if (matches == any)
            {
                return any;
            }
        }

        return group.Conditions.Count + typed.Count == 0 || !any;
    }

    /// <summary>
    /// Finds the registration of a stored entry and reads its settings into the registered properties class; the built-in
    /// query-matches-a-field-value condition gets no registration, since the evaluator decides it itself.
    /// </summary>
    /// <param name="kind">Whether the entry is a condition or an action.</param>
    /// <param name="entry">The stored entry.</param>
    /// <returns>The registration and the settings (null for a type without settings).</returns>
    /// <exception cref="RuleSkippedException">
    /// When the type is not registered, its settings cannot be read, or a field-value condition names a field the index does not index.
    /// </exception>
    private ResolvedEntry Resolve(RuleTypeKind kind, RuleTypedEntry entry)
    {
        if (kind == RuleTypeKind.Condition && string.Equals(entry.Type, RulePresets.QueryMatchesField, StringComparison.OrdinalIgnoreCase))
        {
            // The parser stored the checked settings, so mostly the field can be wrong: it may not exist in this index.
            QueryMatchesFieldConditionProperties? properties;
            try
            {
                properties = entry.Properties?.Deserialize<QueryMatchesFieldConditionProperties>(RuleSerializer.Options);
            }
            catch (JsonException)
            {
                properties = null;
            }

            return properties is not null && IsIndexed(properties.Field)
                ? new ResolvedEntry(entry, null, properties)
                : throw new RuleSkippedException(entry.Type, SuiteRuleSkipReason.InvalidProperties);
        }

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

    /// <summary>Whether a field holds the query, for the built-in field-value condition.</summary>
    /// <param name="type">The condition's type identifier, named when the rule is skipped.</param>
    /// <param name="field">The field.</param>
    /// <returns>Whether the field holds the query.</returns>
    /// <exception cref="RuleSkippedException">When analyzing or reading the index throws (failed).</exception>
    private bool HoldsQuery(string type, string field)
    {
        try
        {
            return FieldHoldsQuery(reader, analyzer, access, field, input.Query, maxFieldValues, maxFieldChars, () => fieldOverCap(field));
        }
        catch (Exception exception)
        {
            throw new RuleSkippedException(type, SuiteRuleSkipReason.Failed, exception.GetType().FullName);
        }
    }

    /// <summary>Whether the searched index indexes the field.</summary>
    /// <param name="field">The field name.</param>
    /// <returns>True when a segment of the index has the field indexed.</returns>
    private bool IsIndexed(string field) => (fields ??= MultiFields.GetMergedFieldInfos(reader)).FieldInfo(field) is { IsIndexed: true };

    /// <summary>Runs one custom condition or action on the thread pool under the search's budget.</summary>
    /// <typeparam name="T">What the code returns.</typeparam>
    /// <param name="type">The entry's type identifier, named when the rule is skipped.</param>
    /// <param name="run">Creates and calls the custom code with the budget's token.</param>
    /// <returns>What the code returned.</returns>
    /// <exception cref="RuleSkippedException">
    /// When the budget ran out, the request was aborted or too many abandoned calls are still running (timeout), or the code threw (failed).
    /// </exception>
    private async Task<T> RunAsync<T>(string type, Func<CancellationToken, ValueTask<T>> run)
    {
        // Each abandoned call holds a pool thread and its search's scope until it ends, so while too many are still running no new call starts.
        if (abandoned.IsFull)
        {
            abandonedCap();
            throw new RuleSkippedException(type, SuiteRuleSkipReason.Timeout);
        }

        var token = Token();
        Task<T>? call = null;
        try
        {
            token.ThrowIfCancellationRequested();

            // Created here, on the search thread, so evaluation's end sees the scope any call may use. It is the evaluator's own, never the
            // request's, so a call abandoned at the budget never uses services the request has already disposed.
            scope ??= scopeFactory.CreateAsyncScope();

            // The call starts off the search thread, so waiting on the token stops at the budget even when the code (its construction included)
            // blocks synchronously or ignores the token; the abandoned call keeps running, and the search's scope is disposed only after it
            // ends.
            call = Task.Run(() => run(token).AsTask(), token);
            started.Add(call);
            return await call.WaitAsync(token);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            if (call is { IsCompleted: false })
            {
                abandoned.Track(call);
            }

            throw new RuleSkippedException(type, SuiteRuleSkipReason.Timeout);
        }
        catch (Exception exception)
        {
            throw new RuleSkippedException(type, SuiteRuleSkipReason.Failed, exception.GetType().FullName);
        }
    }

    /// <summary>Runs one custom action under the search's budget.</summary>
    /// <param name="type">The action's type identifier, named when the rule is skipped.</param>
    /// <param name="run">Creates and calls the action with the budget's token.</param>
    /// <returns>A task that completes when the action has recorded its effects.</returns>
    /// <exception cref="RuleSkippedException">
    /// When the budget ran out, the request was aborted or too many abandoned calls are still running (timeout), or the action threw (failed).
    /// </exception>
    private Task RunAsync(string type, Func<CancellationToken, ValueTask> run) =>
        RunAsync(type, async token =>
        {
            await run(token);
            return true;
        });

    /// <summary>Disposes a scope the evaluator created once the calls abandoned at the budget have finished; logs nothing.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="running">The abandoned calls.</param>
    /// <returns>A task that never faults.</returns>
    private static async Task DisposeAfterAsync(AsyncServiceScope scope, Task[] running)
    {
        try
        {
            await Task.WhenAll(running).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The calls' failures were already reported as skipped rules.
        }

        try
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nobody waits for this disposal, so a failing scoped service has no one to report to.
        }
    }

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

    /// <summary>The search's instance of a registered condition or action, created on first use from the search's scope.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The instance.</returns>
    /// <exception cref="InvalidOperationException">When a constructor dependency is not registered.</exception>
    private object Instance(RuleTypeRegistration registration)
    {
        if (!instances.TryGetValue(registration.Type, out var instance))
        {
            var services = scope!.Value.ServiceProvider;
            instance = registration.Create(services);
            instances[registration.Type] = instance;
        }

        return instance;
    }

    /// <summary>The normalized values of one field of one reader, and whether exceeding a cap was reported.</summary>
    /// <param name="values">Each value with the indexed terms it came from, or null when the field exceeds a cap.</param>
    private sealed class FieldValues(Dictionary<string, List<string>>? values)
    {
        /// <summary>Each value with the indexed terms it came from, or null when the field exceeds a cap.</summary>
        public Dictionary<string, List<string>>? Values { get; } = values;

        /// <summary>1 once exceeding a cap was reported, else 0.</summary>
        public int Reported;
    }

    /// <summary>Counts the custom calls abandoned at a budget that are still running, against a cap.</summary>
    /// <param name="max">Most abandoned calls that may run before new custom calls are refused.</param>
    internal sealed class AbandonedCalls(int max)
    {
        private int running;

        /// <summary>The counter the searches of the process share, capped at <see cref="MaxAbandonedCalls"/>.</summary>
        public static AbandonedCalls Shared { get; } = new(MaxAbandonedCalls);

        /// <summary>Whether as many abandoned calls as the cap allows are still running.</summary>
        public bool IsFull => Volatile.Read(ref running) >= max;

        /// <summary>Counts an abandoned call until it ends.</summary>
        /// <param name="call">The call, still running.</param>
        public void Track(Task call)
        {
            Interlocked.Increment(ref running);
            _ = call.ContinueWith(_ => Interlocked.Decrement(ref running), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <summary>A stored entry with its registration and settings.</summary>
    /// <param name="Entry">The stored entry.</param>
    /// <param name="Registration">Its registration; null for the built-in field-value condition.</param>
    /// <param name="Properties">Its settings, or null for a type without settings.</param>
    private sealed record ResolvedEntry(RuleTypedEntry Entry, RuleTypeRegistration? Registration, object? Properties);

    /// <summary>Thrown inside the evaluator to skip the rule being evaluated.</summary>
    /// <param name="type">The type identifier that caused the skip.</param>
    /// <param name="reason">Why the rule is skipped.</param>
    /// <param name="failure">Full name of the exception type that caused the skip, or null when none did.</param>
    private sealed class RuleSkippedException(string type, SuiteRuleSkipReason reason, string? failure = null) : Exception
    {
        /// <summary>Full name of the exception type that caused the skip, or null when none did.</summary>
        public string? Failure { get; } = failure;

        /// <summary>The type identifier that caused the skip.</summary>
        public string Type { get; } = type;

        /// <summary>Why the rule is skipped.</summary>
        public SuiteRuleSkipReason Reason { get; } = reason;
    }
}
