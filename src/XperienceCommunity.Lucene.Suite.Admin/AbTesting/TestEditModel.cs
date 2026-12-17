using System.Text.Json;
using System.Text.Json.Nodes;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.AbTesting;

/// <summary>The test editor form: the status bar, the test's name and description, and its variants.</summary>
[FormCategory(Label = "{$lucenesuite.admin.tests.category.test$}", Order = 1)]
[FormCategory(Label = "{$lucenesuite.admin.tests.category.variants$}", Order = 10)]
public sealed class TestEditModel
{
    /// <summary>Display only: the status bar above the form. Never mapped to or from the stored test.</summary>
    [TestStatusComponent(Order = 0)]
    public string? Status { get; set; }

    /// <summary>The test's name.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.tests.field.name.required$}")]
    [MaxLengthValidationRule(TestInfo.DisplayNameMaxLength)]
    [TextInputComponent(Label = "{$lucenesuite.admin.common.name$}", Order = 2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional notes on what the test checks and why.</summary>
    [TextAreaComponent(Label = "{$lucenesuite.admin.tests.field.description$}", ExplanationText = "{$lucenesuite.admin.tests.field.description.explanation$}", Order = 3)]
    public string? Description { get; set; }

    /// <summary>The variants' JSON (array of <c>{ "key", "name", "trafficPercent", "changes" }</c>, control first).</summary>
    [TestVariantsComponent(Label = "{$lucenesuite.admin.tests.field.variants$}", Order = 11)]
    public string Variants { get; set; } = "[]";

    /// <summary>The stored test's version when the form was loaded; a mismatch at save means someone else changed the test.</summary>
    [RuleHiddenComponent(Order = 50)]
    public string? LoadedVersion { get; set; }
}

/// <summary>Maps between the stored test and <see cref="TestEditModel"/>, and words the test checks' errors for the editor.</summary>
internal static class TestEditMapping
{
    /// <summary>The editor's wording of the shared reasons a test's variants fail, by code; every other reason reads as it does elsewhere in the admin.</summary>
    private static readonly Dictionary<string, string> EditorWording = new(StringComparer.Ordinal)
    {
        [ValidationTexts.TestPercentSum.Code] = "lucenesuite.admin.tests.error.sum",
        [ValidationTexts.TestVariantCount.Code] = "lucenesuite.admin.tests.error.count",
        [ValidationTexts.TestRankingUnregistered.Code] = "lucenesuite.admin.tests.error.unregistered",
        [ValidationTexts.TestRuleNotEnabled.Code] = "lucenesuite.admin.tests.error.notenabled",
        [ValidationTexts.TestRuleNotDisabled.Code] = "lucenesuite.admin.tests.error.notdisabled",
        [ValidationTexts.TestRuleOnAndOff.Code] = "lucenesuite.admin.tests.error.both",
        [ValidationTexts.UnknownRule.Code] = "lucenesuite.admin.tests.error.unknownrule",
    };

    /// <summary>The form of a new test: a control and a variant B at 50% each, without changes.</summary>
    /// <returns>The form model.</returns>
    public static TestEditModel New() => new()
    {
        Variants = Serialize([
            new TestVariantDefinition(TestValidator.Control, LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.variant.control"), 50),
            new TestVariantDefinition("b", LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.variant.defaultname", "B"), 50),
        ]),
    };

    /// <summary>The form values of a stored test.</summary>
    /// <param name="test">The test.</param>
    /// <param name="variants">Its variants, in any order.</param>
    /// <returns>The form model, with the variants in key order and the test's version.</returns>
    public static TestEditModel FromStored(TestInfo test, IEnumerable<TestVariantInfo> variants) => new()
    {
        Name = test.DisplayName,
        Description = test.Description,
        Variants = Serialize([.. UIPages.TestListingPage.Ordered(variants).Select(variant => new TestVariantDefinition(variant.VariantKey, variant.DisplayName, variant.TrafficPercent, variant.Changes))]),
        LoadedVersion = test.Version,
    };

    /// <summary>The variants' JSON as the form holds it; each variant's changes JSON is embedded as an object, or null when it is empty or not an object.</summary>
    /// <param name="variants">The variants.</param>
    /// <returns>The JSON array.</returns>
    public static string Serialize(IEnumerable<TestVariantDefinition> variants) => new JsonArray([.. variants.Select(variant => (JsonNode)new JsonObject
    {
        ["key"] = variant.Key,
        ["name"] = variant.DisplayName,
        ["trafficPercent"] = variant.TrafficPercent,
        ["changes"] = ChangesNode(variant.Changes),
    })]).ToJsonString();

    /// <summary>Reads the form's variants JSON.</summary>
    /// <param name="json">The JSON array the Variants component posts.</param>
    /// <returns>The variants in order, or null with the error at <c>variants</c> when the JSON is not an array of variant objects.</returns>
    public static (IReadOnlyList<TestVariantDefinition>? Variants, IReadOnlyList<RuleError> Errors) Parse(string? json)
    {
        try
        {
            // A duplicate member name is refused while parsing, as malformed JSON, instead of failing later when the object is read.
            if (JsonNode.Parse(json ?? string.Empty, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonArray array)
            {
                return (null, [ValidationTexts.MustBeArray.At("variants")]);
            }

            var variants = new List<TestVariantDefinition>();
            foreach (var node in array)
            {
                if (node is not JsonObject variant)
                {
                    return (null, [ValidationTexts.MustBeArray.At("variants")]);
                }

                // A missing or mistyped member reads as empty, so the test checks report it at its own path.
                variants.Add(new TestVariantDefinition(
                    Text(variant["key"]),
                    Text(variant["name"]),
                    variant["trafficPercent"] is JsonValue percent && percent.TryGetValue(out int value) ? value : 0,
                    variant["changes"] is JsonObject { Count: > 0 } changes ? changes.ToJsonString() : null));
            }

            return (variants, []);
        }
        catch (JsonException)
        {
            return (null, [ValidationTexts.MustBeArray.At("variants")]);
        }
    }

    /// <summary>An error's message as the test editor shows it: its own wording for the shared reasons it rewords, else the admin's.</summary>
    /// <param name="error">An error from the test checks.</param>
    /// <returns>The message in the editor's admin language.</returns>
    public static string Message(RuleError error) =>
        error.Code is { } code && EditorWording.TryGetValue(code, out string? key)
            ? LuceneSuiteAdminResources.Format(key, [.. error.Arguments])
            : LuceneSuiteAdminResources.Message(error);

    /// <summary>Errors with the test editor's messages, for the client, which shows them as they are.</summary>
    /// <param name="errors">The errors.</param>
    /// <returns>The errors in order, each with its path and message.</returns>
    public static IReadOnlyList<RuleError> Localized(IEnumerable<RuleError> errors) => [.. errors.Select(error => new RuleError(error.Path, Message(error)))];

    /// <summary>A variant's changes JSON as a node of the form's JSON.</summary>
    /// <param name="changes">The stored changes JSON, or null.</param>
    /// <returns>The object; null when there are none or they are not an object (the checks then report the stored problem).</returns>
    private static JsonNode? ChangesNode(string? changes)
    {
        try
        {
            return string.IsNullOrWhiteSpace(changes) ? null : JsonNode.Parse(changes) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A JSON string member's text.</summary>
    /// <param name="node">The member.</param>
    /// <returns>Its text; empty when it is missing or not a string.</returns>
    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : string.Empty;
}
