using System.Text.Json;

using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Rules;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Runs a developer's properties class through Kentico's form engine as the rule editor does; needs Kentico's services.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RulePropertiesFormDatabaseTests
{
    private static readonly Type Sample = typeof(RulePropertiesSample);

    [DatabaseFact]
    public async Task Items_CarryEachFieldsComponentLabelExplanationAndOptions_InTheDeclaredOrder()
    {
        await LeaveTestContext();

        var items = (await Form().Items(Sample, null, CancellationToken.None)).OfType<IFormComponentClientProperties>().ToList();

        Assert.Equal(
            [
                ("Phrase", "@kentico/xperience-admin-base/TextInput", "Phrase"),
                ("MinimumResults", "@kentico/xperience-admin-base/NumberInput", "Minimum results"),
                ("WholeWords", "@kentico/xperience-admin-base/Checkbox", "Match whole words"),
                ("Channel", "@kentico/xperience-admin-base/DropDownSelector", "Channel"),
                ("Device", "@kentico/xperience-admin-base/RadioGroup", "Device"),
                ("Notes", "@kentico/xperience-admin-base/TextArea", "Notes"),
            ],
            items.Select(item => (item.Name, item.ComponentName, item.Label)));
        Assert.Equal("Text the query must contain.", items[0].ExplanationText);
        Assert.True(items[0].Required);
        Assert.Equal(["Website", "Mobile app"], ((DropDownClientProperties)items[3]).Options.Select(option => option.Text));
        Assert.Equal(["any", "desktop", "mobile"], ((RadioGroupClientProperties)items[4]).Options.Select(option => option.Value));
        Assert.Equal(("web", "any"), (items[3].Value, items[4].Value));
    }

    [DatabaseFact]
    public async Task Bind_ReturnsTheTypedObject_AndItsStoredJsonLoadsBackIntoTheItems_WithTheFieldTheEditorCannotRender()
    {
        await LeaveTestContext();
        var form = Form();

        var bound = await form.Bind(Sample, Posted(phrase: "coffee", minimum: 3, notes: "kept"), CancellationToken.None);

        Assert.Empty(bound.Errors);
        var model = Assert.IsType<RulePropertiesSample>(bound.Model);
        Assert.Equal(("coffee", 3, true, "app", "mobile", "kept"), (model.Phrase, model.MinimumResults, model.WholeWords, model.Channel, model.Device, model.Notes));

        var reloaded = (await form.Items(Sample, bound.Values, CancellationToken.None)).OfType<IFormComponentClientProperties>().ToDictionary(item => item.Name, item => item.Value);
        Assert.Equal(("coffee", 3, true, "app", "mobile", "kept"), (reloaded["Phrase"], reloaded["MinimumResults"], reloaded["WholeWords"], reloaded["Channel"], reloaded["Device"], reloaded["Notes"]));
    }

    [DatabaseFact]
    public async Task Bind_ReturnsEachFailingFieldsOwnError_AndNoObject()
    {
        await LeaveTestContext();

        var bound = await Form().Bind(Sample, Posted(phrase: "", minimum: 0, notes: null), CancellationToken.None);

        Assert.Null(bound.Model);
        Assert.Null(bound.Values);
        Assert.Equal(["MinimumResults", "Phrase"], bound.Errors.Keys.Order(StringComparer.Ordinal));
        // The minimum rule's own message names its limit; a generic "invalid" message would not.
        Assert.Contains("1", bound.Errors["MinimumResults"], StringComparison.Ordinal);
        Assert.NotEqual(bound.Errors["Phrase"], bound.Errors["MinimumResults"]);
    }

    private static RulePropertiesForm Form()
    {
        var services = KenticoServices.Value;
        return new RulePropertiesForm(services.GetRequiredService<IFormItemCollectionProvider>(), services.GetRequiredService<IFormDataBinder>());
    }

    // Field values as the client posts them: keyed by property name.
    private static Dictionary<string, JsonElement> Posted(string phrase, int minimum, string? notes) => new()
    {
        [nameof(RulePropertiesSample.Phrase)] = JsonSerializer.SerializeToElement(phrase),
        [nameof(RulePropertiesSample.MinimumResults)] = JsonSerializer.SerializeToElement(minimum),
        [nameof(RulePropertiesSample.WholeWords)] = JsonSerializer.SerializeToElement(true),
        [nameof(RulePropertiesSample.Channel)] = JsonSerializer.SerializeToElement("app"),
        [nameof(RulePropertiesSample.Device)] = JsonSerializer.SerializeToElement("mobile"),
        [nameof(RulePropertiesSample.Notes)] = JsonSerializer.SerializeToElement(notes),
    };
}
