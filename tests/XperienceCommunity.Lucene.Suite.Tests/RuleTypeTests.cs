using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class RuleTypeTests
{
    private static readonly Guid A = new("aaaaaaaa-0000-0000-0000-000000000000");
    private static readonly Guid B = new("bbbbbbbb-0000-0000-0000-000000000000");

    [Theory]
    [InlineData("  Coffee   GRINDER ", new[] { "coffee", "grinder" })]
    [InlineData("Straße\tÉCLAIR", new[] { "straße", "éclair" })]
    [InlineData(null, new string[0])]
    [InlineData("   ", new string[0])]
    public void ConditionContext_Words_AreWhatAnIsConditionMatches(string? query, string[] expected)
    {
        var context = new RuleConditionContext("articles", null, query, new Dictionary<string, IReadOnlyList<string>>(), new HashSet<string>(), 1);
        var rule = new RuleDefinition(1, "articles", 1, true, null, null,
            [new RuleQueryCondition(RuleAnchoring.Is, string.Join(' ', context.Words), [], [])], new RuleActions([], [A], [], null));

        var outcome = RuleEngine.Evaluate([rule], new RuleInput("articles", query, new Dictionary<string, IReadOnlyList<string>>(), new HashSet<string>(), DateTime.UtcNow));

        Assert.Equal(expected, context.Words);
        Assert.Equal([1], outcome.FiredRuleIds);
    }

    [Fact]
    public void ActionBuilder_RecordsValidCalls_InOrder()
    {
        var builder = new RuleActionBuilder();
        using var first = JsonDocument.Parse("""{"banner":"old"}""");
        using var second = JsonDocument.Parse("""{"banner":"sale"}""");

        builder.Boost("Brand", "Acme", 100).Pin(A, 1).Hide(B).Filter("Color", "red").Boost("Brand", "Other", -100).Pin(B, 300)
            .Filter("Size", "L").CustomData(first.RootElement).CustomData(second.RootElement);

        Assert.Equal([new RuleBoost("Brand", "Acme", 100), new RuleBoost("Brand", "Other", -100)], builder.Boosts);
        Assert.Equal([new RulePin(A, 1), new RulePin(B, 300)], builder.Pins);
        Assert.Equal([B], builder.Hides);
        Assert.Equal([new RuleFilter("Color", "red"), new RuleFilter("Size", "L")], builder.Filters);
        Assert.Equal("sale", builder.Data!.Value.GetProperty("banner").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-101)]
    public void ActionBuilder_RefusesAStrengthOutOfRange(int strength) =>
        Assert.Equal("strength", Assert.Throws<ArgumentOutOfRangeException>(() => new RuleActionBuilder().Boost("Brand", "Acme", strength)).ParamName);

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void ActionBuilder_RefusesAPositionOutOfRange(int position) =>
        Assert.Equal("position", Assert.Throws<ArgumentOutOfRangeException>(() => new RuleActionBuilder().Pin(A, position)).ParamName);

    [Fact]
    public void ActionBuilder_RefusesCustomDataOver1KB()
    {
        using var large = JsonDocument.Parse(JsonSerializer.Serialize(new { text = new string('x', RuleLimits.UserDataBytes) }));

        Assert.Equal("data", Assert.Throws<ArgumentOutOfRangeException>(() => new RuleActionBuilder().CustomData(large.RootElement)).ParamName);
    }

    [Fact]
    public void ActionBuilder_RefusesMoreBoostsThanARuleMayHave()
    {
        var builder = new RuleActionBuilder();
        for (int i = 0; i < RuleLimits.Boosts; i++)
        {
            builder.Boost("Brand", $"b{i}", 10);
        }

        Assert.Throws<InvalidOperationException>(() => builder.Boost("Brand", "one more", 10));
        Assert.Equal(RuleLimits.Boosts, builder.Boosts.Count);
    }
}
