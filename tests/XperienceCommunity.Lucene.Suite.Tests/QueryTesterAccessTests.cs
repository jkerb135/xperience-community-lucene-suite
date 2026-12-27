using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The query tester's assumed access values and the access filters in words.</summary>
public class QueryTesterAccessTests
{
    // Bug: the last day is cut at midnight, so a document published that afternoon is missing.
    [Fact]
    public void AssumedDays_CoverTheWholeLastDay_InUtc()
    {
        var access = Assert.Single(QueryTesterAccess.Map([new() { Field = "Published", From = "2026-01-01", To = "2026-01-31" }]));

        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), access.From);
        Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1), access.To);
    }

    // Bug: the endpoint trusts the panel, so a hand-made request sends thousands of values, or an unreadable date ends in a server error.
    [Fact]
    public void ValuesTheSearchCannotTake_AreRefusedWithAMessage()
    {
        List<QueryTesterAssumedAccess?>[] refused =
        [
            [null],
            [new() { Field = " " }],
            [new() { Field = "Type" }, new() { Field = "Type" }],
            [.. Enumerable.Range(0, 11).Select(i => new QueryTesterAssumedAccess { Field = $"F{i}" })],
            [new() { Field = "Type", Values = [.. Enumerable.Range(0, 21).Select(i => $"v{i}")] }],
            [new() { Field = "Type", Values = [new string('x', 257)] }],
            [new() { Field = "Published", From = "31.1.2026" }],
            [new() { Field = "Published", To = "9999-12-31" }],
            [new() { Field = "Published", From = "2026-02-01", To = "2026-01-31" }],
        ];

        Assert.All(refused, assumed => Assert.Throws<ArgumentException>(() => QueryTesterAccess.Map(assumed)));
        Assert.Empty(QueryTesterAccess.Map(null));
    }

    // Bug: a nested group loses its parentheses, so "A or (B and C)" reads as another rule; or assumed values are not shown.
    [Fact]
    public void AFilter_ReadsAsItsRule_WithAndWithoutTheAssumedValues()
    {
        var rule = Built(access => access.AnyOf(any => any.Field("Type", "Product").AllOf(all => all.Field("Audience", "trade").Range("Published", null, new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc)))));

        var plain = Assert.Single(QueryTesterAccess.Describe([rule], []));
        var assumed = Assert.Single(QueryTesterAccess.Describe([rule], [new AssumedAccess("Audience", ["public"], null, null)]));

        Assert.Equal("Type = Product or (Audience = trade and Published up to 2026-01-31 UTC)", plain.Rule);
        Assert.Null(plain.AssumedRule);
        Assert.Equal("Type = Product or (Audience = public and Published up to 2026-01-31 UTC)", assumed.AssumedRule);
        Assert.Equal([("Type", false), ("Audience", false), ("Published", true)], plain.Fields.Select(field => (field.Name, field.IsDate)));
    }

    // Bug: a filter that shows nothing looks like one that works, or a rule of hundreds of values floods the page.
    [Fact]
    public void AFilterThatShowsNothing_SaysWhy_AndALongRuleIsCutWithACount()
    {
        var filters = QueryTesterAccess.Describe(
            [new SiteAccessRule("Broken", SiteAccessStatus.Failed), Built(access => access.Field("Audiense", "x")) with { Status = SiteAccessStatus.UnknownField, UnknownField = "Audiense" }], []);
        string? rule = Assert.Single(QueryTesterAccess.Describe([Built(access => access.AnyOf(any => Enumerable.Range(0, 300).ToList().ForEach(i => any.Field("Sku", $"s{i}"))))], [])).Rule;

        Assert.Equal(["failed", "unknownField"], filters.Select(filter => filter.Status));
        Assert.Equal("Audiense", filters[1].UnknownField);
        Assert.All(filters, filter => Assert.Empty(filter.Fields));
        Assert.EndsWith("Sku = s19 or 280 more", rule);
    }

    /// <summary>A filter as the search reports it after it applied.</summary>
    /// <param name="build">Builds the filter.</param>
    /// <returns>The applied filter.</returns>
    private static SiteAccessRule Built(Action<SuiteAccessFilterBuilder> build)
    {
        var access = new SuiteAccessFilterBuilder();
        build(access);
        return new SiteAccessRule("Articles", SiteAccessStatus.Applied, new AccessGroupCondition(false, [.. access.Conditions]));
    }
}
