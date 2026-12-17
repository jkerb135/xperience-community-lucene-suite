using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

using CMS.Core;

using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Membership;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class RuleEditModelTests
{
    private const string Pin = """{"itemGuid":"11111111-1111-1111-1111-111111111111","position":2}""";
    private const string Hide = "22222222-2222-2222-2222-222222222222";

    // The built-in types and this test assembly's developer types.
    private static readonly RuleTypeRegistry Types = new([typeof(RuleTypeTests).Assembly, typeof(RuleTypeRegistry).Assembly]);

    private static StoredRule Stored(string actions) => new(
        5, "Coffee", null, true, 3, null, null,
        """[{"anchoring":"contains","pattern":"coffee"}]""", actions,
        new DateTime(2026, 10, 11, 8, 30, 15, 123, DateTimeKind.Utc));

    // Bug: a rule stored without groups opens in that shape, or the current editor's fields lose the boosts, custom data or the version token.
    [Fact]
    public void FromRule_OpensTheGroupedShape_FillsTheCurrentEditorsFields_AndCarriesTheVersion()
    {
        var model = RuleEditMapping.FromRule(Stored($$$"""{"pins":[{{{Pin}}}],"boosts":[{"field":"Type","value":"Article","strength":40}],"userData":{"banner":"x"}}"""));

        Assert.Equal("""{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"contains","pattern":"coffee"}}]}]}""", model.Conditions);
        Assert.Equal(["LuceneSuite.Pin", "LuceneSuite.Boost", "LuceneSuite.CustomData"], JsonNode.Parse(model.Actions)!.AsArray().Select(entry => entry!["type"]!.GetValue<string>()));
        Assert.Equal("""[{"field":"Type","value":"Article","strength":40}]""", model.Boosts);
        Assert.Equal("x", JsonNode.Parse(model.UserData!)!["banner"]!.GetValue<string>());
        Assert.Equal((3, true), (model.Priority, model.Enabled));
        Assert.False(RuleEditMapping.IsStale(model.LoadedVersion, Stored("{}")));
    }

    [Fact]
    public void PinsHidesAndFilterSetting_RoundTripThroughTheForm()
    {
        string stored = $$$"""{"pins":[{{{Pin}}}],"hides":["{{{Hide}}}"],"pinsRespectFilters":false,"boosts":[{"field":"Old","value":"x","strength":5}]}""";

        var model = RuleEditMapping.FromRule(Stored(stored));
        var actions = JsonNode.Parse(RuleEditMapping.ActionsJson(model))!;

        Assert.False(model.PinsRespectFilters);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(stored), actions));
    }

    [Fact]
    public void ActionsJson_DropsEmptyLists_AndAddsCustomData()
    {
        var model = new RuleEditModel { Boosts = "[]", Pins = "[]", Hides = " ", UserData = """{"a":1}""" };

        var actions = JsonNode.Parse(RuleEditMapping.ActionsJson(model))!.AsObject();

        Assert.Equal(["userData", "pinsRespectFilters"], actions.Select(property => property.Key));
        Assert.Equal(1, actions["userData"]!["a"]!.GetValue<int>());
        Assert.True(actions["pinsRespectFilters"]!.GetValue<bool>());
    }

    [Fact]
    public void Validate_RefusesAnItemBothPinnedAndHidden_OnTheHide()
    {
        var model = RuleEditMapping.FromRule(Stored($$"""{"pins":[{{Pin}}]}"""));
        model.Hides = """["11111111-1111-1111-1111-111111111111"]""";

        Assert.Equal(["actions[1].properties.itemGuid"], RuleEditMapping.Validate(model, Stored("{}"), "articles").Errors.Select(error => error.Path));
    }

    [Fact]
    public void HidesConflictRule_NamesOverlappingItems_AndIgnoresMalformedJson()
    {
        string pins = $"[{Pin}]";

        Assert.Contains("11111111-1111-1111-1111-111111111111", RuleHidesConflictValidationRule.Conflict("""["11111111-1111-1111-1111-111111111111"]""", pins));
        Assert.Null(RuleHidesConflictValidationRule.Conflict($"""["{Hide}"]""", pins));
        Assert.Null(RuleHidesConflictValidationRule.Conflict("[{", pins));
        Assert.Null(RuleHidesConflictValidationRule.Conflict("""["11111111-1111-1111-1111-111111111111"]""", "[1]"));
    }

    [Fact]
    public void ValidateAndApply_StoreNormalizedJson_AndPreservePins()
    {
        var stored = Stored($$"""{"pins":[{{Pin}}]}""");
        var model = RuleEditMapping.FromRule(stored);
        model.Conditions = """[{"anchoring":"contains","pattern":"  Coffee  GRINDER "}]""";
        model.Boosts = """[{"field":"Type","value":"Article","strength":50}]""";

        var result = RuleEditMapping.Validate(model, stored, "articles");
        var saved = RuleEditMapping.Apply(model, result.Definition!, stored);

        Assert.Empty(result.Errors);
        Assert.Contains("\"pattern\":\"coffee grinder\"", saved.Conditions);
        Assert.Equal(["LuceneSuite.Pin", "LuceneSuite.Boost"], JsonNode.Parse(saved.Actions)!.AsArray().Select(entry => entry!["type"]!.GetValue<string>()));
    }

    // Bug: a save through the current editor, which never shows them, drops conditions and actions of types this site does not register.
    [Fact]
    public void UnknownConditionsAndActions_AreKept_WhenTheCurrentEditorSaves()
    {
        var stored = Stored("""[{"type":"Acme.Promote","properties":{"brand":"Acme","boost":3}},{"type":"LuceneSuite.Hide","properties":{"itemGuid":"22222222-2222-2222-2222-222222222222"}}]""") with
        {
            Conditions = """{"match":"all","groups":[{"match":"any","conditions":[{"type":"Acme.CartValue","properties":{"minimum":50}}]}]}""",
        };
        var model = RuleEditMapping.FromRule(stored);
        model.Boosts = """[{"field":"Type","value":"Article","strength":40}]""";

        var saved = RuleEditMapping.Apply(model, RuleEditMapping.Validate(model, stored, "articles").Definition!, stored);

        Assert.Contains("""{"type":"Acme.CartValue","properties":{"minimum":50}}""", saved.Conditions, StringComparison.Ordinal);
        Assert.Contains("""{"type":"Acme.Promote","properties":{"brand":"Acme","boost":3}}""", saved.Actions, StringComparison.Ordinal);
        Assert.Equal(["LuceneSuite.Hide", "LuceneSuite.Boost", "Acme.Promote"], JsonNode.Parse(saved.Actions)!.AsArray().Select(entry => entry!["type"]!.GetValue<string>()));
    }

    // Bug: opening a rule stored without groups and saving it changes which searches it fires on, or the current editor no longer reads its conditions.
    [Theory]
    [MemberData(nameof(RuleEngineTests.ConditionsWithoutGroups), MemberType = typeof(RuleEngineTests))]
    public void RuleStoredWithoutGroups_SavesInTheGroupedShape_FiringOnTheSameSearches_AndTheCurrentEditorStillReadsIt(string conditions)
    {
        var stored = Stored($$"""{"hides":["{{Hide}}"]}""") with { Conditions = conditions };
        var model = RuleEditMapping.FromRule(stored);
        var saved = RuleEditMapping.Apply(model, RuleEditMapping.Validate(model, stored, "articles").Definition!, stored);
        var before = Definition(stored);
        var after = Definition(saved);

        Assert.StartsWith("{", saved.Conditions, StringComparison.Ordinal);
        Assert.StartsWith("[", saved.Actions, StringComparison.Ordinal);
        RuleEngineTests.AssertSameFiring(before, after);
        Assert.Equal(RuleSerializer.WriteLegacy(before)!.Value.Conditions, RuleEditMapping.LegacyConditions(RuleEditMapping.FromRule(saved).Conditions));

        static RuleDefinition Definition(StoredRule rule) => RuleSerializer.Parse(new RuleMetadata(1, "articles", 1, true, null, null), rule.Conditions, rule.Actions).Definition!;
    }

    // Bug: after a save writes per-pin settings, the current editor's checkbox no longer shows them or no longer changes them.
    [Fact]
    public void PinsFilterSetting_SurvivesASave_AndTheCheckboxStillChangesIt()
    {
        var first = Save(Stored($$"""{"pins":[{{Pin}}],"pinsRespectFilters":false}"""), respectFilters: null);
        var reopened = RuleEditMapping.FromRule(first);
        var second = Save(first, respectFilters: true);

        Assert.False(reopened.PinsRespectFilters);
        Assert.DoesNotContain("respectFilters", reopened.Pins, StringComparison.Ordinal);
        Assert.Contains("\"respectFilters\":true", second.Actions, StringComparison.Ordinal);

        static StoredRule Save(StoredRule stored, bool? respectFilters)
        {
            var model = RuleEditMapping.FromRule(stored);
            model.PinsRespectFilters = respectFilters ?? model.PinsRespectFilters;
            return RuleEditMapping.Apply(model, RuleEditMapping.Validate(model, stored, "articles").Definition!, stored);
        }
    }

    // Bug: the editor's save path skips the name check rules saved from code get, so a name only the form's field rule catches is stored.
    [Theory]
    [InlineData(" ")]
    [InlineData(201)]
    public void Validate_RefusesABlankOrTooLongName_WithTheSharedCheck(object name)
    {
        var stored = Stored($$"""{"pins":[{{Pin}}]}""");
        var model = RuleEditMapping.FromRule(stored);
        model.DisplayName = name as string ?? new string('n', (int)name);

        Assert.Equal(["metadata.name"], RuleEditMapping.Validate(model, stored, "articles").Errors.Select(error => error.Path));
    }

    [Fact]
    public void Validate_ReportsErrorsByPath_IncludingNoActions()
    {
        var stored = Stored("{}");
        var model = new RuleEditModel { DisplayName = "x", Priority = 0, Conditions = """[{"anchoring":"contains","pattern":""}]""" };

        var paths = RuleEditMapping.Validate(model, stored, "articles").Errors.Select(error => error.Path).Order(StringComparer.Ordinal);

        Assert.Equal(["actions", "conditions[0].pattern", "metadata.priority"], paths);
    }

    [Fact]
    public void IsStale_WhenTheRowChangedAfterLoading()
    {
        var stored = Stored("{}");
        string loaded = RuleEditMapping.VersionOf(stored);

        var changed = stored with { LastModified = stored.LastModified.AddMilliseconds(1) };

        Assert.True(RuleEditMapping.IsStale(loaded, changed));
        Assert.True(RuleEditMapping.IsStale(null, stored));
    }

    [Theory]
    [InlineData(RuleJsonSection.Conditions, """[{"anchoring":"contains","pattern":""},{"facets":[{"dimension":"d","value":""}]}]""", "conditions[0].pattern,conditions[1].facets[0].value")]
    [InlineData(RuleJsonSection.Conditions, "[{", "conditions")]
    [InlineData(RuleJsonSection.Conditions, "[]", "")]
    [InlineData(RuleJsonSection.Conditions, """{"groups":[{"conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is"}}]}]}""", "groups[0].conditions[0].properties.pattern")]
    [InlineData(RuleJsonSection.Boosts, """[{"field":"Type","value":"a","strength":0}]""", "actions.boosts[0].strength")]
    [InlineData(RuleJsonSection.Boosts, "[{", "actions.boosts")]
    [InlineData(RuleJsonSection.Boosts, "[]", "")]
    [InlineData(RuleJsonSection.Pins, $$$"""[{{{Pin}}},{"itemGuid":"33333333-3333-3333-3333-333333333333","position":2}]""", "actions.pins[1].position")]
    [InlineData(RuleJsonSection.Pins, """[{"itemGuid":"33333333-3333-3333-3333-333333333333","position":301}]""", "actions.pins[0].position")]
    [InlineData(RuleJsonSection.Pins, "[{", "actions.pins")]
    [InlineData(RuleJsonSection.Pins, "[]", "")]
    [InlineData(RuleJsonSection.Hides, $"""["{Hide}","{Hide}"]""", "actions.hides[1]")]
    [InlineData(RuleJsonSection.Hides, "[{", "actions.hides")]
    [InlineData(RuleJsonSection.Hides, "[]", "")]
    [InlineData(RuleJsonSection.UserData, "[1]", "actions.userData")]
    [InlineData(RuleJsonSection.UserData, "{", "actions.userData")]
    [InlineData(RuleJsonSection.UserData, "  ", "")]
    [InlineData(RuleJsonSection.UserData, """{"a":1}""", "")]
    public void SectionValidator_ReportsOnlyItsOwnPaths(RuleJsonSection section, string json, string expected) =>
        Assert.Equal(expected, string.Join(",", RuleSectionValidator.Validate(section, json).Select(error => error.Path).Order(StringComparer.Ordinal)));

    // Bug: a condition reads in the listing as something else than it matches (wrong subject, preset, developer type or count), or an unknown type is hidden.
    [Theory]
    [InlineData("[]", "Every search")]
    [InlineData("""{"match":"any","groups":[{"match":"all","conditions":[]}]}""", "Every search")]
    [InlineData("""[{"anchoring":"contains","pattern":"coffee"}]""", "Query contains 'coffee'")]
    [InlineData("""[{"anchoring":"startsWith","pattern":"coff"}]""", "Query starts with 'coff'")]
    [InlineData("""[{"anchoring":"is","pattern":""},{"contexts":["vip"]}]""", "Empty query +1")]
    [InlineData("""[{"facets":[{"dimension":"Brand","value":"Acme"}],"contexts":["a","b"]}]""", "Facet Brand is 'Acme' +1")]
    [InlineData("""[{}]""", "Any query")]
    [InlineData("""{"groups":[{"conditions":[{"type":"LuceneSuite.VisitorContext","properties":{"contexts":["VIP","b2b","c"]}}]}]}""", "Visitor in 'VIP' or 2 more")]
    [InlineData("""{"groups":[{"conditions":[{"type":"LuceneSuite.VisitorContext","properties":{"contexts":["VIP"]}}]}]}""", "Visitor in 'VIP'")]
    [InlineData("""{"groups":[{"conditions":[{"type":"LuceneSuite.QueryMatchesField","properties":{"field":"Brand"}}]}]}""", "Query matches a Brand value")]
    [InlineData("""{"groups":[{"conditions":[{"type":"tests.minimumwords"}]},{"conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"gouge"}},{"type":"Acme.Cart"}]}]}""", "Minimum words +2")]
    [InlineData("""{"groups":[{"conditions":[{"type":"Acme.Cart","properties":{"min":5}}]}]}""", "Unknown type 'Acme.Cart'")]
    [InlineData("[{", "Invalid — open to fix")]
    public void ConditionsSummary(string json, string expected) => Assert.Equal(expected, RuleSummaries.Conditions(json, Types));

    // Bug: an action count, a developer type's name or an unknown action goes missing from the listing, or a rule without actions reads as invalid.
    [Theory]
    [InlineData("{}", "None")]
    [InlineData("[]", "None")]
    [InlineData($$$"""{"pins":[{{{Pin}}}],"hides":["{{{Hide}}}","33333333-3333-3333-3333-333333333333"],"boosts":[{"field":"a","value":"b","strength":1}],"userData":{}}""", "1 pin, 2 hides, 1 boost, data")]
    [InlineData($$$$"""[{"type":"Tests.Promote"},{"type":"LuceneSuite.Pin","properties":{{{{Pin}}}}},{"type":"Acme.Gone"},{"type":"tests.promote"},{"type":"LuceneSuite.CustomData","properties":{"data":{}}},{"type":"Acme.Other"}]""", "1 pin, data, Promote (2), 2 unknown actions")]
    [InlineData("""[{"type":"Acme.Gone"}]""", "1 unknown action")]
    [InlineData("{", "Invalid — open to fix")]
    [InlineData("""{"pins":[],"pins":[1]}""", "Invalid — open to fix")]
    public void ActionsSummary(string json, string expected) => Assert.Equal(expected, RuleSummaries.Actions(json, Types));

    [Theory]
    [InlineData($$$"""{"pins":[{{{Pin}}}],"boosts":[{"field":"a","value":"b","strength":1}]}""", "pin")]
    [InlineData($$$"""{"pins":[],"boosts":[{"field":"a","value":"b","strength":1}],"hides":["{{{Hide}}}"]}""", "boost")]
    [InlineData($$$$"""[{"type":"LuceneSuite.Hide","properties":{"itemGuid":"{{{{Hide}}}}"}},{"type":"LuceneSuite.CustomData","properties":{"data":{"a":1}}}]""", "hide")]
    [InlineData("""{"userData":{"a":1}}""", "data")]
    [InlineData("""[{"type":"Acme.Gone"}]""", null)]
    [InlineData("{}", null)]
    [InlineData("", null)]
    [InlineData("{", null)]
    [InlineData("[]", null)]
    [InlineData("""{"pins":[],"pins":[1]}""", null)]
    public void PrimaryAction(string json, string? expected) => Assert.Equal(expected, RuleSummaries.PrimaryAction(json));

    [Fact]
    public void FieldMessage_SummarizesStructuredSections_AndShowsCustomDataErrors()
    {
        RuleError[] two = [new("conditions[0].pattern", "a"), new("conditions[1].pattern", "b")];

        Assert.Equal("Fix the 2 highlighted problems.", RuleJsonValidationRule.Message(RuleJsonSection.Conditions, two));
        Assert.Equal("Must be a JSON object.", RuleJsonValidationRule.Message(RuleJsonSection.UserData, [new("actions.userData", "Must be a JSON object.")]));
    }

    [Fact]
    public void Status_IsNeverMappedToOrFromTheStoredRule()
    {
        var stored = Stored($$$"""{"pins":[{{{Pin}}}],"userData":{"a":1}}""");
        var model = RuleEditMapping.FromRule(stored);
        var plain = RuleEditMapping.FromRule(stored);
        model.Status = "Expired";

        Assert.Null(plain.Status);
        Assert.Equal(RuleEditMapping.ActionsJson(plain), RuleEditMapping.ActionsJson(model));
        Assert.Equal(
            RuleEditMapping.Apply(plain, RuleEditMapping.Validate(plain, stored, "articles").Definition!, stored),
            RuleEditMapping.Apply(model, RuleEditMapping.Validate(model, stored, "articles").Definition!, stored));
        Assert.DoesNotContain(typeof(StoredRule).GetProperties(), property => property.Name == nameof(RuleEditModel.Status));
    }

    // Bug: each open and save of an unchanged rule rewrites it (a new shape or order every time), or the current editor loses part of a condition.
    [Fact]
    public void OpenAndSave_StoresIdenticalJson_AfterTheFirstSave()
    {
        string conditions = """[{"anchoring":"contains","pattern":"coffee","facets":[{"dimension":"ContentType","value":"Article"}],"contexts":["VIPs","mobile"]}]""";
        string actions = $$"""{"pins":[{{Pin}}],"hides":["{{Hide}}"],"boosts":[{"field":"Type","value":"Article","strength":40}],"userData":{"banner":"x"},"pinsRespectFilters":false}""";
        var first = Save(Stored(actions) with { Conditions = conditions });
        var second = Save(first);

        Assert.Equal(conditions, RuleEditMapping.LegacyConditions(RuleEditMapping.FromRule(first).Conditions));
        Assert.Equal((first.Conditions, first.Actions), (second.Conditions, second.Actions));

        static StoredRule Save(StoredRule stored)
        {
            var model = RuleEditMapping.FromRule(stored);
            return RuleEditMapping.Apply(model, RuleEditMapping.Validate(model, stored, "articles").Definition!, stored);
        }
    }

    [Theory]
    [InlineData(true, null, null, "Active", "fires on matching searches")]
    [InlineData(true, "2026-10-13T00:00:00", null, "Scheduled", "starts 2026-10-13 00:00 UTC")]
    [InlineData(true, null, "2026-10-12T09:00:00Z", "Expired", "ended 2026-10-12 09:00 UTC")]
    [InlineData(true, null, "2026-10-12T05:00:00-04:00", "Expired", "ended 2026-10-12 09:00 UTC")]
    [InlineData(true, "2026-10-12T09:00:00", "2026-10-12T09:00:01", "Active", "fires on matching searches")]
    [InlineData(false, "2026-10-13T00:00:00", null, "Disabled", null)]
    public void StatusCommand_UsesTheListingRule_OnUtcInstants(bool enabled, string? from, string? until, string status, string? detail)
    {
        var now = new DateTime(2026, 10, 12, 9, 0, 0, DateTimeKind.Utc);
        var fromUtc = RuleStatusFormComponent.ParseUtc(from, TimeZoneInfo.Utc);
        var untilUtc = RuleStatusFormComponent.ParseUtc(until, TimeZoneInfo.Utc);

        var result = RuleStatusFormComponent.Describe(enabled, fromUtc, untilUtc, now);

        Assert.Equal((status, detail), (result.Status, result.Detail));
        Assert.Equal(RuleListing.Of(enabled, fromUtc, untilUtc, now).ToString(), result.Status);
    }

    [Theory]
    [InlineData("Conditions", "[{\"anchoring\":\"contains\",\"pattern\":\"\"}]", "conditions[0]")]
    [InlineData("Boosts", "[{\"field\":\"\",\"value\":\"x\",\"factor\":2}]", "actions.boosts[0]")]
    [InlineData("Pins", "[{\"itemGuid\":\"not-a-guid\",\"position\":1}]", "actions.pins[0]")]
    [InlineData("Hides", "[\"not-a-guid\"]", "actions.hides[0]")]
    [InlineData("UserData", "{}", "section")]
    [InlineData("1", "[]", "section")]
    [InlineData(null, "[]", "section")]
    public async Task ValidateSectionCommand_UsesTheSectionValidator_AndRejectsOtherSections(string? section, string json, string pathPrefix)
    {
        // The commands need no page state; the Kentico base constructor would need its IoC container.
        var page = (RuleCreatePage)RuntimeHelpers.GetUninitializedObject(typeof(RuleCreatePage));

        var result = await page.ValidateSection(new RuleJsonValidationArguments { Section = section, Value = json }, CancellationToken.None);

        Assert.Contains(result.Result.Errors, error => error.Path.StartsWith(pathPrefix, StringComparison.Ordinal));
        if (pathPrefix == "section")
        {
            Assert.Equal(RuleEditPageBase.UnknownSectionMessage, Assert.Single(result.Result.Errors).Message);
        }
    }

    [Fact]
    public async Task RuleStatusCommand_DescribesTheFormValues()
    {
        // The commands need no page state; the Kentico base constructor would need its IoC container.
        var page = (RuleCreatePage)RuntimeHelpers.GetUninitializedObject(typeof(RuleCreatePage));

        var result = await page.RuleStatus(new RuleStatusArguments { Enabled = false, ValidFromUtc = "2999-01-01T00:00:00" });

        Assert.Equal(("Disabled", null), (result.Result.Status, result.Result.Detail));
    }

    [Theory]
    [InlineData("2026-10-13T00:00:00", "2026-10-13T05:00:00.0000000Z")]
    [InlineData("2026-10-13T04:00:00.000Z", "2026-10-13T04:00:00.0000000Z")]
    [InlineData("2026-10-13T00:00:00-04:00", "2026-10-13T04:00:00.0000000Z")]
    [InlineData("", null)]
    [InlineData("not a date", null)]
    [InlineData(null, null)]
    public void StatusCommand_ReadsADateWithoutAnOffset_AsServerTime(string? value, string? expected) =>
        Assert.Equal(expected, RuleStatusFormComponent.ParseUtc(value, RuleDateTests.UtcMinus5)?.ToString("O", CultureInfo.InvariantCulture));

    // Bug: the built-in types show their resource keys, lose their icons or their place before developers' types, or a developer's type loses its texts.
    [Fact]
    public void TypeList_HasTheBuiltInTypesFirst_InEnglishWithTheirIcons_ThenDevelopersTypesWithTheirTexts()
    {
        var types = RuleTypes.List(new RuleTypeRegistry([typeof(RuleTypeTests).Assembly, typeof(RuleTypeRegistry).Assembly])).Types.ToList();

        Assert.Equal(
            [
                ("LuceneSuite.QueryText", "condition", "Query text", "xp-magnifier"),
                ("LuceneSuite.Facet", "condition", "Facet value", "xp-funnel"),
                ("LuceneSuite.VisitorContext", "condition", "Visitor context", "xp-users"),
                ("LuceneSuite.QueryMatchesField", "condition", "Query matches a field value", "xp-tag"),
                ("LuceneSuite.Pin", "action", "Pin", "xp-pin"),
                ("LuceneSuite.Hide", "action", "Hide", "xp-eye-slash"),
                ("LuceneSuite.Boost", "action", "Boost", "xp-arrows-v"),
                ("LuceneSuite.CustomData", "action", "Custom data", "xp-braces"),
            ],
            types.Take(8).Select(type => (type.Identifier, type.Kind, type.DisplayName, type.IconName)));
        Assert.All(types.Take(8), type => Assert.True(type.IsPreset));
        Assert.Equal("Places an item at a fixed position.", types[4].Description);

        var sample = Assert.Single(types, type => type.Identifier == RulePropertiesSampleCondition.Identifier);
        Assert.Equal(("condition", "Sample phrase", "Matches a sample phrase.", "xp-puzzle", true, false), (sample.Kind, sample.DisplayName, sample.Description, sample.IconName, sample.HasProperties, sample.IsPreset));
        var words = Assert.Single(types, type => type.Identifier == "Tests.MinimumWords");
        Assert.Equal(("Long queries.", "xp-magnifier"), (words.Description, words.IconName));
        Assert.True(types.FindIndex(type => type.Identifier == "Tests.Promote") > types.FindIndex(type => type.Kind == "condition" && !type.IsPreset));
    }

    [Fact]
    public void FacetValuesRequest_SearchesTheIndexAlone_WithoutRulesSynonymsContextsOrAnalytics()
    {
        var request = RuleConditionsFormComponent.FacetValuesRequest("articles");

        Assert.Equal(("articles", "", 1, false, false, false), (request.IndexName, request.Query, request.PageSize, request.ApplyRules, request.ApplySynonyms, request.TrackAnalytics));
        Assert.Empty(request.Contexts);
        Assert.Empty(request.Facets);
    }

    [Fact]
    public async Task FacetValues_UseThePagesIndex_AndFailClosed()
    {
        var search = new RecordingSearch(null);
        var log = new RecordingEventLog();

        var facets = (await Conditions(search, log, indexIdentifier: 7).FacetValues()).Result;
        Assert.Null(facets.Error);
        Assert.Equal("ContentType", Assert.Single(facets.Facets).Dimension);
        Assert.Equal("articles", Assert.Single(search.Requests).IndexName);

        Assert.Equal(RuleItemsFormComponent.IndexMissingMessage, (await Conditions(search, log, indexIdentifier: 8).FacetValues()).Result.Error);
        Assert.Equal(RuleItemsFormComponent.IndexMissingMessage, (await Conditions(search, log, indexIdentifier: 0).FacetValues()).Result.Error);
        Assert.Single(search.Requests);

        var failed = (await Conditions(new RecordingSearch(new InvalidOperationException("boom")), log, indexIdentifier: 7).FacetValues()).Result;
        Assert.Equal((RuleConditionsFormComponent.FacetValuesError, 0), (failed.Error, failed.Facets.Count));
        Assert.Single(log.Events);
    }

    [Fact]
    public async Task ContactGroups_ReturnNothing_WithoutASignedInUserWithContactGroupsView()
    {
        // A null user short-circuits before the permission evaluator and the contact group provider (both null here).
        var result = (await Conditions(new RecordingSearch(null), new RecordingEventLog(), indexIdentifier: 7).ContactGroups()).Result;

        Assert.False(result.Allowed);
        Assert.False(result.CustomerDataPlatform);
        Assert.Empty(result.Groups);
    }

    [Fact]
    public async Task ContactGroups_UnderTheCustomerDataPlatform_SayWhy_WithoutReadingTheUserOrTheGroups()
    {
        // The user accessor and the contact group provider are null here, so reading either would throw.
        var conditions = new RuleConditionsFormComponent(
            new NoLocalization(), new OneIndexManager(), new RecordingSearch(null), null!, null!, null!, new RecordingEventLog(), Guard(cdpEnabled: true));

        var result = (await conditions.ContactGroups()).Result;

        Assert.True(result.CustomerDataPlatform);
        Assert.False(result.Allowed);
        Assert.Empty(result.Groups);
    }

    private static RuleConditionsFormComponent Conditions(ISuiteSearchService search, IEventLogService log, int indexIdentifier) =>
        new(new NoLocalization(), new OneIndexManager(), search, null!, new NoUser(), null!, log, Guard(cdpEnabled: false)) { IndexIdentifier = indexIdentifier };

    private static ServiceProvider Guard(bool cdpEnabled) =>
        new ServiceCollection().AddSingleton(new CustomerDataPlatformGuard(cdpEnabled)).BuildServiceProvider();

    private sealed class OneIndexManager : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(int identifier)
        {
            if (identifier != 7)
            {
                return null;
            }

            // LuceneIndex has only an internal constructor; the command reads nothing but the name.
            var index = (LuceneIndex)RuntimeHelpers.GetUninitializedObject(typeof(LuceneIndex));
            typeof(LuceneIndex).GetField("<IndexName>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(index, "articles");
            return index;
        }

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex? GetIndex(string indexName) => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    private sealed class RecordingSearch(Exception? failure) : ISuiteSearchService
    {
        public List<SuiteSearchRequest> Requests { get; } = [];

        public SuiteSearchResponse Search(SuiteSearchRequest request)
        {
            Requests.Add(request);
            return failure is not null
                ? throw failure
                : new SuiteSearchResponse([], 15, [new SuiteFacet("ContentType", [new SuiteFacetValue("Article", 12), new SuiteFacetValue("Cafe", 3)])], TimeSpan.Zero);
        }
    }

    private sealed class RecordingEventLog : IEventLogService
    {
        public List<EventLogData> Events { get; } = [];

        public void LogEvent(EventLogData eventLogData) => Events.Add(eventLogData);
    }

    private sealed class NoLocalization : ILocalizationService
    {
        public string GetString(string resourceKey, string? culture = null, bool useDefaultCulture = true) => resourceKey;

        public string LocalizeExpression(string expression, string? culture = null, bool encode = false, Func<string, string, bool, string>? getStringMethod = null, bool useDefaultCulture = true) => expression;

        public string LocalizeString(string inputText, string? culture = null, bool encode = false, bool useDefaultCulture = true) => inputText;
    }

    private sealed class NoUser : IAuthenticatedUserAccessor
    {
        public Task<AdminApplicationUser> Get() => Task.FromResult<AdminApplicationUser>(null!);
    }
}
