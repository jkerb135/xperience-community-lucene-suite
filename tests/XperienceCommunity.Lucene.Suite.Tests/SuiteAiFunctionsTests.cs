using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Ai;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed partial class SuiteAiFunctionsTests
{
    internal const string Index = "ai-test";

    // Bug: two functions share a name (one hides the other in a chat client), a name breaks a provider's naming rules, or a parameter is missing
    // from the schema, so the model cannot pass it.
    [Fact]
    public void Functions_HaveUniqueSnakeCaseNames_DescriptionsAndEveryParameterInTheirSchema()
    {
        var functions = Functions().Functions;

        Assert.Equal(functions.Count, functions.Select(function => function.Name).Distinct().Count());
        Assert.All(functions, function =>
        {
            Assert.Matches(SnakeCase(), function.Name);
            Assert.False(string.IsNullOrWhiteSpace(function.Description));
            var parameters = function.UnderlyingMethod!.GetParameters().Where(parameter => parameter.ParameterType != typeof(CancellationToken)).Select(parameter => parameter.Name);
            var properties = function.JsonSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name);
            Assert.Equal(parameters.Order(), properties.Order());
        });
    }

    // Bug: a bad argument throws out of the chat client's function loop instead of telling the model what to fix.
    [Theory]
    [InlineData("search_overview", """{"index":"typo","from":"2030-01-01","to":"2030-01-02"}""", "'typo'")]
    [InlineData("top_searches", """{"index":"typo","from":"2030-01-01","to":"2030-01-02"}""", "'typo'")]
    [InlineData("top_items", """{"index":"typo","from":"2030-01-01","to":"2030-01-02"}""", "'typo'")]
    [InlineData("search_insights", """{"index":"typo","from":"2030-01-01","to":"2030-01-02"}""", "'typo'")]
    [InlineData("list_synonyms", """{"index":"typo"}""", "'typo'")]
    [InlineData("list_stopwords", """{"index":"typo"}""", "'typo'")]
    [InlineData("list_rules", """{"index":"typo"}""", "'typo'")]
    [InlineData("relevance_baseline", """{"index":"typo"}""", "'typo'")]
    [InlineData("search_overview", """{"index":"ai-test","from":"2030-01-05","to":"2030-01-02"}""", "must not be after To")]
    [InlineData("top_searches", """{"index":"ai-test","from":"2030-01-01","to":"2030-02-01"}""", "after today")]
    [InlineData("top_searches", """{"index":"ai-test","from":"2030-01-01","to":"2030-01-02","sort":"best"}""", "'best'")]
    [InlineData("search_overview", """{"index":"ai-test","to":"2030-01-02"}""", "from")]
    [InlineData("search_overview", """{"index":"ai-test","from":"yesterday","to":"2030-01-02"}""", "")]
    public async Task InvalidArguments_ReturnAnErrorResult_ThroughTheFunction(string name, string arguments, string expected)
    {
        var function = Functions().Functions.Single(function => function.Name == name);

        var result = Assert.IsType<JsonElement>(await function.InvokeAsync(new AIFunctionArguments(JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments)!)));

        Assert.Contains(expected, result.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AddLuceneSuite_RegistersTheFunctions()
    {
        var services = new ServiceCollection().AddLuceneSuite();

        Assert.Single(services, service => service.ServiceType == typeof(SuiteAiFunctions));
    }

    // Bug: a proposal over the limits passes, or a valid one comes back with its terms as typed rather than as the admin would save them.
    [Theory]
    [InlineData(21, 5, "terms")]
    [InlineData(2, 101, "terms[0]")]
    public void ValidateSynonym_OverTheLimits_ListsTheErrors(int count, int length, string path)
    {
        var terms = Enumerable.Range(0, count).Select(i => new string((char)('a' + i), length)).ToList();

        var result = Functions().ValidateSynonym(Index, "twoWay", terms);

        Assert.False(result.Valid);
        Assert.Null(result.Synonym);
        Assert.Contains(result.Errors, error => error.Path == path);
    }

    [Fact]
    public void ValidateSynonym_WhenValid_ReturnsTheNormalizedTerms()
    {
        var result = Functions().ValidateSynonym(Index, "twoWay", ["  Lathe ", "Wood   Turner"]);

        Assert.True(result.Valid);
        Assert.Equal(["lathe", "wood turner"], result.Synonym!.Terms);
    }

    // Bug: the rule JSON a model writes is checked against a different shape than the admin saves, so a rule the admin refuses is called valid
    // (or the reverse), or a malformed proposal throws instead of telling the model what to fix. The rule table is absent: nothing is saved.
    [Theory]
    [InlineData("""{"indexName":"ai-test","name":"Lathe","groups":[{"conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"contains","pattern":"lathe"}}]}],"actions":[{"type":"LuceneSuite.Pin","properties":{"itemGuid":"0a000000-0000-0000-0000-00000000000a","position":1}}]}""", "")]
    [InlineData("""{"indexName":"ai-test","name":" ","actions":[{"type":"LuceneSuite.Hide","properties":{"itemGuid":"0a000000-0000-0000-0000-00000000000a"}}]}""", "name")]
    [InlineData("""{"indexName":"ai-test","name":"Lathe","priority":0,"actions":[{"type":"LuceneSuite.Hide","properties":{"itemGuid":"0a000000-0000-0000-0000-00000000000a"}}]}""", "priority")]
    [InlineData("""{"indexName":"typo","name":"Lathe","actions":[{"type":"LuceneSuite.Hide","properties":{"itemGuid":"0a000000-0000-0000-0000-00000000000a"}}]}""", "indexName")]
    [InlineData("""{"indexName":"ai-test","name":"Lathe","groups":[{"conditions":[{"type":"LuceneSuite.Weather"}]}]}""", "groups[0].conditions[0].type")]
    [InlineData("""{"indexName":"ai-test","name":"Lathe","actions":[{"type":"LuceneSuite.Pin","properties":{"itemGuid":"0a000000-0000-0000-0000-00000000000a","position":"first"}}]}""", "actions[0].properties")]
    [InlineData("""{"indexName":"ai-test","name":"Lathe","match":"most","actions":[{"type":"LuceneSuite.Hide","properties":{"itemGuid":"0a000000-0000-0000-0000-00000000000a"}}]}""", "match")]
    public async Task ValidateRule_ReturnsTheErrorsTheAdminWould_AndNoneForAValidRule(string rule, string path)
    {
        var result = await Functions().ValidateRuleAsync(rule);

        Assert.Equal(path.Length == 0, result.Valid);
        Assert.Equal(path.Length == 0 ? [] : [path], result.Errors.Select(error => error.Path).Distinct());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"indexName":"ai-test","name":"Lathe","colour":"red"}""")]
    public async Task ValidateRule_WithTextThatIsNotTheRuleShape_ReturnsAnErrorResult(string rule)
    {
        var function = Functions().Functions.Single(function => function.Name == "validate_rule");

        var result = Assert.IsType<JsonElement>(await function.InvokeAsync(new AIFunctionArguments { ["rule"] = rule }));

        Assert.StartsWith("The rule is not a JSON object", result.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    // Bug: the explanation misses a rule or synonym a search would apply, calls a rule that needs a contact group firing (or leaves it out,
    // though it may fire for some visitors), lists a rule the query cannot fire or a disabled one, or echoes an order number back unmasked.
    [Fact]
    public async Task ExplainQuery_ListsTheSynonymsStopwordsAndRules_WithVisitorConditionsNotEvaluated()
    {
        Guid fires = Guid.NewGuid(), visitor = Guid.NewGuid();
        var rules = new FixedRules(
        [
            Rule(1, fires, new RuleQueryCondition(RuleAnchoring.Contains, "lathe", [], null)),
            Rule(2, visitor, new RuleQueryCondition(RuleAnchoring.Contains, "lathe", [], ["vip"])),
            Rule(3, Guid.NewGuid(), new RuleQueryCondition(RuleAnchoring.Contains, "chisel", [], null)),
            Rule(4, Guid.NewGuid(), new RuleQueryCondition(RuleAnchoring.Contains, "chisel", [], ["vip"])),
            Rule(5, Guid.NewGuid(), new RuleQueryCondition(RuleAnchoring.Contains, "lathe", [], null)) with { Publication = Publication.Draft },
        ]);
        var functions = Functions(
            ruleService: new NamedRules(new() { [fires] = "Lathe pin", [visitor] = "VIP lathe" }),
            rules: rules,
            synonyms: new FixedSynonyms([new SynonymDefinition(1, Index, SynonymKind.TwoWay, null, ["lathe", "turning machine"])]),
            stopwords: new FixedStopwords(["the"]));

        var explanation = await functions.ExplainQueryAsync(Index, "the lathe 1234567");

        Assert.Equal("the lathe {number}", explanation.Query);
        Assert.Equal([new SuiteAiSynonymUse("lathe", "turning machine")], explanation.Synonyms);
        Assert.Equal(["the"], explanation.RemovedStopwords);
        Assert.Equal([("Lathe pin", "fires"), ("VIP lathe", "not_evaluated")], explanation.Rules.Select(rule => (rule.Name, rule.Status)));
    }

    /// <summary>
    /// The functions over the test index with a report clock of 2030-01-31, the built-in rule types and the real rule validation; the
    /// database tables are absent, so a call reaching them (a save among them) fails. Without <paramref name="items"/>, reading titles fails.
    /// </summary>
    internal static SuiteAiFunctions Functions(
        SearchReportService? reports = null, ISuiteRuleService? ruleService = null, RuleProvider? rules = null, SynonymProvider? synonyms = null, StopwordProvider? stopwords = null,
        SuiteItemLookup? items = null, SuiteRelevance? relevance = null)
    {
        var indexes = new NamedIndexes(
            (Index, typeof(DefaultLuceneIndexingStrategy)), (SearchReportDatabaseTests.Index, typeof(DefaultLuceneIndexingStrategy)), (SuiteRelevanceTests.Index, typeof(DefaultLuceneIndexingStrategy)));
        var clock = new ManualClock(DateTimeOffset.Parse("2030-01-31T12:00:00Z", CultureInfo.InvariantCulture));
        var ruleTypes = new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly]);
        return new(
            indexes,
            reports ?? new SearchReportService(null!, null!, null!, Options.Create(new SuiteSearchOptions()), clock),
            null!,
            items!,
            new FixedIndexSettings(new SuiteSearchOptions()),
            ruleService ?? new SuiteRuleService(null!, indexes, ruleTypes, new RuleNames(null!, null!, new CustomerDataPlatformGuard(false))),
            null!,
            null!,
            null!,
            synonyms ?? FixedSynonyms.None,
            stopwords ?? FixedStopwords.None,
            rules ?? new FixedRules([]),
            ruleTypes,
            relevance!,
            clock);
    }

    private static RuleDefinition Rule(int id, Guid guid, RuleQueryCondition condition) =>
        new(id, Index, id, Publication.Always, [condition], new RuleActions([], [], [], null)) { Guid = guid };

    /// <summary>Lists rules with only a GUID and a name, as the rule table would.</summary>
    private sealed class NamedRules(Dictionary<Guid, string> names) : ISuiteRuleService
    {
        public Task<IReadOnlyList<SuiteRule>> ListAsync(string indexName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SuiteRule>>([.. names.Select(name => new SuiteRule { Guid = name.Key, Name = name.Value })]);

        public Task<IReadOnlyList<SuiteRuleError>> ValidateAsync(SuiteRule rule, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SuiteRuleResult> CreateAsync(SuiteRule rule, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SuiteRuleResult> UpdateAsync(SuiteRule rule, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SuiteRule?> GetAsync(Guid guid, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid guid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [GeneratedRegex("^[a-z]+(_[a-z]+)*$")]
    private static partial Regex SnakeCase();
}
