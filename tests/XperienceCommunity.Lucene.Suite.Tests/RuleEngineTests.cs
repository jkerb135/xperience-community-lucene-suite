using System.Diagnostics;
using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(PerformanceCollection.Name)]
public sealed class RuleEngineTests
{
    private const string Index = "articles";
    private static readonly DateTime Now = new(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid A = new("aaaaaaaa-0000-0000-0000-000000000000");
    private static readonly Guid B = new("bbbbbbbb-0000-0000-0000-000000000000");
    private static readonly Guid C = new("cccccccc-0000-0000-0000-000000000000");

    [Theory]
    [InlineData(RuleAnchoring.Is, "coffee grinder", "  Coffee   GRINDER ", true)]
    [InlineData(RuleAnchoring.Is, "coffee grinder", "coffee grinder beans", false)]
    [InlineData(RuleAnchoring.Is, "", "", true)]
    [InlineData(RuleAnchoring.Is, "", null, true)]
    [InlineData(RuleAnchoring.Is, "", "coffee", false)]
    [InlineData(RuleAnchoring.StartsWith, "coffee", "coffee grinder", true)]
    [InlineData(RuleAnchoring.StartsWith, "coffee", "best coffee", false)]
    [InlineData(RuleAnchoring.StartsWith, "coffee grinder", "coffee", false)]
    [InlineData(RuleAnchoring.EndsWith, "grinder", "coffee grinder", true)]
    [InlineData(RuleAnchoring.EndsWith, "grinder", "grinder coffee", false)]
    [InlineData(RuleAnchoring.Contains, "coffee grinder", "best coffee grinder deals", true)]
    [InlineData(RuleAnchoring.Contains, "coffee grinder", "coffee best grinder", false)]
    [InlineData(RuleAnchoring.Contains, "grinder", "coffee grinders", false)]
    [InlineData(RuleAnchoring.Contains, "1234567890", "SKU 1234567890", true)]
    [InlineData(null, null, "anything at all", true)]
    public void Pattern_MatchesWholeWords(object? anchoring, string? pattern, string? query, bool fires)
    {
        var rule = Rule(1, conditions: [Condition((RuleAnchoring?)anchoring, pattern)]);

        Assert.Equal(fires, Fired(Evaluate([rule], query)));
    }

    [Fact]
    public void Facets_AreAnded_AgainstAnyAppliedValue()
    {
        var rule = Rule(1, conditions: [Condition(facets: [new("type", "Article"), new("brand", "Acme")])]);

        Assert.True(Fired(Evaluate([rule], facets: new() { ["type"] = ["Blog", "Article"], ["brand"] = ["Acme"] })));
        Assert.False(Fired(Evaluate([rule], facets: new() { ["type"] = ["Article"] })));
        Assert.False(Fired(Evaluate([rule], facets: new() { ["type"] = ["article"], ["brand"] = ["Acme"] })));
    }

    // Bug: a contact group rule fires for a visitor outside its groups, misses a visitor in only one of them, or a condition without contact
    // groups stops firing for visitors without a group.
    [Fact]
    public void ContactGroups_AreOred_AndAbsentMeansAnyVisitor()
    {
        var rule = Rule(1, conditions: [Condition(contactGroups: ["vip", "b2b"])]);

        Assert.True(Fired(Evaluate([rule], contactGroups: ["b2b"])));
        Assert.False(Fired(Evaluate([rule], contactGroups: ["guest"])));
        Assert.False(Fired(Evaluate([rule])));
        Assert.True(Fired(Evaluate([Rule(1, conditions: [Condition()])])));
    }

    // Bug: a stored contact group condition whose groups were all removed matches every visitor (the old "any visitor" meaning), widening the
    // rule's audience.
    [Fact]
    public void ContactGroups_Empty_NeverFire()
    {
        var rule = Rule(1, conditions: [Condition(contactGroups: [])]);

        Assert.False(Fired(Evaluate([rule])));
        Assert.False(Fired(Evaluate([rule], contactGroups: ["vip"])));
    }

    // Bug: the contact's groups are read for a search whose conditions already failed, or for a rule without a contact group condition, so
    // every search pays for the lookup.
    [Fact]
    public void ContactGroups_AreReadOnlyForAConditionThatOtherwiseMatches()
    {
        var unread = new Lazy<IReadOnlySet<string>>(() => throw new InvalidOperationException("the contact's groups were read"));
        var input = new RuleInput(Index, "coffee", new Dictionary<string, IReadOnlyList<string>>(), unread, Now, new Lazy<bool>(() => false), new Lazy<IReadOnlySet<string>>(new HashSet<string>()));

        Assert.True(Fired(RuleEngine.Evaluate([Rule(1, conditions: [Condition(RuleAnchoring.Is, "coffee")])], input)));
        Assert.False(Fired(RuleEngine.Evaluate([Rule(1, conditions: [Condition(RuleAnchoring.Is, "tea", contactGroups: ["vip"])])], input)));
    }

    // Bug: a member condition fires for an anonymous visitor, a role condition fires for a member without any listed role or misses a member
    // with only one of them, or a stored role condition whose roles were all removed fires for every member.
    [Fact]
    public void MemberConditions_MatchTheSignedInMember_AndAnyListedRole()
    {
        var signedIn = Rule(1, conditions: [Member(null)]);
        var goldOrSilver = Rule(1, conditions: [Member(["gold", "silver"])]);
        var noRoles = Rule(1, conditions: [Member([])]);

        Assert.True(Fired(Evaluate([signedIn], memberRoles: [])));
        Assert.False(Fired(Evaluate([signedIn])));
        Assert.True(Fired(Evaluate([goldOrSilver], memberRoles: ["silver"])));
        Assert.False(Fired(Evaluate([goldOrSilver], memberRoles: ["bronze"])));
        Assert.False(Fired(Evaluate([noRoles], memberRoles: ["gold"])));
    }

    // Bug: the member's roles (a database query per member) are read for a search whose rules only ask for a signed-in member, for a rule
    // without member conditions, or for an anonymous visitor.
    [Fact]
    public void MemberRoles_AreReadOnlyForARoleConditionOfASignedInMember()
    {
        var unread = new Lazy<IReadOnlySet<string>>(() => throw new InvalidOperationException("the member's roles were read"));
        var noGroups = new Lazy<IReadOnlySet<string>>(new HashSet<string>());
        var member = new RuleInput(Index, "coffee", new Dictionary<string, IReadOnlyList<string>>(), noGroups, Now, new Lazy<bool>(() => true), unread);
        var anonymous = member with { SignedInMember = new Lazy<bool>(() => false) };

        Assert.True(Fired(RuleEngine.Evaluate([Rule(1, conditions: [Condition(RuleAnchoring.Is, "coffee"), Member(null)])], member)));
        Assert.False(Fired(RuleEngine.Evaluate([Rule(1, conditions: [Member(["gold"])])], anonymous)));
        Assert.Throws<InvalidOperationException>(() => RuleEngine.Evaluate([Rule(1, conditions: [Member(["gold"])])], member));
    }

    [Fact]
    public void AnyCondition_Fires_AndZeroConditionsFireOnEverySearch()
    {
        var rule = Rule(1, conditions: [Condition(RuleAnchoring.Is, "tea"), Condition(RuleAnchoring.Is, "coffee")]);

        Assert.True(Fired(Evaluate([rule], "coffee")));
        Assert.False(Fired(Evaluate([rule], "water")));
        Assert.True(Fired(Evaluate([Rule(1)], "water")));
    }

    [Theory]
    [InlineData(RuleMatch.All, "best coffee grinder", true)]
    [InlineData(RuleMatch.All, "coffee", false)]
    [InlineData(RuleMatch.Any, "grinder", true)]
    [InlineData(RuleMatch.Any, "tea", false)]
    public void Group_NeedsAllOrAnyOfItsConditions(object match, string query, bool fires)
    {
        var rule = Rule(1) with { Groups = [Group((RuleMatch)match, Condition(RuleAnchoring.Contains, "coffee"), Condition(RuleAnchoring.Contains, "grinder"))] };

        Assert.Equal(fires, Fired(Evaluate([rule], query)));
    }

    [Theory]
    [InlineData(RuleMatch.All, "best coffee grinder", true)]
    [InlineData(RuleMatch.All, "coffee", false)]
    [InlineData(RuleMatch.Any, "coffee", true)]
    [InlineData(RuleMatch.Any, "tea", false)]
    public void Rule_NeedsAllOrAnyOfItsGroups(object match, string query, bool fires)
    {
        var rule = Rule(1) with
        {
            Match = (RuleMatch)match,
            Groups = [Group(RuleMatch.Any, Condition(RuleAnchoring.Contains, "coffee")), Group(RuleMatch.Any, Condition(RuleAnchoring.Contains, "grinder"))],
        };

        Assert.Equal(fires, Fired(Evaluate([rule], query)));
    }

    [Fact]
    public void RuleWithATypedEntry_NeverFires_AndIsReportedWhenItApplies()
    {
        var typedCondition = Rule(1) with { Groups = [new RuleGroup(RuleMatch.Any, [Condition()], [new RuleTypedEntry("Acme.Cart", null)])] };
        var typedAction = Rule(2) with { TypedActions = [new RuleTypedEntry("Acme.Promote", null)] };
        var disabled = typedAction with { Id = 4, Enabled = false };

        var outcome = Evaluate([typedCondition, typedAction, Rule(3), disabled]);

        Assert.Equal([3], outcome.FiredRuleIds);
        Assert.Equal([1, 2], outcome.UnevaluatedRuleIds);
    }

    /// <summary>Conditions stored without groups, one shape of each kind and combination.</summary>
    public static TheoryData<string> ConditionsWithoutGroups =>
    [
        """[{"anchoring":"is","pattern":"coffee grinder"}]""",
        """[{"anchoring":"is","pattern":""}]""",
        """[{"anchoring":"startsWith","pattern":"coffee"}]""",
        """[{"anchoring":"startsWith","pattern":"coffee grinder"}]""",
        """[{"anchoring":"endsWith","pattern":"grinder"}]""",
        """[{"anchoring":"contains","pattern":"coffee grinder"}]""",
        """[{"anchoring":"contains","pattern":"grinder"}]""",
        """[{"anchoring":"contains","pattern":"1234567890"}]""",
        """[{"facets":[{"dimension":"type","value":"Article"},{"dimension":"brand","value":"Acme"}]}]""",
        """[{"contexts":["vip","b2b"]}]""",
        """[{"contexts":[]}]""",
        """[{"anchoring":"is","pattern":"tea"},{"anchoring":"is","pattern":"coffee"}]""",
        """[{"anchoring":"startsWith","pattern":"coffee","facets":[{"dimension":"type","value":"Article"}],"contexts":["vip","b2b"]},{"anchoring":"is","pattern":"tea"}]""",
        """[{}]""",
        "[]",
    ];

    [Theory]
    [MemberData(nameof(ConditionsWithoutGroups))]
    public void StoredWithoutGroups_AndWrittenWithGroups_FireOnTheSameSearches(string conditions)
    {
        var metadata = new RuleMetadata(1, Index, 1, true, null, null);
        var stored = RuleSerializer.Parse(metadata, conditions, """{"hides":["aaaaaaaa-0000-0000-0000-000000000000"]}""").Definition!;
        var written = RuleSerializer.Write(stored);
        var grouped = RuleSerializer.Parse(metadata, written.Conditions, written.Actions).Definition!;

        Assert.StartsWith("{", written.Conditions, StringComparison.Ordinal);
        AssertSameFiring(stored, grouped);
    }

    /// <summary>Asserts that two rules of the <c>articles</c> index fire on the same searches, over queries, facets and contact groups that tell the presets apart.</summary>
    /// <param name="expected">One rule.</param>
    /// <param name="actual">The other rule.</param>
    internal static void AssertSameFiring(RuleDefinition expected, RuleDefinition actual)
    {
        string?[] queries =
        [
            "  Coffee   GRINDER ", "coffee grinder beans", "", null, "coffee", "best coffee", "coffee grinder", "grinder coffee", "best coffee grinder deals",
            "coffee best grinder", "coffee grinders", "SKU 1234567890", "tea", "water",
        ];
        Dictionary<string, IReadOnlyList<string>>[] facets = [[], new() { ["type"] = ["Blog", "Article"], ["brand"] = ["Acme"] }, new() { ["type"] = ["Article"] }];
        string[][] contactGroups = [[], ["b2b"], ["guest"], ["vip"]];

        foreach (var input in queries.SelectMany(query => facets.SelectMany(facet => contactGroups.Select(groups => Input(query, facet, groups)))))
        {
            Assert.Equal(Fired(RuleEngine.Evaluate([expected], input)), Fired(RuleEngine.Evaluate([actual], input)));
        }
    }

    [Fact]
    public void ValidityWindow_IsFromInclusive_UntilExclusive()
    {
        Assert.True(Fired(Evaluate([Rule(1) with { ValidFromUtc = Now }])));
        Assert.False(Fired(Evaluate([Rule(1) with { ValidFromUtc = Now.AddTicks(1) }])));
        Assert.False(Fired(Evaluate([Rule(1) with { ValidUntilUtc = Now }])));
        Assert.True(Fired(Evaluate([Rule(1) with { ValidUntilUtc = Now.AddTicks(1) }])));
    }

    [Fact]
    public void DisabledRulesAndOtherIndexes_DoNotFire_IndexIsCaseInsensitive()
    {
        Assert.False(Fired(Evaluate([Rule(1) with { Enabled = false }])));
        Assert.False(Fired(Evaluate([Rule(1) with { IndexName = "products" }])));
        Assert.True(Fired(Evaluate([Rule(1) with { IndexName = "ARTICLES" }])));
    }

    [Fact]
    public void FiredRules_AreOrderedByPriorityThenId()
    {
        var outcome = Evaluate([Rule(1, priority: 2), Rule(3, priority: 1), Rule(2, priority: 1)]);

        Assert.Equal([2, 3, 1], outcome.FiredRuleIds);
    }

    [Fact]
    public void Hide_BeatsPin_AcrossRules()
    {
        var outcome = Evaluate([Rule(1, priority: 1, pins: [new(A, 1)]), Rule(2, priority: 2, hides: [A])]);

        Assert.Empty(outcome.Pins);
        Assert.Equal([A], outcome.Hides);
    }

    [Fact]
    public void ItemPinnedByAnEarlierRule_KeepsThatPlacement()
    {
        var outcome = Evaluate([Rule(1, priority: 1, pins: [new(A, 5)]), Rule(2, priority: 2, pins: [new(A, 1)])]);

        Assert.Equal([new ResolvedPin(A, 5, true, 1)], outcome.Pins);
    }

    [Fact]
    public void TakenSlot_ShiftsTheLaterPinDown_AndPinsCarryTheirRulesFilterFlag()
    {
        var outcome = Evaluate(
        [
            Rule(1, priority: 1, pins: [new(A, 1), new(C, 2)]),
            Rule(2, priority: 2, pins: [new(B, 1)], respectFilters: false),
        ]);

        Assert.Equal([new ResolvedPin(A, 1, true, 1), new ResolvedPin(C, 2, true, 1), new ResolvedPin(B, 3, false, 2)], outcome.Pins);
    }

    [Fact]
    public void PinsOwnFilterFlag_OverridesTheRules()
    {
        var outcome = Evaluate([Rule(1, pins: [new(A, 1, false), new(B, 2)], respectFilters: true)]);

        Assert.Equal([new ResolvedPin(A, 1, false, 1), new ResolvedPin(B, 2, true, 1)], outcome.Pins);
    }

    [Fact]
    public void PinShiftedPastTheLastPosition_IsDropped()
    {
        var outcome = Evaluate([Rule(1, priority: 1, pins: [new(A, RuleLimits.MaxPosition)]), Rule(2, priority: 2, pins: [new(B, RuleLimits.MaxPosition)])]);

        Assert.Equal([A], outcome.Pins.Select(pin => pin.ItemGuid));
    }

    [Fact]
    public void Boosts_AreSummedClampedFilteredAndOrdered()
    {
        var outcome = Evaluate(
        [
            Rule(1, boosts: [new("Title", "sale", 80), new("Brand", "x", 10), new("Title", "old", -80)]),
            Rule(2, boosts: [new("Title", "sale", 50), new("Brand", "x", -10), new("Title", "old", -80)]),
        ]);

        Assert.Equal([new RuleBoost("Title", "old", -100), new RuleBoost("Title", "sale", 100)], outcome.Boosts);
    }

    [Fact]
    public void UserData_IsReturnedInRunOrder_TaggedWithTheRule()
    {
        var outcome = Evaluate([Rule(1, priority: 2, userData: """{"n":1}"""), Rule(2, priority: 1, userData: """{"n":2}"""), Rule(3, priority: 3)]);

        Assert.Equal([2, 1], outcome.UserData.Select(data => data.RuleId));
        Assert.Equal(2, outcome.UserData[0].Data.GetProperty("n").GetInt32());
    }

    [Fact]
    public void Outcome_IsIdentical_ForAnyInputOrder()
    {
        RuleDefinition[] rules =
        [
            Rule(1, priority: 1, pins: [new(A, 1)], hides: [C]),
            Rule(2, priority: 1, pins: [new(B, 1)], boosts: [new("Title", "x", 30)]),
            Rule(3, priority: 2, pins: [new(A, 2), new(C, 3)], hides: [B], userData: """{"r":3}"""),
            Rule(4, priority: 3, boosts: [new("Title", "x", -10), new("Body", "y", 5)]),
        ];
        string expected = Describe(Evaluate(rules));

        var random = new Random(42);
        for (int run = 0; run < 50; run++)
        {
            Assert.Equal(expected, Describe(Evaluate(rules.OrderBy(_ => random.Next()).ToArray())));
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void FiveHundredRules_EvaluateUnderOneMillisecondMedian()
    {
        var rules = Enumerable.Range(1, 500)
            .Select(i => Rule(
                i,
                priority: i % 10 + 1,
                conditions:
                [
                    Condition(RuleAnchoring.Contains, $"term{i} coffee"),
                    Condition(RuleAnchoring.StartsWith, "coffee", facets: [new("type", "Article")]),
                    Condition(RuleAnchoring.Is, $"exact {i}", contactGroups: ["vip"]),
                ],
                pins: [new(Guid.NewGuid(), i % 20 + 1)],
                boosts: [new("Title", $"v{i % 7}", 5)]))
            .ToArray();
        var input = Input("coffee grinder deals", new() { ["type"] = ["Article"] }, ["vip"]);

        double Median()
        {
            for (int i = 0; i < 20; i++)
            {
                RuleEngine.Evaluate(rules, input);
            }

            var timings = new double[200];
            for (int i = 0; i < timings.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                RuleEngine.Evaluate(rules, input);
                timings[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            Array.Sort(timings);
            return timings[timings.Length / 2];
        }

        // Best of three rounds: a busy machine slows a round down, never speeds one up.
        double median = Enumerable.Range(0, 3).Min(_ => Median());
        if (!Debugger.IsAttached)
        {
            Assert.True(median < 1, $"Median {median:F3} ms");
        }
    }

    private static RuleDefinition Rule(
        int id,
        int priority = 1,
        RuleQueryCondition[]? conditions = null,
        RulePin[]? pins = null,
        Guid[]? hides = null,
        RuleBoost[]? boosts = null,
        string? userData = null,
        bool respectFilters = true) =>
        new(
            id,
            Index,
            priority,
            true,
            null,
            null,
            conditions ?? [],
            new RuleActions(pins ?? [], hides ?? [], boosts ?? [], userData is null ? null : JsonDocument.Parse(userData).RootElement.Clone(), respectFilters));

    private static RuleQueryCondition Condition(RuleAnchoring? anchoring = null, string? pattern = null, RuleFacet[]? facets = null, string[]? contactGroups = null) =>
        new(anchoring, pattern, facets ?? [], contactGroups);

    /// <summary>A member condition: a signed-in member, in one of <paramref name="roles"/> unless null.</summary>
    private static RuleQueryCondition Member(string[]? roles) => new(null, null, [], null) { Member = new RuleMember(roles) };

    private static RuleGroup Group(RuleMatch match, params RuleQueryCondition[] conditions) => new(match, conditions, []);

    /// <summary>A search input; <paramref name="memberRoles"/> null is an anonymous visitor, otherwise a signed-in member with those roles.</summary>
    private static RuleInput Input(string? query, Dictionary<string, IReadOnlyList<string>>? facets = null, string[]? contactGroups = null, string[]? memberRoles = null) =>
        new(
            Index,
            query,
            facets ?? [],
            new Lazy<IReadOnlySet<string>>(new HashSet<string>(contactGroups ?? [], StringComparer.Ordinal)),
            Now,
            new Lazy<bool>(() => memberRoles is not null),
            new Lazy<IReadOnlySet<string>>(new HashSet<string>(memberRoles ?? [], StringComparer.Ordinal)));

    private static RuleOutcome Evaluate(
        RuleDefinition[] rules, string? query = "coffee", Dictionary<string, IReadOnlyList<string>>? facets = null, string[]? contactGroups = null, string[]? memberRoles = null) =>
        RuleEngine.Evaluate(rules, Input(query, facets, contactGroups, memberRoles));

    private static bool Fired(RuleOutcome outcome) => outcome.FiredRuleIds.Count > 0;

    private static string Describe(RuleOutcome outcome) => string.Join(
        " | ",
        string.Join(',', outcome.FiredRuleIds),
        string.Join(',', outcome.Pins),
        string.Join(',', outcome.Hides),
        string.Join(',', outcome.Boosts),
        string.Join(',', outcome.UserData.Select(data => $"{data.RuleId}:{data.Data.GetRawText()}")));
}
