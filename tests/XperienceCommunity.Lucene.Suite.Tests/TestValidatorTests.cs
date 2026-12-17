using XperienceCommunity.Lucene.Suite.AbTesting;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TestValidatorTests
{
    // Bug: a valid test with the fewest or the most variants is refused.
    [Theory]
    [InlineData("control:50,b:50")]
    [InlineData("control:25,b:25,c:25,d:25")]
    public void ValidTest_WithTwoOrFourVariants_IsAccepted(string variants) =>
        Assert.Empty(TestValidator.Validate("Ranking", Variants(variants)));

    // Bug: a rule is not enforced, or its error lands at a path the editor cannot show next to the field.
    [Theory]
    [InlineData(null, "control:50,b:50", "name", "requiredmaxlength")]
    [InlineData("   ", "control:50,b:50", "name", "requiredmaxlength")]
    [InlineData("201", "control:50,b:50", "name", "requiredmaxlength")]
    [InlineData("Ranking", "control:100", "variants", "tests.variants.count")]
    [InlineData("Ranking", "control:20,b:20,c:20,d:20,b:20", "variants", "tests.variants.count")]
    [InlineData("Ranking", "b:50,c:50", "variants", "tests.variants.control")]
    [InlineData("Ranking", "control:50,control:50", "variants[1].key", "tests.variant.keytaken")]
    [InlineData("Ranking", "control:50,e:50", "variants[1].key", "tests.variant.key")]
    [InlineData("Ranking", "control:50,B:50", "variants[1].key", "tests.variant.key")]
    [InlineData("Ranking", "control:50,b:40", "variants", "tests.variants.sum")]
    [InlineData("Ranking", "control:100,b:0", "variants[1].trafficPercent", "oneto")]
    [InlineData("Ranking", "control:110,b:-10", "variants[1].trafficPercent", "oneto")]
    [InlineData("Ranking", "control:50,b:50:", "variants[1].name", "requiredmaxlength")]
    [InlineData("Ranking", "control:50,b:50:101", "variants[1].name", "requiredmaxlength")]
    public void EachRule_IsRefusedAtItsPath(string? name, string variants, string path, string code)
    {
        var errors = TestValidator.Validate(name == "201" ? new string('n', 201) : name, Variants(variants));

        Assert.Contains(errors, error => error.Path == path && error.Code == code);
    }

    // Bug: the validator stops at the first error, so an editor fixes one field per save.
    [Fact]
    public void EveryError_IsReportedAtOnce()
    {
        var errors = TestValidator.Validate("", Variants("b:30,x:30:"));

        Assert.Equal(
            ["name", "variants", "variants", "variants[1].key", "variants[1].name"],
            errors.Select(error => error.Path).Order(StringComparer.Ordinal));
    }

    // Bug: huge percents overflow the sum and throw instead of reporting it.
    [Fact]
    public void HugePercents_AreReported_NotThrown() =>
        Assert.Contains(TestValidator.Validate("Ranking", Variants("control:2147483647,b:2147483647")), error => error.Code == "tests.variants.sum");

    private const string EnabledRule = "11111111-1111-1111-1111-111111111111";
    private const string DisabledRule = "22222222-2222-2222-2222-222222222222";

    private static readonly TestChangeContext Context = new(
        new Dictionary<Guid, bool> { [Guid.Parse(EnabledRule)] = true, [Guid.Parse(DisabledRule)] = false },
        id => id is "LuceneSuite.Standard" or "Acme.Semantic");

    // Bug: a valid variant with every kind of change is refused.
    [Fact]
    public void VariantWithEveryKindOfChange_IsAccepted() =>
        Assert.Empty(TestValidator.Validate("Ranking", WithChanges(
            $$"""
            {"settings":{"fieldWeights":{"Title":5,"Body":1},"synonymWeight":0.5,"typoEnabled":true,"typoMinWordLength":5,"typoTwoEditMinLength":9,"suggestionDidYouMeanBelow":0},
             "rankingMethod":"Acme.Semantic","rulesOff":["{{EnabledRule}}"],"rulesOn":["{{DisabledRule}}"]}
            """), Context));

    // Bug: a change that cannot run (out of range, unknown, unregistered, a rule in the wrong state) is saved and then silently ignored or
    // breaks the variant's searches; or its error lands where the editor cannot show it.
    [Theory]
    [InlineData("""{"settings":{"synonymWeight":2}}""", "variants[1].changes.settings.synonymWeight", "settings.weight")]
    [InlineData("""{"settings":{"synonymMaxExpansions":"many"}}""", "variants[1].changes.settings.synonymMaxExpansions", "wrongtype")]
    [InlineData("""{"settings":{"facetValuesPerDimension":0}}""", "variants[1].changes.settings.facetValuesPerDimension", "settings.between")]
    [InlineData("""{"settings":{"typoMinWordLength":6,"typoTwoEditMinLength":5}}""", "variants[1].changes.settings.typoTwoEditMinLength", "settings.between")]
    [InlineData("""{"settings":{"fieldWeights":{"Title":0}}}""", "variants[1].changes.settings.fieldWeights.Title", "settings.fieldweights.weight")]
    [InlineData("""{"settings":{"typoMaxCandidates":3}}""", "variants[1].changes.settings.typoMaxCandidates", "member.unknown")]
    [InlineData("""{"settings":[]}""", "variants[1].changes.settings", "mustbeobject")]
    [InlineData("""{"ranking":"Acme.Semantic"}""", "variants[1].changes.ranking", "member.unknown")]
    [InlineData("""{"rankingMethod":""}""", "variants[1].changes.rankingMethod", "requiredmaxlength")]
    [InlineData("""{"rankingMethod":"Acme.Missing"}""", "variants[1].changes.rankingMethod", "tests.ranking.unregistered")]
    [InlineData("""{"rulesOff":"all"}""", "variants[1].changes.rulesOff", "mustbearray")]
    [InlineData("""{"rulesOff":["not-a-guid"]}""", "variants[1].changes.rulesOff[0]", "wrongtype")]
    [InlineData("""{"rulesOff":["33333333-3333-3333-3333-333333333333"]}""", "variants[1].changes.rulesOff[0]", "rule.unknown")]
    [InlineData("""{"rulesOff":["22222222-2222-2222-2222-222222222222"]}""", "variants[1].changes.rulesOff[0]", "tests.rules.notenabled")]
    [InlineData("""{"rulesOn":["11111111-1111-1111-1111-111111111111"]}""", "variants[1].changes.rulesOn[0]", "tests.rules.notdisabled")]
    [InlineData("""{"rulesOff":["22222222-2222-2222-2222-222222222222"],"rulesOn":["22222222-2222-2222-2222-222222222222"]}""", "variants[1].changes.rulesOn[0]", "tests.rules.both")]
    [InlineData("""not json""", "variants[1].changes", "mustbeobject")]
    public void EachChangeRule_IsRefusedAtItsPath(string changes, string path, string code) =>
        Assert.Contains(TestValidator.Validate("Ranking", WithChanges(changes), Context), error => error.Path == path && error.Code == code);

    // Bug: changes past the size cap are stored, making every running search parse a huge document.
    [Fact]
    public void OversizedChanges_AreRefused() =>
        Assert.Contains(
            TestValidator.Validate("Ranking", WithChanges($$"""{"rulesOff":[{{string.Join(',', Enumerable.Repeat($"\"{EnabledRule}\"", 200))}}]}"""), Context),
            error => error.Path == "variants[1].changes" && error.Code == "properties.toolarge");

    // Bug: the control changes the index, so there is no baseline to compare the variants with.
    [Fact]
    public void ControlWithChanges_IsRefused()
    {
        TestVariantDefinition[] variants = [new("control", "Current", 50, """{"rankingMethod":"Acme.Semantic"}"""), new("b", "New", 50)];

        Assert.Contains(TestValidator.Validate("Ranking", variants, Context), error => error.Path == "variants[0].changes" && error.Code == "tests.control.changes");
        Assert.Empty(TestValidator.Validate("Ranking", [variants[0] with { Changes = "{}" }, variants[1]], Context));
    }

    /// <summary>A control without changes and a variant b with the given changes, 50/50.</summary>
    private static TestVariantDefinition[] WithChanges(string changes) => [new("control", "Current", 50), new("b", "New", 50, changes)];

    /// <summary>Variants from comma-separated "key:percent" or "key:percent:name" ("101" as the name stands for a 101-character name).</summary>
    private static TestVariantDefinition[] Variants(string specs) =>
    [
        .. specs.Split(',').Select(spec => spec.Split(':')).Select(parts => new TestVariantDefinition(
            parts[0],
            parts.Length < 3 ? "Variant " + parts[0] : parts[2] == "101" ? new string('v', 101) : parts[2],
            int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture))),
    ];
}
