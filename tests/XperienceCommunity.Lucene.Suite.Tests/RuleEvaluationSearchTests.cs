using System.Text.Json;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Tests;

[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.FlagCondition>("Tests.Eval.Flag", "Flag")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.ThrowingCondition>("Tests.Eval.Throws", "Throws")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.WaitingCondition>("Tests.Eval.Waits", "Waits")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.TokenIgnoringCondition>("Tests.Eval.IgnoresToken", "Ignores the token")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.RequestCancelingCondition>("Tests.Eval.CancelsRequest", "Cancels the request")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.ScopedCondition>("Tests.Eval.Scoped", "Scoped")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.ResumingCondition>("Tests.Eval.Resumes", "Resumes after the search")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.BlockingCondition>("Tests.Eval.Blocks", "Blocks its thread")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.BlockingConstructionCondition>("Tests.Eval.BlocksInConstructor", "Blocks its thread when created")]
[assembly: RegisterRuleCondition<RuleEvaluationSearchTests.CountingCondition>("Tests.Eval.Counts", "Counts its calls")]
[assembly: RegisterRuleAction<RuleEvaluationSearchTests.EffectsAction>("Tests.Eval.Effects", "Effects")]

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class RuleEvaluationSearchTests
{
    private const string Index = "evaluation-test";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly TimeSpan Ample = TimeSpan.FromMinutes(5);
    private static readonly Guid Machine = new("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Grinder = new("aaaaaaaa-0000-0000-0000-000000000002");

    // The machine outranks the grinder on "espresso" (two title hits), so pins, hides and boosts visibly reorder.
    // Brand is tokenized (lower-cased terms); Type and Maker are keywords (one exact, case-sensitive term).
    private static readonly IndexSearcher Searcher = Build(
        Document(Machine, "Espresso Machines espresso", "Machine", "Maple", "Heartwood House"),
        Document(Grinder, "Espresso Grinders", "Grinder", "Ironbark", "Ironbark Tool Co."));

    // Bug: custom conditions combined with built-in ones in the wrong group logic, so a rule fires on the wrong searches.
    [Theory]
    [InlineData("""{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"espresso"}},{"type":"Tests.Eval.Flag","properties":{"matches":true}}]}]}""", true)]
    [InlineData("""{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"espresso"}},{"type":"Tests.Eval.Flag","properties":{"matches":false}}]}]}""", false)]
    [InlineData("""{"match":"any","groups":[{"match":"any","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"tea"}},{"type":"Tests.Eval.Flag","properties":{"matches":true}}]}]}""", true)]
    [InlineData("""{"match":"any","groups":[{"match":"any","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"tea"}},{"type":"Tests.Eval.Flag","properties":{"matches":false}}]}]}""", false)]
    [InlineData("""{"match":"all","groups":[{"conditions":[{"type":"Tests.Eval.Flag","properties":{"matches":true}}]},{"conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"tea"}}]}]}""", false)]
    [InlineData("""{"match":"any","groups":[{"conditions":[{"type":"Tests.Eval.Flag","properties":{"matches":false}}]},{"conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"espresso"}}]}]}""", true)]
    [InlineData("""{"match":"any","groups":[{"conditions":[{"type":"Tests.Eval.Flag"}]}]}""", false)]
    public void CustomCondition_FiresItsRule_WithTheGroupLogicOfTheBuiltInOnes(string conditions, bool fires)
    {
        var response = Search(new Setup(), Rule(1, conditions, Pin(Grinder, 1)));

        Assert.Equal(fires ? [1] : [], response.FiredRuleIds);
        Assert.Equal(fires ? Grinder : Machine, response.Hits[0].ItemGuid);
        Assert.Empty(response.SkippedRules);
    }

    // Bug: a broken, slow, missing or misconfigured custom condition fails the search, or takes other rules down with it.
    [Theory]
    [InlineData("""{"type":"Tests.Eval.Throws"}""", "Tests.Eval.Throws", SuiteRuleSkipReason.Failed)]
    [InlineData("""{"type":"Tests.Eval.Waits"}""", "Tests.Eval.Waits", SuiteRuleSkipReason.Timeout)]
    [InlineData("""{"type":"Tests.Eval.IgnoresToken"}""", "Tests.Eval.IgnoresToken", SuiteRuleSkipReason.Timeout)]
    [InlineData("""{"type":"Tests.Eval.Missing","properties":{"x":1}}""", "Tests.Eval.Missing", SuiteRuleSkipReason.Unregistered)]
    [InlineData("""{"type":"Tests.Eval.Flag","properties":{"matches":"yes"}}""", "Tests.Eval.Flag", SuiteRuleSkipReason.InvalidProperties)]
    [InlineData("""{"type":"Tests.Eval.Flag","properties":{"unknown":true}}""", "Tests.Eval.Flag", SuiteRuleSkipReason.InvalidProperties)]
    public void FailingCustomCondition_SkipsOnlyItsRule_AndTheResponseNamesTheReason(string condition, string type, SuiteRuleSkipReason reason)
    {
        var setup = new Setup { Budget = TimeSpan.FromMilliseconds(50) };

        var response = Search(setup, Rule(1, Group(condition), Pin(Grinder, 1)), Rule(2, null, """{"hides":["aaaaaaaa-0000-0000-0000-000000000001"]}"""));

        Assert.Equal([Grinder], response.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Equal([2], response.FiredRuleIds);
        Assert.Equal([new SuiteSkippedRule(1, type, reason)], response.SkippedRules);
        Assert.Contains(setup.Logger.Warnings, warning => warning.Contains("rule 1 ", StringComparison.Ordinal) && warning.Contains(type, StringComparison.Ordinal));
    }

    // Bug: each rule gets a fresh budget, so many slow rules stall the search for budget × rules.
    [Fact]
    public void Budget_IsSharedByTheSearch_SoARuleAfterOneThatUsedItUpIsSkipped()
    {
        var response = Search(
            new Setup { Budget = TimeSpan.FromMilliseconds(50) },
            Rule(1, Group("""{"type":"Tests.Eval.Waits"}"""), Pin(Grinder, 1)),
            Rule(2, Group("""{"type":"Tests.Eval.Flag","properties":{"matches":true}}"""), Pin(Grinder, 1)));

        Assert.Empty(response.FiredRuleIds);
        Assert.Equal([SuiteRuleSkipReason.Timeout, SuiteRuleSkipReason.Timeout], response.SkippedRules.Select(skipped => skipped.Reason));
    }

    // Bug: code that blocks its thread before its first await (or while it is created) holds the search past the budget.
    [Theory]
    [InlineData("Tests.Eval.Blocks")]
    [InlineData("Tests.Eval.BlocksInConstructor")]
    public void SynchronouslyBlockingCondition_IsSkippedAtTheBudget(string type)
    {
        var setup = new Setup { Budget = TimeSpan.FromMilliseconds(50) };
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var response = Search(setup, Rule(1, Group($$"""{"type":"{{type}}"}"""), Pin(Grinder, 1)));
        stopwatch.Stop();
        setup.Services.GetRequiredService<Gate>().Release.SetResult();

        Assert.Equal([new SuiteSkippedRule(1, type, SuiteRuleSkipReason.Timeout)], response.SkippedRules);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    // Bug: an aborted request leaves custom conditions running until the budget ends (here: never), or logs the abort as a failure.
    [Fact]
    public void AbortedRequest_CancelsTheCustomConditions_WithoutAWarning()
    {
        var setup = new Setup { Budget = Ample };
        setup.Accessor.HttpContext = new DefaultHttpContext { RequestServices = setup.Services, RequestAborted = setup.Services.GetRequiredService<RequestAbort>().Source.Token };

        var response = Search(setup, Rule(1, Group("""{"type":"Tests.Eval.CancelsRequest"}"""), Pin(Grinder, 1)));

        Assert.Equal([new SuiteSkippedRule(1, "Tests.Eval.CancelsRequest", SuiteRuleSkipReason.Timeout)], response.SkippedRules);
        Assert.Empty(setup.Logger.Warnings);
    }

    // Bug: the custom code's exception message (which may quote the visitor's query) or the query itself reaches the log, or the log does
    // not say what failed.
    [Fact]
    public void SkipWarning_DoesNotContainTheQueryText()
    {
        var setup = new Setup();

        Search(setup, Rule(7, Group("""{"type":"Tests.Eval.Throws"}"""), Pin(Grinder, 1)), "espresso secret");

        string warning = Assert.Single(setup.Logger.Warnings);
        Assert.Contains("Tests.Eval.Throws", warning, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", warning, StringComparison.OrdinalIgnoreCase);
    }

    // Bug: inside a request, a call abandoned at the budget resumes on the request's scoped services after the request disposed them.
    [Fact]
    public async Task InARequest_ACallAbandonedAtTheBudget_KeepsItsScopedServicesAfterTheRequestEnds()
    {
        var setup = new Setup { Budget = TimeSpan.FromMilliseconds(50) };
        var gate = setup.Services.GetRequiredService<Gate>();
        var request = setup.Services.CreateScope();
        setup.Accessor.HttpContext = new DefaultHttpContext { RequestServices = request.ServiceProvider };

        var response = Search(setup, Rule(1, Group("""{"type":"Tests.Eval.Resumes"}"""), Pin(Grinder, 1)));
        request.Dispose();
        gate.Release.SetResult();

        Assert.Equal([new SuiteSkippedRule(1, "Tests.Eval.Resumes", SuiteRuleSkipReason.Timeout)], response.SkippedRules);
        Assert.False(await gate.Resumed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // Bug: outside a request the scope created for custom conditions is never disposed, leaking its scoped services.
    [Fact]
    public void WithoutARequest_CustomConditionsGetTheirOwnScope_DisposedAfterTheSearch()
    {
        var setup = new Setup();

        var response = Search(setup, Rule(1, Group("""{"type":"Tests.Eval.Scoped"}"""), Pin(Grinder, 1)));

        Assert.Equal([1], response.FiredRuleIds);
        Assert.Equal(1, setup.Services.GetRequiredService<DisposalLog>().Count);
    }

    // Bug: the scope created for custom conditions is disposed while a call abandoned at the budget still runs, so it resumes on dead services.
    [Fact]
    public async Task WithoutARequest_TheScopeOutlivesACallAbandonedAtTheBudget()
    {
        var setup = new Setup { Budget = TimeSpan.FromMilliseconds(50) };
        var gate = setup.Services.GetRequiredService<Gate>();
        var log = setup.Services.GetRequiredService<DisposalLog>();

        var response = Search(setup, Rule(1, Group("""{"type":"Tests.Eval.Resumes"}"""), Pin(Grinder, 1)));
        int disposedAfterSearch = log.Count;
        gate.Release.SetResult();

        Assert.Equal([new SuiteSkippedRule(1, "Tests.Eval.Resumes", SuiteRuleSkipReason.Timeout)], response.SkippedRules);
        Assert.Equal(0, disposedAfterSearch);
        Assert.False(await gate.Resumed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await log.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    // Bug: abandoned calls pile up without limit, each holding a pool thread and its search's scope; or a full cap never frees again.
    [Fact]
    public async Task AtTheAbandonedCallCap_CustomCodeIsNotStarted_UntilAnAbandonedCallEnds()
    {
        var setup = new Setup { Budget = TimeSpan.FromMilliseconds(50), Abandoned = new(1) };
        var gate = setup.Services.GetRequiredService<Gate>();
        var calls = setup.Services.GetRequiredService<CallLog>();
        var counting = Rule(2, Group("""{"type":"Tests.Eval.Counts"}"""), Pin(Grinder, 1));

        Search(setup, Rule(1, Group("""{"type":"Tests.Eval.Resumes"}"""), Pin(Grinder, 1)));
        var refused = Search(setup, counting);

        Assert.Equal([new SuiteSkippedRule(2, "Tests.Eval.Counts", SuiteRuleSkipReason.Timeout)], refused.SkippedRules);
        Assert.Equal(0, calls.Count);
        Assert.Contains(setup.Logger.Warnings, warning => warning.Contains("abandoned at their time budget", StringComparison.Ordinal));

        gate.Release.SetResult();
        await gate.Resumed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (setup.Abandoned.IsFull && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        var ran = Search(setup, counting);

        Assert.Equal([2], ran.FiredRuleIds);
        Assert.Equal(1, calls.Count);
    }

    // Bug: what a custom action records is applied differently from (or not at all like) the same built-in action.
    [Theory]
    [InlineData("""{"type":"LuceneSuite.Pin","properties":{"itemGuid":"aaaaaaaa-0000-0000-0000-000000000002","position":1}}""", """{"type":"Tests.Eval.Effects","properties":{"pin":"aaaaaaaa-0000-0000-0000-000000000002","position":1}}""")]
    [InlineData("""{"type":"LuceneSuite.Hide","properties":{"itemGuid":"aaaaaaaa-0000-0000-0000-000000000001"}}""", """{"type":"Tests.Eval.Effects","properties":{"hide":"aaaaaaaa-0000-0000-0000-000000000001"}}""")]
    [InlineData("""{"type":"LuceneSuite.Boost","properties":{"field":"Type","value":"Grinder","strength":100}}""", """{"type":"Tests.Eval.Effects","properties":{"boostField":"Type","boostValue":"Grinder","strength":100}}""")]
    public void CustomAction_ChangesResultsLikeTheBuiltInAction(string builtIn, string custom)
    {
        var baseline = Search(new Setup());
        var expected = Search(new Setup(), Rule(1, null, $"[{builtIn}]"));
        var actual = Search(new Setup(), Rule(1, null, $"[{custom}]"));

        Assert.NotEqual(Describe(baseline), Describe(expected));
        Assert.Equal(Describe(expected), Describe(actual));
        Assert.Equal([1], actual.FiredRuleIds);
    }

    // Bug: a custom filter is ignored, or one on a field the index does not have empties every search instead of skipping its rule.
    [Theory]
    [InlineData("Type", "Grinder", 1, false)]
    [InlineData("Colour", "Red", 2, true)]
    public void CustomFilter_RestrictsTheResults_AndOneOnAnUnknownFieldSkipsItsRule(string field, string value, int hits, bool skipped)
    {
        var response = Search(new Setup(), Rule(1, null, $$$"""[{"type":"Tests.Eval.Effects","properties":{"filterField":"{{{field}}}","filterValue":"{{{value}}}"}}]"""));

        Assert.Equal(hits, response.TotalHits);
        Assert.Equal(skipped ? [new SuiteSkippedRule(1, "Tests.Eval.Effects", SuiteRuleSkipReason.Failed)] : [], response.SkippedRules);
    }

    // Bug: an action recording more than a rule may have is applied in part, instead of skipping its rule.
    [Fact]
    public void CustomAction_OverTheBuilderLimits_SkipsItsRule()
    {
        var response = Search(new Setup(), Rule(1, null, """[{"type":"Tests.Eval.Effects","properties":{"filterField":"Type","filterValue":"Grinder","repeat":11}}]"""));

        Assert.Equal(2, response.TotalHits);
        Assert.Equal([new SuiteSkippedRule(1, "Tests.Eval.Effects", SuiteRuleSkipReason.Failed)], response.SkippedRules);
    }

    // Bug: the field lookup compares the query unanalyzed with a tokenized field (or analyzed with a keyword field), or matches a prefix.
    [Theory]
    [InlineData("maple", "Brand", true)]
    [InlineData("  MAPLE ", "Brand", true)]
    [InlineData("map", "Brand", false)]
    [InlineData("maple ironbark", "Brand", false)]
    [InlineData("Grinder", "Type", true)]
    [InlineData("ironbark tool co.", "Maker", true)]
    [InlineData(" IRONBARK  tool CO. ", "Maker", true)]
    [InlineData("ironbark", "Maker", false)]
    [InlineData("", "Brand", false)]
    public void QueryMatchesField_Fires_WhenTheFieldHoldsTheQueryAsOneIndexedValue(string query, string field, bool fires)
    {
        var response = Search(new Setup(), Rule(1, Group(MatchesField(field)), Pin(Grinder, 1)), query);

        Assert.Equal(fires ? [1] : [], response.FiredRuleIds);
        Assert.Empty(response.SkippedRules);
    }

    // Bug: above the value cap the rule is skipped, or stops matching even its exact analyzed terms.
    [Theory]
    [InlineData("maple", "Brand", true)]
    [InlineData("ironbark tool co.", "Maker", false)]
    public void QueryMatchesField_AboveTheValueCap_MatchesExactAnalyzedTermsOnly_WithoutSkipping(string query, string field, bool fires)
    {
        var response = Search(new Setup { MaxFieldValues = 1 }, [Rule(1, Group(MatchesField(field)), Pin(Grinder, 1))], query, FreshIndex());

        Assert.Equal(fires ? [1] : [], response.FiredRuleIds);
        Assert.Empty(response.SkippedRules);
    }

    // Bug: a field of few but very long values is read whole, so one rule holds megabytes per reader; or it stops matching its exact analyzed
    // terms.
    [Theory]
    [InlineData("ironbark tool co.", "Maker", false)]
    [InlineData("maple", "Brand", true)]
    public void QueryMatchesField_AboveTheCharacterBudget_MatchesExactAnalyzedTermsOnly(string query, string field, bool fires)
    {
        // Maker's two values have 32 characters together, Brand's 13.
        var response = Search(new Setup { MaxFieldChars = 12 }, [Rule(1, Group(MatchesField(field)), Pin(Grinder, 1))], query, FreshIndex());

        Assert.Equal(fires ? [1] : [], response.FiredRuleIds);
        Assert.Empty(response.SkippedRules);
    }

    // Bug: the over-cap warning repeats on every search, or never names the field.
    [Fact]
    public void QueryMatchesField_AboveTheValueCap_WarnsOncePerReaderAndField()
    {
        var setup = new Setup { MaxFieldValues = 1 };
        var searcher = FreshIndex();
        RuleDefinition[] rules = [Rule(1, Group(MatchesField("Maker")), Pin(Grinder, 1))];

        Search(setup, rules, "ironbark tool co.", searcher);
        Search(setup, rules, "heartwood house", searcher);

        string warning = Assert.Single(setup.Logger.Warnings);
        Assert.Contains("case-insensitive matching is off for field Maker on index " + Index + ": more than 1 values", warning, StringComparison.Ordinal);
    }

    // Bug: the lookup reads the whole index, so a value held only by content the visitor cannot see, content in another language or a deleted
    // document fires the rule (and tells the visitor the value exists).
    [Theory]
    [InlineData("maple", "Brand", true)]
    [InlineData("HEARTWOOD  house", "Maker", true)]
    [InlineData("walnut", "Brand", false)]
    [InlineData("walnut works", "Maker", false)]
    [InlineData("cedar", "Brand", false)]
    [InlineData("cedar co", "Maker", false)]
    [InlineData("birch", "Brand", false)]
    [InlineData("birch bros", "Maker", false)]
    public void QueryMatchesField_MatchesOnlyDocumentsTheSearchMayReturn(string query, string field, bool fires)
    {
        // Visible, members-only, German and deleted, each with its own brand and maker.
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            writer.AddDocument(Restricted(Document(Machine, "Espresso", "Machine", "Maple", "Heartwood House"), "public", "en"));
            writer.AddDocument(Restricted(Document(Grinder, "Espresso", "Grinder", "Walnut", "Walnut Works"), "members", "en"));
            writer.AddDocument(Restricted(Document(Guid.NewGuid(), "Espresso", "Grinder", "Cedar", "Cedar Co"), "public", "de"));
            var deleted = Guid.NewGuid();
            writer.AddDocument(Restricted(Document(deleted, "Espresso", "Grinder", "Birch", "Birch Bros"), "public", "en"));
            writer.DeleteDocuments(new Term(BaseDocumentProperties.ITEM_GUID, deleted.ToString()));
        }

        var response = Search(
            new Setup(),
            [Rule(1, Group(MatchesField(field)), Pin(Grinder, 1))],
            query,
            new IndexSearcher(DirectoryReader.Open(directory)),
            request => request with { LanguageName = "en", VisitorAccess = TestAccess.Only(new TermQuery(new Term("Access", "public"))) });

        Assert.Equal(fires ? [1] : [], response.FiredRuleIds);
    }

    // Bug: a field the index does not have throws, or silently never fires instead of being reported.
    [Fact]
    public void QueryMatchesField_OnAFieldTheIndexDoesNotHave_SkipsItsRule()
    {
        var response = Search(new Setup(), Rule(1, Group(MatchesField("Colour")), Pin(Grinder, 1)), "maple");

        Assert.Equal([new SuiteSkippedRule(1, "LuceneSuite.QueryMatchesField", SuiteRuleSkipReason.InvalidProperties)], response.SkippedRules);
    }

    // Bug: the built-in field lookup counts against the custom budget, so slow custom code silences it.
    [Fact]
    public void QueryMatchesField_StillFires_AfterCustomCodeUsedUpTheBudget()
    {
        var response = Search(
            new Setup { Budget = TimeSpan.FromMilliseconds(50) },
            [Rule(1, Group("""{"type":"Tests.Eval.Waits"}"""), Pin(Grinder, 1)), Rule(2, Group(MatchesField("Brand")), Pin(Grinder, 1))],
            "maple");

        Assert.Equal([2], response.FiredRuleIds);
    }

    // Bug: an assumed developer condition is ignored, matches a condition of another type or other settings, depends on whitespace in the
    // settings, still runs the developer's code, or applies to a visitor's search.
    [Theory]
    [InlineData("""{"type":"Tests.Eval.Flag","properties":{"matches":false}}""", """ { "matches" : false } """, "Tests.Eval.Flag", true)]
    [InlineData("""{"type":"Tests.Eval.Flag","properties":{"matches":false}}""", """{"matches":true}""", "Tests.Eval.Flag", false)]
    [InlineData("""{"type":"Tests.Eval.Throws"}""", null, "Tests.Eval.Throws", true)]
    public void AssumedCondition_CountsAsMet_OnlyForTheSameTypeAndSettings_InAnAdminSearch(string condition, string? settings, string type, bool fires)
    {
        RuleTypedEntry[] assumed = [new(type, settings is null ? null : JsonDocument.Parse(settings).RootElement.Clone())];
        var rule = Rule(1, Group(condition), Pin(Grinder, 1));

        var admin = Search(new Setup(), [rule], "espresso", configure: request => request with { IsAdminSearch = true, AssumedConditions = assumed });
        var visitor = Search(new Setup(), [rule], "espresso", configure: request => request with { AssumedConditions = assumed });

        Assert.Equal(fires ? [1] : [], admin.FiredRuleIds);
        Assert.Empty(admin.SkippedRules);
        Assert.Empty(visitor.FiredRuleIds);
    }

    // Bug: settings stored with another member order, nesting order or whitespace stop matching an assumed condition, or a different array
    // order or value still matches.
    [Theory]
    [InlineData("""{"b":1,"a":{"y":[2,1],"x":"s"}}""", """ { "a" : { "x" : "s", "y" : [2, 1] }, "b" : 1 } """, true)]
    [InlineData("""{"b":1,"a":{"y":[2,1],"x":"s"}}""", """{"a":{"x":"s","y":[1,2]},"b":1}""", false)]
    [InlineData("""{"b":1}""", """{"b":2}""", false)]
    [InlineData("""{}""", null, true)]
    [InlineData("""null""", null, true)]
    public void Canonical_IsEqual_OnlyForTheSameSettings(string left, string? right, bool equal)
    {
        static JsonElement? Parse(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();

        Assert.Equal(equal, RuleSerializer.Canonical(Parse(left)) == RuleSerializer.Canonical(Parse(right)));
    }

    // Bug: an assumed member condition only matches a rule condition with exactly its settings, so a rule for "Editors or Authors" ignores an
    // assumed editor; Signed-in member alone fires a role rule; the roles of several assumed conditions don't add up; or a visitor's search
    // can assume a member.
    [Theory]
    [InlineData("""["editors"]""", """{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["editors","authors"]}}""", true)]
    [InlineData("""["editors"]""", """{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["authors","editors"]}}""", true)]
    [InlineData("""["editors"]""", """{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["authors"]}}""", false)]
    [InlineData("""["editors"]""", """{"type":"LuceneSuite.SignedInMember"}""", true)]
    [InlineData(null, """{"type":"LuceneSuite.SignedInMember"}""", true)]
    [InlineData(null, """{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["editors"]}}""", false)]
    [InlineData("""["authors"]|["editors"]""", """{"type":"LuceneSuite.MemberRole","properties":{"memberRoles":["editors"]}}""", true)]
    public void AssumedMemberConditions_SimulateASignedInMemberWithTheirRoles(string? roles, string condition, bool fires)
    {
        // Each "|"-separated list is one assumed Member is in role condition; null assumes Signed-in member.
        RuleTypedEntry[] assumed = roles is null
            ? [new("luceneSuite.signedInMember", null)]
            : [.. roles.Split('|').Select(list => new RuleTypedEntry("LuceneSuite.MemberRole", JsonDocument.Parse($$"""{"memberRoles":{{list}}}""").RootElement.Clone()))];
        var rule = Rule(1, Group(condition), Pin(Grinder, 1));

        var admin = Search(new Setup(), [rule], "espresso", configure: request => request with { IsAdminSearch = true, AssumedConditions = assumed });
        var visitor = Search(new Setup(), [rule], "espresso", configure: request => request with { AssumedConditions = assumed });

        Assert.Equal(fires ? [1] : [], admin.FiredRuleIds);
        Assert.Empty(visitor.FiredRuleIds);
    }

    // Bug: an assumed developer condition still runs its code (a slow or failing condition then skips the rule the admin asked about).
    [Fact]
    public void AssumedDeveloperCondition_IsNotEvaluated()
    {
        var setup = new Setup();
        var rule = Rule(1, Group("""{"type":"Tests.Eval.Counts"}"""), Pin(Grinder, 1));

        var response = Search(setup, [rule], "espresso", configure: request => request with { IsAdminSearch = true, AssumedConditions = [new("Tests.Eval.Counts", null)] });

        Assert.Equal([1], response.FiredRuleIds);
        Assert.Equal(0, setup.Services.GetRequiredService<CallLog>().Count);
    }

    private static SuiteSearchResponse Search(Setup setup, params RuleDefinition[] rules) => Search(setup, rules, "espresso");

    private static SuiteSearchResponse Search(Setup setup, RuleDefinition rule, string query) => Search(setup, [rule], query);

    private static SuiteSearchResponse Search(
        Setup setup,
        RuleDefinition[] rules,
        string query,
        IndexSearcher? searcher = null,
        Func<SuiteSearchRequest, SuiteSearchRequest>? configure = null)
    {
        var options = setup.Services.GetRequiredService<IOptions<SuiteSearchOptions>>().Value;
        var service = new SuiteSearchService(null!, null!, setup.Services, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options),
            new FixedRules(rules), FixedSynonyms.None, FixedStopwords.None, FixedSuggestionLists.None, setup.Accessor, TimeProvider.System, setup.Logger)
        {
            MaxFieldValues = setup.MaxFieldValues,
            MaxFieldChars = setup.MaxFieldChars,
            AbandonedCalls = setup.Abandoned,
        };
        var request = new SuiteSearchRequest { IndexName = Index, Query = query, TrackAnalytics = false };
        request = configure?.Invoke(request) ?? request;
        return service.SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher ?? Searcher));
    }

    private static RuleDefinition Rule(int id, string? conditions, string? actions)
    {
        var result = RuleSerializer.Parse(new RuleMetadata(id, Index, 1, Publication.Always), conditions, actions);
        Assert.Empty(result.Errors);
        return result.Definition!;
    }

    private static string Group(string condition) => $$"""{"match":"any","groups":[{"match":"all","conditions":[{{condition}}]}]}""";

    private static string MatchesField(string field) => $$$"""{"type":"LuceneSuite.QueryMatchesField","properties":{"field":"{{{field}}}"}}""";

    private static string Pin(Guid item, int position) => $$$"""[{"type":"LuceneSuite.Pin","properties":{"itemGuid":"{{{item}}}","position":{{{position}}}}}]""";

    private static string Describe(SuiteSearchResponse response) =>
        $"{response.TotalHits}|" + string.Join(",", response.Hits.Select(hit => $"{hit.ItemGuid}:{hit.Score:R}"));

    // The shared index's documents in a reader of their own, so values cached per reader start empty.
    private static IndexSearcher FreshIndex() => Build(
        Document(Machine, "Espresso Machines espresso", "Machine", "Maple", "Heartwood House"),
        Document(Grinder, "Espresso Grinders", "Grinder", "Ironbark", "Ironbark Tool Co."));

    private static Document Document(Guid guid, string title, string type, string brand, string maker) =>
    [
        new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES),
        new TextField("Title", title, Field.Store.YES),
        new StringField("Type", type, Field.Store.YES),
        new TextField("Brand", brand, Field.Store.YES),
        new StringField("Maker", maker, Field.Store.YES),
    ];

    private static Document Restricted(Document document, string access, string language)
    {
        document.Add(new StringField("Access", access, Field.Store.NO));
        document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, language, Field.Store.NO));
        return document;
    }

    private static IndexSearcher Build(params Document[] documents)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            foreach (var document in documents)
            {
                writer.AddDocument(document);
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>The services, request and log of one test search.</summary>
    private sealed class Setup
    {
        private ServiceProvider? services;

        /// <summary>The search's budget for custom code; ample unless a test runs it out.</summary>
        public TimeSpan Budget { get; init; } = Ample;

        /// <summary>Most values of a field compared ignoring case.</summary>
        public int MaxFieldValues { get; init; } = RuleEvaluator.MaxFieldValues;

        /// <summary>The abandoned calls of this setup's searches, so other tests' abandoned calls never count.</summary>
        public RuleEvaluator.AbandonedCalls Abandoned { get; init; } = new(RuleEvaluator.MaxAbandonedCalls);

        /// <summary>Most characters of a field's values read to compare them ignoring case.</summary>
        public int MaxFieldChars { get; init; } = RuleEvaluator.MaxFieldChars;

        /// <summary>The request the search runs in; none unless a test sets one.</summary>
        public HttpContextAccessor Accessor { get; } = new();

        /// <summary>The search's warnings.</summary>
        public WarningLogger Logger { get; } = new();

        /// <summary>The site's services: the rule types of this assembly and the Suite, and the test conditions' dependencies.</summary>
        public ServiceProvider Services => services ??= new ServiceCollection()
            .AddSingleton(new RuleTypeRegistry([typeof(RuleEvaluationSearchTests).Assembly, typeof(RuleTypeRegistry).Assembly]))
            .AddSingleton(Options.Create(Configured(Budget)))
            .AddSingleton<RequestAbort>()
            .AddSingleton<DisposalLog>()
            .AddSingleton<Gate>()
            .AddSingleton<CallLog>()
            .AddScoped<ScopedMarker>()
            .BuildServiceProvider();

        private static SuiteSearchOptions Configured(TimeSpan budget)
        {
            var options = new SuiteSearchOptions();
            options.SearchFields[Index] = new() { ["Title"] = 1f };
            options.Rules.CustomConditionBudget = budget;
            return options;
        }
    }

    /// <summary>Keeps warnings with their exception, so a test sees everything a warning would write.</summary>
    internal sealed class WarningLogger : ILogger<SuiteSearchService>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add($"{formatter(state, exception)} {exception}");
            }
        }
    }

    /// <summary>The cancellation of the test's request, which a condition triggers.</summary>
    public sealed class RequestAbort
    {
        public CancellationTokenSource Source { get; } = new();
    }

    /// <summary>Counts disposed <see cref="ScopedMarker"/>s.</summary>
    public sealed class DisposalLog
    {
        public int Count { get; set; }

        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Counts the calls of <see cref="CountingCondition"/>.</summary>
    public sealed class CallLog
    {
        public int Count { get; set; }
    }

    /// <summary>Holds a condition past the search, then reports whether its scoped service was disposed when it resumed.</summary>
    public sealed class Gate
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Resumed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>A scoped service that counts its disposals.</summary>
    /// <param name="log">Counts disposals.</param>
    public sealed class ScopedMarker(DisposalLog log) : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose()
        {
            IsDisposed = true;
            log.Count++;
            log.Disposed.TrySetResult();
        }
    }

    /// <summary>Settings of <see cref="FlagCondition"/>.</summary>
    public sealed class FlagProperties : IRuleConditionProperties
    {
        public bool Matches { get; set; }
    }

    /// <summary>Matches as its settings say.</summary>
    public sealed class FlagCondition : RuleCondition<FlagProperties>
    {
        public override ValueTask<bool> Evaluate(FlagProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(properties.Matches);
    }

    /// <summary>Throws with the query in its message.</summary>
    public sealed class ThrowingCondition : RuleCondition
    {
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"Cannot decide {context.Query}");
    }

    /// <summary>Waits until canceled.</summary>
    public sealed class WaitingCondition : RuleCondition
    {
        public override async ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return true;
        }
    }

    /// <summary>Never completes and ignores its token.</summary>
    public sealed class TokenIgnoringCondition : RuleCondition
    {
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) =>
            new(new TaskCompletionSource<bool>().Task);
    }

    /// <summary>Aborts the test's request, then waits until canceled.</summary>
    /// <param name="abort">The request's cancellation.</param>
    public sealed class RequestCancelingCondition(RequestAbort abort) : RuleCondition
    {
        public override async ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken)
        {
            await abort.Source.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return true;
        }
    }

    /// <summary>Ignores its token and waits for the test's gate, then reports whether its scoped service is disposed.</summary>
    /// <param name="marker">The scoped service.</param>
    /// <param name="gate">The test's gate.</param>
    public sealed class ResumingCondition(ScopedMarker marker, Gate gate) : RuleCondition
    {
        public override async ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken)
        {
            await gate.Release.Task;
            gate.Resumed.SetResult(marker.IsDisposed);
            return true;
        }
    }

    /// <summary>Blocks its thread until the test's gate opens (at most 5 seconds), then matches.</summary>
    /// <param name="gate">The test's gate.</param>
    public sealed class BlockingCondition(Gate gate) : RuleCondition
    {
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(gate.Release.Task.Wait(TimeSpan.FromSeconds(5)));
    }

    /// <summary>Blocks its thread while it is created until the test's gate opens (at most 5 seconds), then matches.</summary>
    public sealed class BlockingConstructionCondition : RuleCondition
    {
        public BlockingConstructionCondition(Gate gate) => gate.Release.Task.Wait(TimeSpan.FromSeconds(5));

        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) => ValueTask.FromResult(true);
    }

    /// <summary>Counts its calls and matches.</summary>
    /// <param name="log">The test's call count.</param>
    public sealed class CountingCondition(CallLog log) : RuleCondition
    {
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken)
        {
            log.Count++;
            return ValueTask.FromResult(true);
        }
    }

    /// <summary>Matches while its scoped service is not disposed.</summary>
    /// <param name="marker">The scoped service.</param>
    public sealed class ScopedCondition(ScopedMarker marker) : RuleCondition
    {
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) => ValueTask.FromResult(!marker.IsDisposed);
    }

    /// <summary>Settings of <see cref="EffectsAction"/>: each set effect is recorded <see cref="Repeat"/> times.</summary>
    public sealed class EffectsProperties : IRuleActionProperties
    {
        public Guid? Pin { get; set; }

        public int Position { get; set; } = 1;

        public Guid? Hide { get; set; }

        public string? BoostField { get; set; }

        public string? BoostValue { get; set; }

        public int Strength { get; set; }

        public string? FilterField { get; set; }

        public string? FilterValue { get; set; }

        public int Repeat { get; set; } = 1;
    }

    /// <summary>Records the effects its settings name.</summary>
    public sealed class EffectsAction : RuleAction<EffectsProperties>
    {
        public override ValueTask Apply(EffectsProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken)
        {
            for (int i = 0; i < properties.Repeat; i++)
            {
                if (properties.Pin is { } pin)
                {
                    actions.Pin(pin, properties.Position);
                }

                if (properties.Hide is { } hide)
                {
                    actions.Hide(hide);
                }

                if (properties.BoostField is { } field)
                {
                    actions.Boost(field, properties.BoostValue!, properties.Strength);
                }

                if (properties.FilterField is { } filter)
                {
                    actions.Filter(filter, properties.FilterValue!);
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
