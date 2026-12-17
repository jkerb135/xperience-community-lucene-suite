using XperienceCommunity.Lucene.Suite.AbTesting;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TestRuleLookupTests
{
    private static readonly Guid Promote = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Seasonal = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid Drafted = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");

    // Bug: the rules editor marks rules of a Draft or of another index's test, misses a variant's change, or reports off as on.
    [Fact]
    public void RulesInRunningTest_ListEachVariantsChange_OfTheIndexsRunningTestOnly()
    {
        var running = Test("products", 7, "Promo off", ("b", $$"""{"rulesOff":["{{Promote}}"]}"""), ("c", $$"""{"rulesOff":["{{Promote}}"],"rulesOn":["{{Seasonal}}"]}"""));
        var elsewhere = Test("articles", 8, "Other", ("b", $$"""{"rulesOff":["{{Drafted}}"]}"""));
        var draft = Test("products", 9, "Draft", ("b", $$"""{"rulesOn":["{{Drafted}}"]}"""));
        var provider = new FixedTests(running, elsewhere) { NotRunning = [draft] };

        var rules = provider.RulesInRunningTest("PRODUCTS");

        Assert.Equal([Promote, Seasonal], rules.Keys.Order());
        Assert.Equal([new TestRuleChange(7, "Promo off", "b", false), new TestRuleChange(7, "Promo off", "c", false)], rules[Promote]);
        Assert.Equal([new TestRuleChange(7, "Promo off", "c", true)], rules[Seasonal]);
        Assert.Empty(provider.RulesInRunningTest("no-test"));
    }

    /// <summary>A valid test of an index with the given variants besides the control, splitting the traffic evenly enough.</summary>
    private static TestDefinition Test(string index, int id, string name, params (string Key, string Changes)[] variants)
    {
        TestVariantDefinition[] all =
        [
            .. variants.Select(variant => new TestVariantDefinition(variant.Key, variant.Key, 100 / (variants.Length + 1), variant.Changes)),
            new(TestValidator.Control, "Control", 100 - (variants.Length * (100 / (variants.Length + 1)))),
        ];
        return new TestDefinition(Guid.NewGuid(), index, all)
        {
            TestId = id,
            DisplayName = name,
            VariantChanges = all.ToDictionary(variant => variant.Key, variant => TestVariantChanges.Parse(variant.Changes, "changes").Changes!),
        };
    }
}
