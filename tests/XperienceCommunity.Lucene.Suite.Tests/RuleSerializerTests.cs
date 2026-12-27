using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class RuleSerializerTests
{
    private const string G1 = "11111111-1111-1111-1111-111111111111";
    private const string G2 = "22222222-2222-2222-2222-222222222222";
    private const string NoConditions = "[]";
    private const string HideOne = $$"""{"hides":["{{G1}}"]}""";

    private static readonly RuleMetadata Metadata = new(7, "articles", 1, Publication.Always);

    [Fact]
    public void ValidRule_IsNormalized_AndRoundTripsLosslessly()
    {
        const string conditions = """[{"anchoring":"contains","pattern":"  Coffee \t GRINDER ","facets":[{"dimension":"ContentType","value":"Article"}],"contexts":["vip"]}]""";
        const string actions = $$"""{"pins":[{"itemGuid":"{{G1}}","position":1}],"hides":["{{G2}}"],"boosts":[{"field":"Title","value":"sale","strength":-20}],"userData":{"banner":"x"},"pinsRespectFilters":false}""";

        var result = RuleSerializer.Parse(Metadata, conditions, actions);

        Assert.Empty(result.Errors);
        var rule = Assert.IsType<RuleDefinition>(result.Definition);
        var condition = Assert.Single(Assert.Single(rule.Groups).Conditions);
        Assert.Equal(RuleAnchoring.Contains, condition.Anchoring);
        Assert.Equal("coffee grinder", condition.Pattern);
        Assert.Equal(new RuleFacet("ContentType", "Article"), Assert.Single(condition.Facets));
        Assert.False(rule.Actions.PinsRespectFilters);
        Assert.Equal("x", rule.Actions.UserData!.Value.GetProperty("banner").GetString());

        var (conditionsJson, actionsJson) = RuleSerializer.Write(rule);
        Assert.Contains("\"anchoring\":\"contains\"", conditionsJson);
        var again = RuleSerializer.Parse(Metadata, conditionsJson, actionsJson).Definition!;
        Assert.Equal((conditionsJson, actionsJson), RuleSerializer.Write(again));
    }

    // Bug: a save stores a contact group condition naming a group that does not exist (so the rule silently never fires), the error is not on
    // the name's field, or reading a stored rule fails once one of its groups was deleted.
    [Fact]
    public void UnknownContactGroup_FailsASave_AtItsField_ButAStoredRuleStillReads()
    {
        const string grouped = """{"groups":[{"conditions":[{"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["vip","gone"]}}]}]}""";
        const string legacy = """[{"anchoring":"is","pattern":"tea","contexts":["gone","vip"]}]""";
        var known = new KnownNames(["vip"]);

        var saved = Assert.Single(RuleSerializer.Parse(Metadata, grouped, HideOne, () => known).Errors);
        var savedLegacy = Assert.Single(RuleSerializer.Parse(Metadata, legacy, HideOne, () => known).Errors);

        Assert.Equal(("groups[0].conditions[0].properties.contactGroups[1]", "contactgroup.unknown"), (saved.Path, saved.Code));
        Assert.Contains("gone", saved.Message, StringComparison.Ordinal);
        Assert.Equal("conditions[0].contexts[0]", savedLegacy.Path);
        Assert.Equal(["vip", "gone"], Assert.Single(Assert.Single(RuleSerializer.Parse(Metadata, grouped, HideOne).Definition!.Groups).Conditions).ContactGroups);
    }

    // Bug: a save stores a member role condition naming a role that does not exist (so the rule silently never fires), checks the role names
    // against the contact groups, puts the error elsewhere than the name's field, or a stored rule fails to read once one of its roles was deleted.
    [Fact]
    public void UnknownMemberRole_FailsASave_AtItsField_ButAStoredRuleStillReads()
    {
        const string grouped = """{"groups":[{"conditions":[{"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["gold"]}},{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["gold","gone"]}}]}]}""";
        var known = new KnownNames(contactGroups: ["gold"], memberRoles: ["gold"]);

        var saved = Assert.Single(RuleSerializer.Parse(Metadata, grouped, HideOne, () => known).Errors);

        Assert.Equal(("groups[0].conditions[1].properties.memberRoles[1]", "memberrole.unknown"), (saved.Path, saved.Code));
        Assert.Contains("gone", saved.Message, StringComparison.Ordinal);
        var stored = Assert.Single(RuleSerializer.Parse(Metadata, grouped, HideOne).Definition!.Groups).Conditions;
        Assert.Equal(["gold", "gone"], stored[1].Member!.Roles);
    }

    // Bug: the member conditions are lost or changed when a rule is written back (the editor and the rule service store what Write returns), or
    // the settings-free signed-in condition reads as asking nothing of the visitor.
    [Fact]
    public void MemberConditions_RoundTrip()
    {
        const string conditions = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.SignedInMember"},{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["gold","silver"]}}]}]}""";

        var rule = RuleSerializer.Parse(Metadata, conditions, HideOne).Definition!;
        var (written, _) = RuleSerializer.Write(rule);

        var parsed = Assert.Single(rule.Groups).Conditions;
        Assert.Equal(new RuleMember(null), parsed[0].Member);
        Assert.Equal(["gold", "silver"], parsed[1].Member!.Roles);
        Assert.Equal(conditions, written);
    }

    // Bug: a rule saved from code through the rule service stores a contact group or member role that does not exist, or the error is not at
    // its path.
    [Fact]
    public async Task RuleService_RefusesAnUnknownContactGroupOrMemberRole()
    {
        var service = new SuiteRuleService(null!, new KnownIndexes("articles"), new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly]), new KnownNames(["vip"], ["gold"]));
        var rule = new SuiteRule
        {
            IndexName = "articles",
            Name = "Members",
            Groups = [new SuiteRuleGroup { Conditions = [SuiteRuleCondition.ContactGroup("vip", "gone"), SuiteRuleCondition.SignedInMember(), SuiteRuleCondition.MemberRole("lost", "gold")] }],
            Actions = [SuiteRuleAction.Hide(new Guid(G1))],
        };

        var errors = await service.ValidateAsync(rule);

        Assert.Equal(
            [("groups[0].conditions[0].properties.contactGroups[1]", "contactgroup.unknown"), ("groups[0].conditions[2].properties.memberRoles[0]", "memberrole.unknown")],
            errors.Select(error => (error.Path, error.Code)));
        Assert.Empty(await service.ValidateAsync(rule with
        {
            Groups = [new SuiteRuleGroup { Conditions = [SuiteRuleCondition.ContactGroup("vip"), SuiteRuleCondition.SignedInMember(), SuiteRuleCondition.MemberRole("gold")] }],
        }));
    }

    [Fact]
    public void EmptyPatternWithIs_IsTheBrowseQuery_AndValid()
    {
        var result = RuleSerializer.Parse(Metadata, """[{"anchoring":"is","pattern":"  "}]""", HideOne);

        Assert.Empty(result.Errors);
        Assert.Equal(string.Empty, Assert.Single(Assert.Single(result.Definition!.Groups).Conditions).Pattern);
    }

    [Fact]
    public void MissingOptionalParts_DefaultToEmpty_AndPinsRespectFilters()
    {
        var result = RuleSerializer.Parse(Metadata, null, $$"""{"pins":[{"itemGuid":"{{G1}}","position":3}]}""");

        var rule = Assert.IsType<RuleDefinition>(result.Definition);
        Assert.Empty(rule.Groups);
        Assert.Empty(rule.Actions.Hides);
        Assert.Empty(rule.Actions.Boosts);
        Assert.Null(rule.Actions.UserData);
        Assert.True(rule.Actions.PinsRespectFilters);
    }

    [Fact]
    public void UnspecifiedPublishKind_IsReadAsUtc()
    {
        var metadata = Metadata with { Publication = new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), null) };

        var rule = RuleSerializer.Parse(metadata, NoConditions, HideOne).Definition!;

        Assert.Equal(DateTimeKind.Utc, rule.Publication.FromUtc!.Value.Kind);
    }

    [Fact]
    public void UserData_OutlivesTheParsedDocument()
    {
        var rule = RuleSerializer.Parse(Metadata, NoConditions, """{"userData":{"a":[1,2]}}""").Definition!;
        GC.Collect();

        Assert.Equal(2, rule.Actions.UserData!.Value.GetProperty("a").GetArrayLength());
    }

    [Fact]
    public void EveryError_IsCollected_NotJustTheFirst()
    {
        var result = RuleSerializer.Parse(
            Metadata with { Priority = 0 },
            """[{"anchoring":"contains","pattern":""},{"contexts":["bad name"]}]""",
            $$"""{"pins":[{"itemGuid":"{{G1}}","position":0}]}""");

        Assert.Null(result.Definition);
        Assert.Equal(
            ["actions.pins[0].position", "conditions[0].pattern", "conditions[1].contexts[0]", "metadata.priority"],
            result.Errors.Select(error => error.Path).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(InvalidJson))]
    public void InvalidJson_ReportsThePath(string conditions, string actions, string expectedPath)
    {
        var result = RuleSerializer.Parse(Metadata, conditions, actions);

        Assert.Null(result.Definition);
        Assert.Contains(expectedPath, result.Errors.Select(error => error.Path));
    }

    [Fact]
    public void GroupedRule_KeepsAnUnregisteredType_WithItsProperties()
    {
        const string conditions = """
            {"match":"all","groups":[{"match":"any","conditions":[
              {"type":"luceneSuite.queryText","properties":{"anchoring":"is","pattern":" Red  SHOES "}},
              {"type":"Acme.CartValue","properties":{"min":50,"currency":"EUR"}}]}]}
            """;
        const string actions = """[{"type":"Acme.Promote","properties":{"brand":"Hart"}}]""";

        var result = RuleSerializer.Parse(Metadata, conditions, actions);

        Assert.Empty(result.Errors);
        var rule = result.Definition!;
        var group = Assert.Single(rule.Groups);
        Assert.Equal((RuleMatch.All, RuleMatch.Any), (rule.Match, group.Match));
        var text = Assert.Single(group.Conditions);
        Assert.Equal((RuleAnchoring.Is, "red shoes", 0, 0), (text.Anchoring, text.Pattern, text.Facets.Count, text.ContactGroups?.Count ?? 0));
        var typed = Assert.Single(group.Typed);
        Assert.Equal(("Acme.CartValue", """{"min":50,"currency":"EUR"}"""), (typed.Type, typed.Properties?.GetRawText()));
        Assert.Equal(("Acme.Promote", """{"brand":"Hart"}"""), (Assert.Single(rule.TypedActions).Type, rule.TypedActions[0].Properties?.GetRawText()));
    }

    [Fact]
    public void Write_ProducesTheGroupedShape_AndParseReadsItBackUnchanged()
    {
        const string conditions = """
            {"match":"all","groups":[
              {"match":"any","conditions":[
                {"type":"LuceneSuite.QueryText","properties":{"anchoring":"startsWith","pattern":"Hart"}},
                {"type":"LuceneSuite.QueryMatchesField","properties":{"field":"Brand"}}]},
              {"match":"all","conditions":[
                {"type":"LuceneSuite.Facet","properties":{"dimension":"Type","value":"Product"}},
                {"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["vip","b2b"]}},
                {"type":"Acme.CartValue","properties":{"min":50}},
                {"type":"Acme.Weekend"}]}]}
            """;
        const string actions = """
            [{"type":"LuceneSuite.Pin","properties":{"itemGuid":"11111111-1111-1111-1111-111111111111","position":2,"respectFilters":false}},
             {"type":"LuceneSuite.Hide","properties":{"itemGuid":"22222222-2222-2222-2222-222222222222"}},
             {"type":"LuceneSuite.Boost","properties":{"field":"Brand","value":"Hart","strength":40}},
             {"type":"LuceneSuite.CustomData","properties":{"data":{"banner":"hart"}}},
             {"type":"Acme.Promote","properties":{"brand":"Hart"}}]
            """;

        var written = RuleSerializer.Write(RuleSerializer.Parse(Metadata, conditions, actions).Definition!);

        Assert.Equal(
            """{"match":"all","groups":[{"match":"any","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"startsWith","pattern":"hart"}},"""
            + """{"type":"LuceneSuite.QueryMatchesField","properties":{"field":"Brand"}}]},{"match":"all","conditions":["""
            + """{"type":"LuceneSuite.Facet","properties":{"dimension":"Type","value":"Product"}},{"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["vip","b2b"]}},"""
            + """{"type":"Acme.CartValue","properties":{"min":50}},{"type":"Acme.Weekend"}]}]}""",
            written.Conditions);
        Assert.Equal(
            $$$"""[{"type":"LuceneSuite.Pin","properties":{"itemGuid":"{{{G1}}}","position":2,"respectFilters":false}},"""
            + $$$"""{"type":"LuceneSuite.Hide","properties":{"itemGuid":"{{{G2}}}"}},{"type":"LuceneSuite.Boost","properties":{"field":"Brand","value":"Hart","strength":40}},"""
            + """{"type":"LuceneSuite.CustomData","properties":{"data":{"banner":"hart"}}},{"type":"Acme.Promote","properties":{"brand":"Hart"}}]""",
            written.Actions);
        Assert.Equal(written, RuleSerializer.Write(RuleSerializer.Parse(Metadata, written.Conditions, written.Actions).Definition!));
    }

    [Theory]
    [MemberData(nameof(InvalidGroupedJson))]
    public void InvalidGroupedJson_ReportsThePathAndCode(string conditions, string actions, string expectedPath, string? expectedCode)
    {
        var result = RuleSerializer.Parse(Metadata, conditions, actions);

        Assert.Null(result.Definition);
        Assert.Contains((expectedPath, expectedCode), result.Errors.Select(error => (error.Path, error.Code)));
    }

    // Bug: a condition's or action's settings of any size are stored, so one rule can hold megabytes every search reads and copies.
    [Theory]
    [InlineData("Acme.Cart", true, 0)]
    [InlineData("Acme.Cart", true, 1)]
    [InlineData("Acme.Promote", false, 0)]
    [InlineData("Acme.Promote", false, 1)]
    [InlineData("LuceneSuite.QueryText", true, 1)]
    public void TypedSettings_AreCappedAtTheirPath_RegisteredOrNot(string type, bool condition, int overCap)
    {
        // {"a":"…"} is 8 bytes around the text.
        string entry = $$$"""{"type":"{{{type}}}","properties":{"a":"{{{new string('x', RuleLimits.PropertiesBytes - 8 + overCap)}}}"}}""";
        string conditions = condition ? $$"""{"groups":[{"conditions":[{{entry}}]}]}""" : "[]";
        string actions = condition ? HideOne : $$$"""[{{{entry}}},{"type":"LuceneSuite.Hide","properties":{"itemGuid":"{{{G1}}}"}}]""";
        string path = condition ? "groups[0].conditions[0].properties" : "actions[0].properties";

        var errors = RuleSerializer.Parse(Metadata, conditions, actions).Errors.Select(error => (error.Path, error.Code)).ToList();

        Assert.Equal(overCap > 0 ? [(path, "properties.toolarge")] : [], errors);
    }

    [Theory]
    [InlineData($$"""{"pins":[{"itemGuid":"{{G1}}","position":""}]}""", "actions.pins[0].position", "Must be 1–300.")]
    [InlineData("""{"boosts":[{"field":"Title","value":"x","strength":"abc"}]}""", "actions.boosts[0].strength", "Must be −100..100 and not 0.")]
    public void WronglyTypedMember_GetsTheFieldMessage(string actions, string expectedPath, string expectedMessage)
    {
        var error = Assert.Single(RuleSerializer.Parse(Metadata, NoConditions, actions).Errors);

        Assert.Equal((expectedPath, expectedMessage), (error.Path, error.Message));
    }

    [Theory]
    [MemberData(nameof(InvalidMetadata))]
    public void InvalidMetadata_ReportsThePath(object metadata, string expectedPath)
    {
        var result = RuleSerializer.Parse((RuleMetadata)metadata, NoConditions, HideOne);

        Assert.Null(result.Definition);
        Assert.Equal(expectedPath, Assert.Single(result.Errors).Path);
    }

    [Fact]
    public void NormalizeText_KeepsDigitRuns_UnlikeTheAnalyticsScrubber() =>
        Assert.Equal("sku 1234567890", RuleSerializer.NormalizeText("  SKU   1234567890 "));

    public static TheoryData<string, string, string> InvalidJson()
    {
        string Conditions(string condition) => $"[{condition}]";
        string Pins(int count) => string.Join(',', Enumerable.Range(1, count).Select(i => $$"""{"itemGuid":"{{Guid.NewGuid()}}","position":{{Math.Min(i, 300)}}}"""));
        string Guids(int count) => string.Join(',', Enumerable.Range(0, count).Select(_ => $"\"{Guid.NewGuid()}\""));
        string Boosts(int count) => string.Join(',', Enumerable.Range(0, count).Select(i => $$"""{"field":"Title","value":"v{{i}}","strength":1}"""));
        string Facets(int count) => string.Join(',', Enumerable.Range(0, count).Select(i => $$"""{"dimension":"d","value":"v{{i}}"}"""));
        string ContactGroups(int count) => string.Join(',', Enumerable.Range(0, count).Select(i => $"\"c{i}\""));
        string Pin(string guid, int position) => $$"""{"itemGuid":"{{guid}}","position":{{position}}}""";
        string Boost(string field, string value, int strength) => $$"""{"field":"{{field}}","value":"{{value}}","strength":{{strength}}}""";

        return new TheoryData<string, string, string>
        {
            // Malformed and unknown members.
            { "[{", HideOne, "conditions" },
            { NoConditions, "{\"hides\":", "actions" },
            { Conditions("""{"anchoring":"is","pattern":"a","foo":1}"""), HideOne, "conditions[0].foo" },
            { NoConditions, $$"""{"hides":["{{G1}}"],"bar":1}""", "actions.bar" },
            { Conditions("""{"anchoring":"fuzzy","pattern":"a"}"""), HideOne, "conditions[0].anchoring" },
            { "null", HideOne, "conditions" },

            // Conditions.
            { Conditions("""{"anchoring":"contains","pattern":" "}"""), HideOne, "conditions[0].pattern" },
            { Conditions("""{"anchoring":"is"}"""), HideOne, "conditions[0].pattern" },
            { Conditions("""{"pattern":"a"}"""), HideOne, "conditions[0].anchoring" },
            { "[" + string.Join(',', Enumerable.Repeat("{}", 26)) + "]", HideOne, "conditions" },
            { Conditions($$"""{"anchoring":"is","pattern":"{{new string('a', 201)}}"}"""), HideOne, "conditions[0].pattern" },
            { Conditions($$"""{"facets":[{{Facets(11)}}]}"""), HideOne, "conditions[0].facets" },
            { Conditions("""{"facets":[{"dimension":"","value":"v"}]}"""), HideOne, "conditions[0].facets[0].dimension" },
            { Conditions($$"""{"facets":[{"dimension":"d","value":"{{new string('v', 201)}}"}]}"""), HideOne, "conditions[0].facets[0].value" },
            { Conditions($$"""{"contexts":[{{ContactGroups(21)}}]}"""), HideOne, "conditions[0].contexts" },
            { Conditions("""{"contexts":["bad name"]}"""), HideOne, "conditions[0].contexts[0]" },
            { Conditions("""{"contexts":["vip\n"]}"""), HideOne, "conditions[0].contexts[0]" },
            { Conditions($$"""{"contexts":["{{new string('c', 201)}}"]}"""), HideOne, "conditions[0].contexts[0]" },

            // Pins.
            { NoConditions, $$"""{"pins":[{{Pin(G1, 0)}}]}""", "actions.pins[0].position" },
            { NoConditions, $$"""{"pins":[{{Pin(G1, 301)}}]}""", "actions.pins[0].position" },
            { NoConditions, $$"""{"pins":[{{Pin(G1, 2)}},{{Pin(G2, 2)}}]}""", "actions.pins[1].position" },
            { NoConditions, $$"""{"pins":[{{Pin(G1, 1)}},{{Pin(G1, 2)}}]}""", "actions.pins[1].itemGuid" },
            { NoConditions, $$"""{"pins":[{{Pin(Guid.Empty.ToString(), 1)}}]}""", "actions.pins[0].itemGuid" },
            { NoConditions, $$"""{"pins":[{{Pins(301)}}]}""", "actions.pins" },

            // Hides.
            { NoConditions, $$"""{"hides":[{{Guids(51)}}]}""", "actions.hides" },
            { NoConditions, $$"""{"hides":["{{Guid.Empty}}"]}""", "actions.hides[0]" },
            { NoConditions, $$"""{"hides":["{{G1}}","{{G1}}"]}""", "actions.hides[1]" },
            { NoConditions, $$"""{"pins":[{{Pin(G1, 1)}}],"hides":["{{G1}}"]}""", "actions.hides[0]" },

            // Boosts.
            { NoConditions, $$"""{"boosts":[{{Boost("Title", "a", 0)}}]}""", "actions.boosts[0].strength" },
            { NoConditions, $$"""{"boosts":[{{Boost("Title", "a", 101)}}]}""", "actions.boosts[0].strength" },
            { NoConditions, $$"""{"boosts":[{{Boost("Title", "a", -101)}}]}""", "actions.boosts[0].strength" },
            { NoConditions, $$"""{"boosts":[{{Boost("", "a", 5)}}]}""", "actions.boosts[0].field" },
            { NoConditions, $$"""{"boosts":[{{Boost("Title", " ", 5)}}]}""", "actions.boosts[0].value" },
            { NoConditions, $$"""{"boosts":[{{Boost(new string('f', 101), "a", 5)}}]}""", "actions.boosts[0].field" },
            { NoConditions, $$"""{"boosts":[{{Boost("Title", new string('v', 201), 5)}}]}""", "actions.boosts[0].value" },
            { NoConditions, $$"""{"boosts":[{{Boost("Title", "a", 5)}},{{Boost("Title", "a", -5)}}]}""", "actions.boosts[1]" },
            { NoConditions, $$"""{"boosts":[{{Boosts(51)}}]}""", "actions.boosts" },

            // UserData and empty actions.
            { NoConditions, """{"userData":[1]}""", "actions.userData" },
            { NoConditions, $$$"""{"userData":{"a":"{{{new string('x', 1020)}}}"}}""", "actions.userData" },
            { NoConditions, "{}", "actions" },
            { NoConditions, """{"pins":[],"hides":[],"boosts":[]}""", "actions" },
        };
    }

    public static TheoryData<string, string, string, string> InvalidGroupedJson()
    {
        string Group(string condition, int index = 0) =>
            $$"""{"groups":[{{string.Concat(Enumerable.Repeat("{},", index))}}{"match":"all","conditions":[{{condition}}]}]}""";
        string Entry(string type, string properties) => $$"""{"type":"{{type}}","properties":{{properties}}}""";
        string Many(string item, int count) => string.Join(',', Enumerable.Repeat(item, count));
        string Actions(params string[] actions) => $"[{string.Join(',', actions)}]";
        string Hide(string guid) => Entry("LuceneSuite.Hide", $$"""{"itemGuid":"{{guid}}"}""");
        string Pin(string guid, string position) => Entry("LuceneSuite.Pin", $$"""{"itemGuid":"{{guid}}","position":{{position}}}""");
        string HideOneAction = Actions(Hide(G1));

        return new TheoryData<string, string, string, string>
        {
            // Preset settings keep today's codes, at paths in the grouped shape.
            { Group(Entry("LuceneSuite.QueryText", """{"anchoring":"contains","pattern":" "}"""), 1), HideOneAction, "groups[1].conditions[0].properties.pattern", "pattern.empty" },
            { Group(Entry("LuceneSuite.QueryText", """{"pattern":"a"}""")), HideOneAction, "groups[0].conditions[0].properties.anchoring", "anchoring.required" },
            { Group(Entry("LuceneSuite.QueryText", """{"anchoring":"fuzzy"}""")), HideOneAction, "groups[0].conditions[0].properties.anchoring", "wrongtype" },
            { Group(Entry("LuceneSuite.QueryText", """{"pattern":"a","foo":1}""")), HideOneAction, "groups[0].conditions[0].properties.foo", "wrongtype" },
            { Group(Entry("LuceneSuite.Facet", """{"dimension":"","value":"v"}""")), HideOneAction, "groups[0].conditions[0].properties.dimension", "requiredmaxlength" },
            { Group(Entry("LuceneSuite.ContactGroup", """{"contactGroups":["bad name"]}""")), HideOneAction, "groups[0].conditions[0].properties.contactGroups[0]", "codename" },
            { Group(Entry("LuceneSuite.ContactGroup", """{"contactGroups":[]}""")), HideOneAction, "groups[0].conditions[0].properties.contactGroups", "contactgroups.required" },
            { Group(Entry("LuceneSuite.ContactGroup", "{}")), HideOneAction, "groups[0].conditions[0].properties.contactGroups", "contactgroups.required" },
            { Group(Entry("LuceneSuite.ContactGroup", $$"""{"contactGroups":[{{string.Join(',', Enumerable.Range(0, 21).Select(i => $"\"g{i}\""))}}]}""")), HideOneAction, "groups[0].conditions[0].properties.contactGroups", "contactgroups.toomany" },
            { Group(Entry("LuceneSuite.MemberRole", """{"memberRoles":["bad name"]}""")), HideOneAction, "groups[0].conditions[0].properties.memberRoles[0]", "codename" },
            { Group(Entry("LuceneSuite.MemberRole", "{}")), HideOneAction, "groups[0].conditions[0].properties.memberRoles", "memberroles.required" },
            { Group(Entry("LuceneSuite.MemberRole", $$"""{"memberRoles":[{{string.Join(',', Enumerable.Range(0, 21).Select(i => $"\"r{i}\""))}}]}""")), HideOneAction, "groups[0].conditions[0].properties.memberRoles", "memberroles.toomany" },
            { Group(Entry("LuceneSuite.QueryMatchesField", "{}")), HideOneAction, "groups[0].conditions[0].properties.field", "requiredmaxlength" },

            // The grouped shape's own rules.
            { Group("""{"properties":{}}"""), HideOneAction, "groups[0].conditions[0].type", "requiredmaxlength" },
            { Group(Entry("Acme.Cart", "5")), HideOneAction, "groups[0].conditions[0].properties", "mustbeobject" },
            { Group("""{"type":"Acme.Cart","foo":1}"""), HideOneAction, "groups[0].conditions[0].foo", "wrongtype" },
            { Group("null"), HideOneAction, "groups[0].conditions[0]", "mustbeobject" },
            { """{"match":"some"}""", HideOneAction, "match", "match" },
            { """{"groups":[{"match":"most"}]}""", HideOneAction, "groups[0].match", "match" },
            { """{"groups":[null]}""", HideOneAction, "groups[0]", "mustbeobject" },
            { """{"groups":5}""", HideOneAction, "groups", "wrongtype" },
            { $$"""{"groups":[{{Many("{}", 26)}}]}""", HideOneAction, "groups", "groups.toomany" },
            { Group(Many(Entry("LuceneSuite.Facet", """{"dimension":"d","value":"v"}"""), 26)), HideOneAction, "groups[0].conditions", "conditions.toomany" },
            { """{"groups":[""", HideOneAction, "conditions", null! },

            // Actions as typed entries.
            { "[]", Actions(Pin(G1, "0")), "actions[0].properties.position", "oneto" },
            { "[]", Actions(Pin(G1, "\"\"")), "actions[0].properties.position", "oneto" },
            { "[]", Actions(Pin(G1, "1"), Pin(G1, "2")), "actions[1].properties.itemGuid", "pins.duplicateitem" },
            { "[]", Actions(Pin(G1, "1"), Pin(G2, "1")), "actions[1].properties.position", "pins.duplicateposition" },
            { "[]", Actions(Hide(Guid.Empty.ToString())), "actions[0].properties.itemGuid", "required" },
            { "[]", Actions(Pin(G1, "1"), Hide(G1)), "actions[1].properties.itemGuid", "hides.pinned" },
            { "[]", Actions(Many(Hide(G1), 51)), "actions", "hides.toomany" },
            { "[]", Actions(Entry("LuceneSuite.Boost", """{"field":"Title","value":"a","strength":0}""")), "actions[0].properties.strength", "strength" },
            { "[]", Actions(Entry("LuceneSuite.CustomData", """{"data":[1]}""")), "actions[0].properties.data", "userdata.object" },
            { "[]", Actions(Entry("LuceneSuite.CustomData", """{"data":{}}"""), Entry("LuceneSuite.CustomData", """{"data":{}}""")), "actions[1].properties.data", "userdata.once" },
            { "[]", Actions(Entry("", "{}")), "actions[0].type", "requiredmaxlength" },
            { "[]", "[]", "actions", "actions.none" },
            { "[]", Actions(Many(Entry("Acme.Promote", "{}"), 26)), "actions", "typedactions.toomany" },
            { "[]", "[5]", "actions[0]", "wrongtype" },
        };
    }

    public static TheoryData<object, string> InvalidMetadata() => new()
    {
        { Metadata with { IndexName = " " }, "metadata.indexName" },
        { Metadata with { IndexName = new string('i', 201) }, "metadata.indexName" },
        { Metadata with { Priority = 0 }, "metadata.priority" },
        { Metadata with { Publication = new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local), null) }, "metadata.publishedFromUtc" },
        { Metadata with { Publication = new(Utc(2026, 2, 1), Utc(2026, 2, 1)) }, "metadata.publishedUntilUtc" },
        { Metadata with { Publication = new(Utc(2026, 3, 1), Utc(2026, 2, 1)) }, "metadata.publishedUntilUtc" },
        { Metadata with { Publication = new(null, Utc(2026, 2, 1)) }, "metadata.publishedUntilUtc" },
    };

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
}
