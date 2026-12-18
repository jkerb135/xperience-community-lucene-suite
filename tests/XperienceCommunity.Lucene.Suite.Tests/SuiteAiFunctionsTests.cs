using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Ai;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Search;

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

    /// <summary>The functions over the test index and a report clock of 2030-01-31; other services are absent, so a call reaching them fails.</summary>
    internal static SuiteAiFunctions Functions(SearchReportService? reports = null) => new(
        new NamedIndexes((Index, typeof(DefaultLuceneIndexingStrategy)), (SearchReportDatabaseTests.Index, typeof(DefaultLuceneIndexingStrategy))),
        reports ?? new SearchReportService(null!, null!, null!, Options.Create(new SuiteSearchOptions()), new ManualClock(DateTimeOffset.Parse("2030-01-31T12:00:00Z", CultureInfo.InvariantCulture))),
        null!,
        null!,
        null!,
        null!,
        null!,
        null!,
        null!);

    [GeneratedRegex("^[a-z]+(_[a-z]+)*$")]
    private static partial Regex SnakeCase();
}
