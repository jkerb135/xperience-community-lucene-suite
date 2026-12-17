using System.Text.Json;

using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Rules;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The rule editor's commands over one condition's or action's settings, through Kentico's form engine; needs Kentico's services.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RuleEntryCommandsDatabaseTests
{
    private static readonly RuleTypeRegistry Registry = new([typeof(RulePropertiesSample).Assembly, typeof(RuleTypeRegistry).Assembly]);

    // Bug: the form shows the type's defaults instead of what was saved, or does not find the type when the stored identifier's case differs.
    [DatabaseFact]
    public async Task EntryForm_ReturnsTheDevelopersTypeItems_HoldingTheStoredValues()
    {
        await LeaveTestContext();
        var stored = JsonSerializer.SerializeToElement(new { phrase = "chuck", minimumResults = 3 });

        var result = await RuleTypes.Form(Registry, Form(), new RuleEntryFormArguments { Kind = "condition", Type = "tests.editor.SAMPLE", Stored = stored }, CancellationToken.None);

        Assert.Null(result.Error);
        var values = result.Items.OfType<IFormComponentClientProperties>().ToDictionary(item => item.Name, item => item.Value);
        Assert.Equal(("chuck", 3), (values["Phrase"], values["MinimumResults"]));
    }

    // Bug: a value under its minimum passes, or comes back without the field's own message; valid values are not returned as stored.
    [DatabaseFact]
    public async Task EntryValidate_ReturnsEachFieldsError_OrTheValuesAsStored()
    {
        await LeaveTestContext();

        var failed = await RuleTypes.Validate(Registry, Form(), Arguments(minimum: 0), CancellationToken.None);
        var passed = await RuleTypes.Validate(Registry, Form(), Arguments(minimum: 2), CancellationToken.None);

        Assert.Null(failed.Values);
        Assert.Contains("1", Assert.Single(failed.Errors, error => error.Key == nameof(RulePropertiesSample.MinimumResults)).Value, StringComparison.Ordinal);
        Assert.Empty(passed.Errors);
        Assert.Equal(("coffee", 2), (passed.Values!.Value.GetProperty("phrase").GetString(), passed.Values.Value.GetProperty("minimumResults").GetInt32()));

        static RuleEntryValidateArguments Arguments(int minimum) => new()
        {
            Kind = "condition",
            Type = RulePropertiesSampleCondition.Identifier,
            Values = new()
            {
                [nameof(RulePropertiesSample.Phrase)] = JsonSerializer.SerializeToElement("coffee"),
                [nameof(RulePropertiesSample.MinimumResults)] = JsonSerializer.SerializeToElement(minimum),
            },
        };
    }

    // Bug: an unregistered type (or a kind the editor does not know) throws or looks like a type without settings, so the editor cannot say it is kept as saved.
    [Theory]
    [InlineData("condition", "Acme.Gone")]
    [InlineData("action", RulePropertiesSampleCondition.Identifier)]
    [InlineData("filter", RulePropertiesSampleCondition.Identifier)]
    [InlineData(null, null)]
    public async Task EntryCommands_RefuseAnUnknownType(string? kind, string? type)
    {
        // The form engine is never reached for an unknown type.
        var form = await RuleTypes.Form(Registry, null!, new RuleEntryFormArguments { Kind = kind, Type = type }, CancellationToken.None);
        var validation = await RuleTypes.Validate(Registry, null!, new RuleEntryValidateArguments { Kind = kind, Type = type }, CancellationToken.None);

        Assert.NotNull(form.Error);
        Assert.Empty(form.Items);
        Assert.Equal(form.Error, validation.Error);
        Assert.Null(validation.Values);
    }

    private static RulePropertiesForm Form()
    {
        var services = KenticoServices.Value;
        return new RulePropertiesForm(services.GetRequiredService<IFormItemCollectionProvider>(), services.GetRequiredService<IFormDataBinder>());
    }
}
