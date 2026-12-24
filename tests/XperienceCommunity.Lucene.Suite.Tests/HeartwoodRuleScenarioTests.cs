using System.Xml.Linq;

using Heartwood.Features.Search.Rules;

using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's own rule condition and action, its rule created in code, and its stored rules from before condition groups.</summary>
public sealed class HeartwoodRuleScenarioTests
{
    // Bug: a range over the year end never fires (December to February in January), or a plain range fires outside its months.
    [Theory]
    [InlineData(3, 5, 4, true)]
    [InlineData(3, 5, 3, true)]
    [InlineData(3, 5, 5, true)]
    [InlineData(3, 5, 6, false)]
    [InlineData(12, 2, 1, true)]
    [InlineData(12, 2, 12, true)]
    [InlineData(12, 2, 2, true)]
    [InlineData(12, 2, 3, false)]
    [InlineData(12, 2, 11, false)]
    public async Task SeasonalSale_FiresInItsMonths_InUtc_WrappingOverTheYearEnd(int from, int to, int month, bool fires)
    {
        // Late on the last day of the month in UTC, so a local-time reading would land in the next month.
        var now = new DateTimeOffset(2026, month, DateTime.DaysInMonth(2026, month), 23, 30, 0, TimeSpan.Zero);
        var condition = new SeasonalSaleCondition(new ManualClock(now));

        bool result = await condition.Evaluate(new SeasonalSaleProperties { FromMonth = from, ToMonth = to, Label = "Sale" },
            new RuleConditionContext("Heartwood", null, "chisel", new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(new HashSet<string>()), 1),
            CancellationToken.None);

        Assert.Equal(fires, result);
    }

    // Bug: the action boosts another field, the wrong brand or a fixed strength instead of the editor's choice.
    [Fact]
    public async Task FeatureBrand_BoostsTheChosenBrand_ByTheChosenStrength()
    {
        var actions = new RuleActionBuilder();

        await new FeatureBrandAction().Apply(new FeatureBrandProperties { Brand = "Stillwater Lathe", Strength = 70 },
            new RuleActionContext("Heartwood", null, "lathe", 1), actions, CancellationToken.None);

        Assert.Equal([new RuleBoost("Brand", "Stillwater Lathe", 70)], actions.Boosts);
    }

    // Bug: every start adds another copy of the rule, or a start writes the code's values over an editor's changes.
    [Fact]
    public async Task WinterSaleRule_IsCreatedOnce_AndAnEditedRuleIsLeftAsItIs()
    {
        var rules = new InMemoryRules();
        var seeder = new WinterSaleRuleSeeder(rules, NullLogger<WinterSaleRuleSeeder>.Instance);

        await seeder.StartAsync(CancellationToken.None);
        await seeder.StartAsync(CancellationToken.None);

        var created = Assert.Single(rules.Stored.Values);
        Assert.Equal((WinterSaleRuleSeeder.RuleGuid, "Winter workshop sale: feature Ironbark"), (created.Guid, created.Name));

        var edited = created with { Name = "Winter sale, edited", Priority = 3 };
        rules.Stored[edited.Guid] = edited;
        await seeder.StartAsync(CancellationToken.None);

        Assert.Same(edited, Assert.Single(rules.Stored.Values));
    }

    // Bug: the example's contact group rule, stored with the "contexts" key of rules from before condition groups, stops firing for a visitor in
    // the HeartwoodSearchers contact group, or fires for one outside it.
    [Theory]
    [InlineData("HeartwoodSearchers", true)]
    [InlineData("Guests", false)]
    [InlineData(null, false)]
    public void StoredContactGroupRule_FiresForAVisitorInTheGroup(string? group, bool fires)
    {
        // The example's "Returning searchers: sharpening guide" rule, as its Continuous Integration repository stores it.
        string file = Path.Combine(LocalizationConventionTests.RepositoryRoot(), "examples", "LuceneSuite", "App_Data", "CIRepository", "@global",
            "lucenesuite.rule", "8d6d638a-ece2-4fba-bbdd-ba6a86192358.xml");
        var stored = XDocument.Load(file).Root!;
        var parsed = RuleSerializer.Parse(new RuleMetadata(1, "Heartwood", 5, Publication.Always),
            stored.Element("Conditions")!.Value.Trim(), stored.Element("Actions")!.Value.Trim());
        Assert.Empty(parsed.Errors);
        IReadOnlySet<string> groups = group is null ? new HashSet<string>() : new HashSet<string> { group };

        var outcome = RuleEngine.Evaluate([parsed.Definition!],
            new RuleInput("Heartwood", "gouge", new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(groups), DateTime.UtcNow, new Lazy<bool>(() => false), new Lazy<IReadOnlySet<string>>(new HashSet<string>())));

        Assert.Equal(fires, outcome.FiredRuleIds.Count > 0);
    }

    // Bug: a rule stored before condition groups, as the example's repository still holds it, stops firing or fires on other searches.
    [Theory]
    [InlineData("gouge", true)]
    [InlineData("bowl gouge", true)]
    [InlineData("bowl", false)]
    public void StoredRuleFromBeforeGroups_FiresOnItsQuery(string query, bool fires)
    {
        // The example's "Gouge searches: free sharpening banner" rule, as its Continuous Integration repository stores it.
        string file = Path.Combine(LocalizationConventionTests.RepositoryRoot(), "examples", "LuceneSuite", "App_Data", "CIRepository", "@global",
            "lucenesuite.rule", "f6ec70fd-eaae-4051-8a2e-237df258291a.xml");
        var stored = XDocument.Load(file).Root!;
        var parsed = RuleSerializer.Parse(new RuleMetadata(1, "Heartwood", 10, Publication.Always),
            stored.Element("Conditions")!.Value.Trim(), stored.Element("Actions")!.Value.Trim());
        Assert.Empty(parsed.Errors);

        var outcome = RuleEngine.Evaluate([parsed.Definition!],
            new RuleInput("Heartwood", query, new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(new HashSet<string>()), DateTime.UtcNow, new Lazy<bool>(() => false), new Lazy<IReadOnlySet<string>>(new HashSet<string>())));

        Assert.Equal(fires ? """{"banner":"Free sharpening with every gouge"}""" : null, outcome.UserData.SingleOrDefault()?.Data.GetRawText());
    }

    /// <summary>Stands in for the rule table: rules kept by GUID, with the service's GUID handling on create and update.</summary>
    private sealed class InMemoryRules : ISuiteRuleService
    {
        /// <summary>The saved rules by GUID.</summary>
        public Dictionary<Guid, SuiteRule> Stored { get; } = [];

        public Task<IReadOnlyList<SuiteRuleError>> ValidateAsync(SuiteRule rule, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SuiteRuleError>>([]);

        public Task<SuiteRuleResult> CreateAsync(SuiteRule rule, CancellationToken cancellationToken = default)
        {
            var saved = rule.Guid == Guid.Empty ? rule with { Guid = Guid.NewGuid() } : rule;
            if (!Stored.TryAdd(saved.Guid, saved))
            {
                return Task.FromResult(new SuiteRuleResult(null, [new SuiteRuleError("guid", "rule.guidtaken", "Another rule has this GUID.")]));
            }

            return Task.FromResult(new SuiteRuleResult(saved, []));
        }

        public Task<SuiteRuleResult> UpdateAsync(SuiteRule rule, CancellationToken cancellationToken = default)
        {
            if (!Stored.ContainsKey(rule.Guid))
            {
                return Task.FromResult(new SuiteRuleResult(null, [new SuiteRuleError("guid", "rule.notfound", "No rule has this GUID.")]));
            }

            Stored[rule.Guid] = rule;
            return Task.FromResult(new SuiteRuleResult(rule, []));
        }

        public Task<SuiteRule?> GetAsync(Guid guid, CancellationToken cancellationToken = default) => Task.FromResult(Stored.GetValueOrDefault(guid));

        public Task<IReadOnlyList<SuiteRule>> ListAsync(string indexName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SuiteRule>>([.. Stored.Values]);

        public Task<bool> DeleteAsync(Guid guid, CancellationToken cancellationToken = default) => Task.FromResult(Stored.Remove(guid));
    }
}
