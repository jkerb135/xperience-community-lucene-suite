using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis.Core;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>What became of one registered access filter in a search.</summary>
internal enum SiteAccessStatus
{
    /// <summary>Its conditions apply.</summary>
    Applied,

    /// <summary>It threw or built more conditions than Lucene allows; nothing is shown.</summary>
    Failed,

    /// <summary>It added no condition; nothing is shown.</summary>
    Empty,

    /// <summary>It names a field no document of the index holds, or asks a tokenized field for an exact value; nothing is shown.</summary>
    UnknownField,
}

/// <summary>One registered access filter as a search applied it.</summary>
/// <param name="Name">The filter's class name.</param>
/// <param name="Status">What became of it.</param>
/// <param name="Rule">The conditions it built, before any assumed values; null when it failed or is empty.</param>
/// <param name="UnknownField">The field the index does not hold as the condition needs it, or null.</param>
internal sealed record SiteAccessRule(string Name, SiteAccessStatus Status, AccessGroupCondition? Rule = null, string? UnknownField = null);

/// <summary>What the registered access filters of an index let the visitor see.</summary>
/// <param name="Filter">The documents every filter lets through; null when nothing is restricted.</param>
/// <param name="Rules">The filters, in registration order.</param>
internal sealed record SiteAccessDecision(Query? Filter, IReadOnlyList<SiteAccessRule> Rules)
{
    /// <summary>No registered filter: nothing is restricted.</summary>
    public static SiteAccessDecision None { get; } = new(null, []);
}

/// <summary>
/// The access filters registered with <see cref="RegisterAccessFilterAttribute"/>, read once from the site's assemblies, and their
/// evaluation. A filter that cannot be applied shows nothing.
/// </summary>
internal sealed class SiteAccessFilters
{
    private readonly List<RegisterAccessFilterAttribute> registrations = [];
    private readonly ConcurrentDictionary<(Type, string, SiteAccessStatus, bool), LogThrottle> throttles = new();
    private readonly ConcurrentDictionary<string, byte> missingIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly IServiceScopeFactory scopes;
    private readonly ILuceneIndexManager indexes;
    private readonly TimeProvider clock;
    private readonly ILogger<SiteAccessFilters> logger;

    /// <summary>Reads the registrations of <paramref name="assemblies"/>.</summary>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <param name="scopes">Creates the service scope each filter is created in.</param>
    /// <param name="indexes">Says whether a registration's index exists.</param>
    /// <param name="clock">Times the log throttle.</param>
    /// <param name="logger">Told why a filter shows nothing, and of a registration for an index that does not exist.</param>
    /// <exception cref="InvalidOperationException">
    /// When a registered type is not a concrete <see cref="ISuiteAccessFilter"/>, its <c>Build</c> is asynchronous, its index name is blank or it
    /// is registered twice for an index; lists every problem.
    /// </exception>
    public SiteAccessFilters(IEnumerable<Assembly> assemblies, IServiceScopeFactory scopes, ILuceneIndexManager indexes, TimeProvider clock, ILogger<SiteAccessFilters> logger)
        : this(assemblies.Distinct().SelectMany(assembly => assembly.GetCustomAttributes<RegisterAccessFilterAttribute>()), scopes, indexes, clock, logger)
    {
    }

    /// <summary>Checks and keeps <paramref name="registered"/>, as the constructor over assemblies does.</summary>
    /// <inheritdoc cref="SiteAccessFilters(IEnumerable{Assembly}, IServiceScopeFactory, ILuceneIndexManager, TimeProvider, ILogger{SiteAccessFilters})"/>
    /// <param name="registered">The registrations.</param>
    /// <param name="scopes">Creates the service scope each filter is created in.</param>
    /// <param name="indexes">Says whether a registration's index exists.</param>
    /// <param name="clock">Times the log throttle.</param>
    /// <param name="logger">Told why a filter shows nothing.</param>
    internal SiteAccessFilters(IEnumerable<RegisterAccessFilterAttribute> registered, IServiceScopeFactory scopes, ILuceneIndexManager indexes, TimeProvider clock, ILogger<SiteAccessFilters> logger)
    {
        (this.scopes, this.indexes, this.clock, this.logger) = (scopes, indexes, clock, logger);
        var errors = new List<string>();
        foreach (var registration in registered)
        {
            if (Problem(registration) is { } problem)
            {
                errors.Add($"{registration.Type?.FullName}: {problem}");
            }
            else
            {
                registrations.Add(registration);
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Access filter registrations are not valid:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        }
    }

    /// <summary>
    /// The site's assemblies that can hold a registration: those that reference the Suite. An assembly without Kentico's
    /// <c>AssemblyDiscoverable</c> mark counts too, since a filter left unread would protect nothing without anyone noticing.
    /// </summary>
    /// <returns>The assemblies; loads the application's assemblies.</returns>
    public static IEnumerable<Assembly> ReferencingAssemblies()
    {
        string? suite = typeof(RegisterAccessFilterAttribute).Assembly.GetName().Name;
        return CMS.Core.AssemblyDiscoveryHelper.GetAssemblies(discoverableOnly: false)
            .Where(assembly => Array.Exists(assembly.GetReferencedAssemblies(), reference => reference.Name == suite));
    }

    /// <summary>
    /// Whether an index has a registered filter, so what one visitor may see there can differ from any other's and must not be kept for both.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <returns>True when a filter applies to it.</returns>
    public bool Any(string indexName) => registrations.Exists(registration => AppliesTo(registration, indexName));

    /// <summary>Creates and runs the index's filters for the current visitor.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="languageName">The searched language, or null.</param>
    /// <param name="fields">The index's fields.</param>
    /// <param name="assumed">Values the query tester assumes; null or empty for every other search.</param>
    /// <param name="anonymous">Whether to ask for a visitor nothing is known about instead of the current one.</param>
    /// <returns>The documents every filter lets through, and the filters; runs the site's code.</returns>
    public SiteAccessDecision Decide(string indexName, string? languageName, FieldInfos fields, IReadOnlyList<AssumedAccess>? assumed, bool anonymous)
    {
        ReportMissingIndexes();
        var applying = registrations.FindAll(registration => AppliesTo(registration, indexName));
        if (applying.Count == 0)
        {
            return SiteAccessDecision.None;
        }

        var context = new SuiteAccessContext(indexName, languageName, fields.Where(field => field.IsIndexed).Select(field => field.Name).ToHashSet(StringComparer.Ordinal));
        // A tokenized field is indexed with word frequencies and positions; an exact value would match any document with that one word.
        var keywords = fields.Where(field => field.IsIndexed && field.IndexOptions == IndexOptions.DOCS_ONLY).Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
        var values = (assumed ?? []).GroupBy(access => access.Field, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        var rules = new List<SiteAccessRule>();
        var all = new BooleanQuery();
        foreach (var registration in applying)
        {
            var (rule, filter) = Run(registration.Type, context, keywords, values, anonymous);
            rules.Add(rule);
            if (filter is not null)
            {
                all.Add(filter, Occur.MUST);
            }
        }

        return new SiteAccessDecision(all.Clauses.Count == 0 ? null : all, rules);
    }

    /// <summary>
    /// Whether the index's filters show a document that is being indexed to a visitor nothing is known about, so its text may leave the site. They
    /// are asked for a visitor of the page's website channel without a web request, whatever request triggered the indexing.
    /// </summary>
    /// <param name="indexName">The index the document is for.</param>
    /// <param name="document">The document as written so far; it is not changed.</param>
    /// <param name="item">The item Kentico is indexing; Kentico adds its content type, language and GUID to the document later.</param>
    /// <param name="declared">The indexed fields documents of this type can hold.</param>
    /// <returns>True when every filter lets it through, or none applies; false when one cannot be applied. Runs the site's code; throws when the index cannot be read.</returns>
    public bool ShowsEveryone(string indexName, Document document, IIndexEventItemModel item, IEnumerable<string> declared)
    {
        ReportMissingIndexes();
        var applying = registrations.FindAll(registration => AppliesTo(registration, indexName));
        if (applying.Count == 0)
        {
            return true;
        }

        // Only untokenized fields, as a search demands: an exact value would match one word of a tokenized one.
        var known = new Document
        {
            new StringField(BaseDocumentProperties.CONTENT_TYPE_NAME, item.ContentTypeName, Field.Store.NO),
            new StringField(BaseDocumentProperties.LANGUAGE_NAME, item.LanguageName, Field.Store.NO),
            new StringField(BaseDocumentProperties.ITEM_GUID, item.ItemGuid.ToString(), Field.Store.NO),
        };
        foreach (var field in document.Where(field => field.IndexableFieldType is { IsIndexed: true, IndexOptions: IndexOptions.DOCS_ONLY }))
        {
            known.Add(field);
        }

        var live = LiveFields(indexName);
        var fields = known.Select(field => field.Name).Concat(declared).Concat(live).Append(BaseDocumentProperties.URL).ToHashSet(StringComparer.Ordinal);
        string? channelName = (item as IndexEventWebPageItemModel)?.WebsiteChannelName;
        var all = new BooleanQuery { { new MatchAllDocsQuery(), Occur.MUST } };
        foreach (var registration in applying)
        {
            var visitor = new RequestlessVisitor(channelName);
            // Without a published index, a field this document does not have may still be one other documents will have.
            var context = new SuiteAccessContext(indexName, item.LanguageName, live.Count == 0 ? visitor.Fields(fields) : fields);
            if (Run(registration.Type, context, null, new Dictionary<string, AssumedAccess>(), anonymous: true, visitor).Filter is { } filter)
            {
                all.Add(filter, Occur.MUST);
            }
        }

        // Lucene itself decides on an index of this one document, so the answer is the one a search would give.
        using var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new KeywordAnalyzer())))
        {
            writer.AddDocument(known);
        }

        using var reader = DirectoryReader.Open(directory);
        return new IndexSearcher(reader).Search(all, 1).TotalHits > 0;
    }

    /// <summary>
    /// The indexed fields the published index holds, so a filter is told of fields only other document classes of the index have.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <returns>The field names; none while the index is built or rebuilt, since nothing is published then. Throws when the index cannot be read.</returns>
    private IReadOnlyList<string> LiveFields(string indexName)
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetService<ILuceneSearchService>() is { } search && indexes.GetIndex(indexName) is { } index
            ? search.UseSearcher(index, searcher => MultiFields.GetIndexedFields(searcher.IndexReader).ToList())
            : [];
    }

    /// <summary>Runs one filter in a service scope of its own.</summary>
    /// <param name="type">The filter.</param>
    /// <param name="context">The searched index.</param>
    /// <param name="keywords">The index's untokenized fields; null for one document being indexed, which need not hold every field of the index.</param>
    /// <param name="assumed">The query tester's assumed values by field.</param>
    /// <param name="anonymous">Whether the filter sees a visitor nothing is known about.</param>
    /// <param name="indexing">The visitor a document being indexed is shown to, or null for a search.</param>
    /// <returns>The filter as applied and its documents: null for every document, a query matching nothing when it could not be applied.</returns>
    private (SiteAccessRule Rule, Query? Filter) Run(
        Type type, SuiteAccessContext context, HashSet<string>? keywords, IReadOnlyDictionary<string, AssumedAccess> assumed, bool anonymous,
        RequestlessVisitor? indexing = null)
    {
        try
        {
            var access = new SuiteAccessFilterBuilder();
            using (var scope = scopes.CreateScope())
            {
                var services = scope.ServiceProvider;
                void Build()
                {
                    var filter = (ISuiteAccessFilter)ActivatorUtilities.CreateInstance(services, type);
                    using (filter as IDisposable)
                    {
                        filter.Build(access, context);
                    }
                }

                if (indexing is not null)
                {
                    AnonymousVisitor.Run(services.GetService<IHttpContextAccessor>(), indexing, services, Build);
                }
                else if (anonymous)
                {
                    AnonymousVisitor.Run(services.GetService<IHttpContextAccessor>(), services, Build);
                }
                else
                {
                    Build();
                }
            }

            var rule = new AccessGroupCondition(false, [.. access.Conditions]);
            if (rule.Conditions.Count == 0)
            {
                return Nothing(new SiteAccessRule(type.Name, SiteAccessStatus.Empty), type, context.IndexName, indexing is not null, null);
            }

            // A condition on a field no document holds is a typing error or an index to rebuild: beside an alternative it would silently do nothing.
            if (keywords is not null
                && (rule.Fields.FirstOrDefault(field => !context.Fields.Contains(field)) ?? rule.KeywordFields.FirstOrDefault(field => !keywords.Contains(field))) is { } unknown)
            {
                return Nothing(new SiteAccessRule(type.Name, SiteAccessStatus.UnknownField, rule, unknown), type, context.IndexName, indexing is not null, null);
            }

            return (new SiteAccessRule(type.Name, SiteAccessStatus.Applied, rule),
                rule.Conditions.All(condition => condition is AccessEverythingCondition) ? null : rule.Assume(assumed).ToQuery());
        }
        catch (Exception exception)
        {
            return Nothing(new SiteAccessRule(type.Name, SiteAccessStatus.Failed), type, context.IndexName, indexing is not null, exception);
        }
    }

    /// <summary>The result of a filter that could not be applied; logged at most once a minute per filter, index and reason.</summary>
    /// <param name="rule">What became of the filter.</param>
    /// <param name="type">The filter.</param>
    /// <param name="indexName">The searched index.</param>
    /// <param name="indexing">Whether the filter was asked about a document being indexed rather than by a search.</param>
    /// <param name="exception">What the filter threw, or null.</param>
    /// <returns>The filter with a query that matches no document.</returns>
    private (SiteAccessRule Rule, Query Filter) Nothing(SiteAccessRule rule, Type type, string indexName, bool indexing, Exception? exception)
    {
        if (throttles.GetOrAdd((type, indexName.ToLowerInvariant(), rule.Status, indexing), _ => new LogThrottle(clock, TimeSpan.FromMinutes(1))).ShouldLog())
        {
            string reason = rule.Status switch
            {
                SiteAccessStatus.Empty => "it added no condition (call Everything() to show every document)",
                SiteAccessStatus.UnknownField => $"no document of the index holds the field {rule.UnknownField}, or the field is tokenized and cannot be compared with an exact value",
                _ when exception is UnknownValueException unknown => $"it asks for {unknown.Value}, which is not known outside a visitor's request",
                _ => "it failed",
            };
            logger.LogWithoutText(LogLevel.Error, exception,
                "Lucene Suite {Effect} index {Index}: access filter {Filter} could not be applied, because {Reason} (further failures suppressed for a minute).",
                indexing ? "sends no text for embedding from" : "shows nothing from", indexName, type.FullName, reason);
        }

        return (rule, new BooleanQuery());
    }

    /// <summary>Logs, once each, the registrations that protect nothing because no index has their name.</summary>
    private void ReportMissingIndexes()
    {
        foreach (var registration in registrations)
        {
            if (registration.IndexName is { } name && !missingIndexes.ContainsKey(name) && indexes.GetIndex(name) is null && missingIndexes.TryAdd(name, 0))
            {
                logger.LogError("Lucene Suite: access filter {Filter} is registered for index {Index}, which does not exist, so it protects nothing. Check the name.",
                    registration.Type.FullName, name);
            }
        }
    }

    /// <summary>Whether a registration applies to an index.</summary>
    /// <param name="registration">The registration.</param>
    /// <param name="indexName">The index, compared ignoring case.</param>
    /// <returns>True for the registration's index, or any when it names none.</returns>
    private static bool AppliesTo(RegisterAccessFilterAttribute registration, string indexName) =>
        registration.IndexName is null || string.Equals(registration.IndexName, indexName, StringComparison.OrdinalIgnoreCase);

    /// <summary>What is wrong with a registration.</summary>
    /// <param name="registration">The registration, not yet kept.</param>
    /// <returns>The problem, or null.</returns>
    private string? Problem(RegisterAccessFilterAttribute registration) => registration switch
    {
        { Type: null } => "no type is given.",
        { Type: { } type } when !typeof(ISuiteAccessFilter).IsAssignableFrom(type) || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters => "it is not a concrete class implementing ISuiteAccessFilter.",
        { IndexName: { } name } when string.IsNullOrWhiteSpace(name) => "the index name is blank; leave it out to apply the filter to every index.",
        // What an async void method adds after its first await would be lost, and with it a restriction.
        { Type: { } type } when type.GetInterfaceMap(typeof(ISuiteAccessFilter)).TargetMethods[0].IsDefined(typeof(AsyncStateMachineAttribute)) => "Build must not be async.",
        _ when registrations.Exists(other => other.Type == registration.Type && string.Equals(other.IndexName, registration.IndexName, StringComparison.OrdinalIgnoreCase)) => "it is registered twice for the same index.",
        _ => null,
    };
}
