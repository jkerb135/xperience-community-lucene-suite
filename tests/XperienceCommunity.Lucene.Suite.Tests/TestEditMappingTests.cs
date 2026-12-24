using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.AbTesting;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TestEditMappingTests
{
    // Bug: the test editor shows the developers' wording, or one reason's text under another, for the reasons it rewords.
    [Theory]
    [InlineData("tests.variants.sum", "The traffic must add up to 100% (it adds up to 90%).", 90)]
    [InlineData("tests.variants.count", "A test needs 2 to 4 variants, control included.", 2, 4)]
    [InlineData("tests.ranking.unregistered", "This ranking method is not registered on the site. Choose another, or ask a developer to register Acme.Rank.", "Acme.Rank")]
    [InlineData("tests.rules.notenabled", "This rule is no longer published, so it can't be turned off. Remove it from this list.")]
    [InlineData("tests.rules.notdisabled", "This rule is now published for everyone, so it can't be turned on for this variant only. Remove it from this list.")]
    [InlineData("tests.rules.both", "This rule is in both lists. Remove it from one.")]
    [InlineData("rule.unknown", "This rule was deleted. Remove it from this list.")]
    public void RewordedReasons_UseTheTestEditorsWording(string code, string expected, params object[] arguments)
    {
        var text = typeof(ValidationTexts).GetFields().Select(field => field.GetValue(null)).OfType<ValidationText>().Single(text => text.Code == code);

        Assert.Equal(expected, TestEditMapping.Message(text.At("variants[1]", arguments)));
    }

    // Bug: a test's variants lose a member or their changes on the way through the form, or junk is saved instead of reported (a duplicate
    // member name fails the command instead).
    [Fact]
    public void Variants_RoundTripThroughTheForm_AndAnythingButAnArrayOfVariantsIsAnErrorAtVariants()
    {
        TestVariantDefinition[] variants =
        [
            new("control", "Control", 50, null),
            new("b", "Lighter", 50, """{"settings":{"synonymWeight":0.4},"rulesOff":["0a1b2c3d-0000-4000-8000-00000000000a"]}"""),
        ];

        var (parsed, errors) = TestEditMapping.Parse(TestEditMapping.Serialize(variants));

        Assert.Empty(errors);
        Assert.Equal(variants, parsed);
        string[] junk =
        [
            "{}", "[1]", "not json", "",
            """[{"key":"control","key":"b","name":"Control","trafficPercent":50}]""",
            """[{"key":"b","name":"B","trafficPercent":50,"changes":{"rulesOff":[],"rulesOff":[]}}]""",
        ];
        foreach (string json in junk)
        {
            var (none, error) = TestEditMapping.Parse(json);
            Assert.Null(none);
            Assert.Equal("variants", Assert.Single(error).Path);
        }
    }
}
