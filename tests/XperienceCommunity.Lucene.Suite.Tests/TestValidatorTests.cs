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

    /// <summary>Variants from comma-separated "key:percent" or "key:percent:name" ("101" as the name stands for a 101-character name).</summary>
    private static TestVariantDefinition[] Variants(string specs) =>
    [
        .. specs.Split(',').Select(spec => spec.Split(':')).Select(parts => new TestVariantDefinition(
            parts[0],
            parts.Length < 3 ? "Variant " + parts[0] : parts[2] == "101" ? new string('v', 101) : parts[2],
            int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture))),
    ];
}
