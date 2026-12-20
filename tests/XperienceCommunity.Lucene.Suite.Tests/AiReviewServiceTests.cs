using System.Text.Json;
using System.Text.RegularExpressions;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Chat;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed partial class AiReviewServiceTests
{
    private const string Index = "ai-review-test";

    // Bug: a kind outside the list, a query that was never sent, or a second answer for one query reaches the report, or rows lose the reports' order.
    [Fact]
    public async Task Triage_KeepsSentQueriesWithAKnownKind_InTheReportsOrder()
    {
        var chat = new FakeChat(_ => """
            {"queries": [
              {"query": "walnut blnk", "kind": "typo", "suggestion": "  walnut blank  "},
              {"query": "bowl gouge", "kind": "missing_content", "suggestion": "bowl gouges"},
              {"query": "never sent", "kind": "typo", "suggestion": "x"},
              {"query": "lathe", "kind": "spam"},
              {"query": "walnut blnk", "kind": "out_of_scope"},
              {"query": "pizza", "kind": "out_of_scope"}
            ]}
            """);

        var rows = await AiReviewService.TriageAsync(chat, [new("bowl gouge", 9), new("walnut blnk", 4), new("lathe", 3), new("pizza", 2)], 50, default);

        Assert.Equal(
            [new AiTriageRow("bowl gouge", 9, AiTriageKind.MissingContent, "bowl gouges"), new AiTriageRow("walnut blnk", 4, AiTriageKind.Typo, "walnut blank"),
                new AiTriageRow("pizza", 2, AiTriageKind.OutOfScope, null)],
            rows);
    }

    // Bug: a model that writes "null" or "None" instead of leaving a value out shows "null" as a suggestion, or loses a two-way synonym
    // because it gave the placeholder as its input.
    [Fact]
    public async Task PlaceholderWords_AreNoSuggestionAndNoInput()
    {
        var triage = new FakeChat(_ => """
            {"queries": [
              {"query": "parking", "kind": "out_of_scope", "suggestion": "null"},
              {"query": "tea", "kind": "out_of_scope", "suggestion": " None "},
              {"query": "blnk", "kind": "typo", "suggestion": "  "},
              {"query": "nul", "kind": "typo", "suggestion": "nullable"}
            ]}
            """);
        var synonyms = new FakeChat(_ => """{"synonyms": [{"kind": "twoWay", "input": "NULL", "terms": ["gouge", "chisel"], "fixes": ["bowl gouge"]}]}""");

        var rows = await AiReviewService.TriageAsync(triage, [new("parking", 4), new("tea", 3), new("blnk", 2), new("nul", 1)], 50, default);
        var proposals = await AiReviewService.ProposeSynonymsAsync(synonyms, Index, [new("bowl gouge", 9)], [], [], 50, 5, default);

        Assert.Equal([null, null, null, "nullable"], rows.Select(row => row.Suggestion));
        Assert.Equal(["gouge", "chisel"], Assert.Single(proposals).Terms);
    }

    // Bug: a proposal the synonym editor would refuse, one the index already has, one fixing no sent search, or a repeat is shown, or the
    // searches it would fix are lost.
    [Fact]
    public async Task SynonymProposals_KeepOnlyValidNewOnesWithTheSearchesTheyFix()
    {
        string tooMany = JsonSerializer.Serialize(Enumerable.Range(0, 21).Select(i => $"term{i}"));
        string tooLong = JsonSerializer.Serialize(new[] { "gouge", new string('g', 101) });
        var chat = new FakeChat(_ => $$"""
            {"synonyms": [
              {"kind": "twoWay", "input": null, "terms": ["gouge", "chisel"], "fixes": ["bowl gouge", "chisel set", "never sent"]},
              {"kind": "twoWay", "input": null, "terms": {{tooMany}}, "fixes": ["bowl gouge"]},
              {"kind": "twoWay", "input": null, "terms": {{tooLong}}, "fixes": ["bowl gouge"]},
              {"kind": "twoWay", "input": null, "terms": ["Blank", "turning blank"], "fixes": ["chisel set"]},
              {"kind": "oneWay", "input": "tool", "terms": ["lathe"], "fixes": ["never sent"]},
              {"kind": "sideways", "input": null, "terms": ["a", "b"], "fixes": ["bowl gouge"]},
              {"kind": "twoWay", "input": null, "terms": ["Chisel", "gouge"], "fixes": ["chisel set"]},
              {"kind": "oneWay", "input": "Wood", "terms": ["walnut", "maple"], "fixes": ["chisel set"]}
            ]}
            """);
        SynonymDefinition existing = new(1, Index, SynonymKind.TwoWay, null, ["turning blank", "blank"]);

        var proposals = await AiReviewService.ProposeSynonymsAsync(chat, Index, [new("bowl gouge", 9), new("chisel set", 4)], [existing], ["gouge", "lathe"], 50, 5, default);

        Assert.Collection(proposals,
            proposal =>
            {
                Assert.Equal((SynonymSerializer.TwoWay, (string?)null), (proposal.Kind, proposal.Input));
                Assert.Equal(["gouge", "chisel"], proposal.Terms);
                Assert.Equal(["bowl gouge", "chisel set"], proposal.Fixes);
                Assert.Equal(13, proposal.Searches);
            },
            proposal =>
            {
                Assert.Equal(SynonymSerializer.OneWay, proposal.Kind);
                Assert.Equal(["walnut", "maple"], proposal.Terms);
                Assert.Equal(["chisel set"], proposal.Fixes);
            });
        string sent = chat.Calls.Single()[1].Text;
        Assert.Contains("turning blank", sent, StringComparison.Ordinal);
        Assert.Contains("lathe", sent, StringComparison.Ordinal);
    }

    // Bug: a proposal joining more terms than the review allows (a large set of unrelated searches) is shown, or one at the limit is dropped.
    [Theory]
    [InlineData(3, 1)]
    [InlineData(2, 0)]
    public async Task SynonymProposals_OverTheTermLimit_AreDropped(int maxTerms, int kept)
    {
        var chat = new FakeChat(_ => """{"synonyms": [{"kind": "twoWay", "input": null, "terms": ["gouge", "chisel", "parting tool"], "fixes": ["bowl gouge"]}]}""");

        var proposals = await AiReviewService.ProposeSynonymsAsync(chat, Index, [new("bowl gouge", 9)], [], [], 50, maxTerms, default);

        Assert.Equal(kept, proposals.Count);
        Assert.Contains($"At most {maxTerms} terms", chat.Calls.Single()[0].Text, StringComparison.Ordinal);
    }

    // Bug: a suggestion that was never sent, or one with a reason outside the list, is offered for blocking, or a blocked candidate is sent again.
    [Fact]
    public async Task Screening_FlagsOnlySentCandidates_WithAKnownReason_AndSkipsBlockedOnes()
    {
        var chat = new FakeChat(_ => """
            {"flagged": [
              {"suggestion": "john smith address", "reason": "personal_data"},
              {"suggestion": "rude words", "reason": "offensive"},
              {"suggestion": "bowl", "reason": "boring"},
              {"suggestion": "made up", "reason": "offensive"}
            ]}
            """);
        var lists = new SuggestionLists(
            [new("bowl", "bowl", 50), new("rude words", "rude words", 3), new("john smith address", "john smith address", 9), new("blocked one", "blocked one", 80)],
            [new SuggestionBlock("blocked one", false)]);

        var outcome = await Service(chat, lists: lists).ScreenSuggestionsAsync(Index, null, default);

        Assert.Equal(AiReviewStatus.Done, outcome.Status);
        Assert.Equal([new AiFlaggedSuggestion("john smith address", 9, AiFlagReason.PersonalData), new AiFlaggedSuggestion("rude words", 3, AiFlagReason.Offensive)], outcome.Rows);
        Assert.DoesNotContain("blocked one", chat.Calls.Single()[1].Text, StringComparison.Ordinal);
    }

    // Bug: an email, phone number or order number leaves the site, or a review sends more items than ReviewMaxItems.
    [Fact]
    public async Task SentText_IsMasked_AndCappedAtTheMaximum()
    {
        var chat = new FakeChat(_ => """{"queries": []}""");

        await AiReviewService.TriageAsync(chat,
            [new("mail jane.doe@example.com", 5), new("call +1 555 010 9999", 4), new("order 1234567", 3), new("fourth", 2)], 3, default);

        string sent = string.Join('\n', chat.Calls.Single().Select(message => message.Text));
        Assert.DoesNotMatch(Personal(), sent);
        var searches = JsonDocument.Parse(chat.Calls.Single()[1].Text).RootElement.GetProperty("searches");
        Assert.Equal(["mail {email}", "call {number}", "order {number}"], searches.EnumerateArray().Select(search => search.GetProperty("query").GetString()));
    }

    // Bug: the review runs although the index has it off or no chat client is registered (the button only hides it).
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Review_IsRefused_WhenOffOrWithoutAChatClient(bool on, bool registered)
    {
        var chat = new FakeChat(_ => """{"flagged": []}""");
        var service = Service(registered ? chat : null, on, new SuggestionLists([new("bowl", "bowl", 5)], []));

        var outcome = await service.ScreenSuggestionsAsync(Index, null, default);

        Assert.Equal((AiReviewStatus.Off, 0), (outcome.Status, outcome.Rows.Count));
        Assert.False(service.IsAvailable(Index));
        Assert.Empty(chat.Calls);
    }

    // Bug: a failing, silent or garbled chat service throws out of the review instead of reporting that it did not answer.
    [Theory]
    [InlineData("throw")]
    [InlineData("hang")]
    [InlineData("not json")]
    public async Task Review_ReportsAFailure_WhenTheChatServiceFailsTimesOutOrAnswersGarbage(string behavior)
    {
        var chat = new FakeChat(_ => behavior switch
        {
            "throw" => throw new HttpRequestException("bowl"),
            "hang" => null,
            _ => "not json",
        });
        var options = new SuiteSearchOptions();
        options.Chat.ReviewTimeout = TimeSpan.FromMilliseconds(50);

        var outcome = await Service(chat, lists: new SuggestionLists([new("bowl", "bowl", 5)], []), options: options).ScreenSuggestionsAsync(Index, null, default);

        Assert.Equal((AiReviewStatus.Failed, 0), (outcome.Status, outcome.Rows.Count));
    }

    // Bug: the command runs a review the index has off (the button only hides it), reports a failing service with its details, or sends kinds
    // and reasons the panel cannot read.
    [Theory]
    [InlineData(false, "answer", "AI review is off for this index. Turn it on in Index settings.", false, "")]
    [InlineData(true, "throw", null, true, "")]
    [InlineData(true, "answer", null, false, "bowl:personalData")]
    [InlineData(true, "unknown kind", "Unknown review \"sideways\". Choose No-result searches, Synonym ideas or Suggestions to block.", false, "")]
    public async Task Command_RefusesWhenOff_FlagsFailures_AndMapsRows(bool on, string behavior, string? error, bool failed, string rows)
    {
        var chat = new FakeChat(_ => behavior == "throw" ? throw new HttpRequestException("secret detail") : """{"flagged": [{"suggestion": "bowl", "reason": "personal_data"}]}""");
        var service = Service(chat, on, new SuggestionLists([new("bowl", "bowl", 5)], []));

        var result = await XperienceCommunity.Lucene.Suite.Admin.UIPages.SearchReportsPage.BuildAiReview(service, null!, Index,
            new() { Kind = behavior == "unknown kind" ? "sideways" : "suggestions" }, default);

        Assert.Equal((error, failed), (result.Error, result.Failed));
        Assert.Equal(rows, string.Join(',', result.Suggestions.Select(row => $"{row.Suggestion}:{row.Reason}")));
        Assert.Equal(on && behavior != "unknown kind" ? 1 : 0, chat.Calls.Count);
    }

    // Bug: a draft for a result that was not sent, a grade outside 0 to 3, or a second grade for one result reaches the panel, or drafts lose
    // the results' order.
    [Fact]
    public async Task Drafts_KeepTheFirstInRangeGradeOfEachSentResult_InTheResultsOrder()
    {
        var chat = new FakeChat(_ => """
            {"grades": [
              {"result": 3, "grade": 0},
              {"result": 2, "grade": 3},
              {"result": 1, "grade": 4},
              {"result": 1, "grade": -1},
              {"result": 3, "grade": 2},
              {"result": 4, "grade": 1},
              {"result": 0, "grade": 1},
              {"result": "1", "grade": 1}
            ]}
            """);
        Guid[] items = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

        var drafts = await AiReviewService.DraftGradesAsync(chat, "lathe", [new(items[0], "Lathe", null), new(items[1], "Bowl lathe", null), new(items[2], "Chisel", null)], default);

        Assert.Equal([new AiDraftGrade(items[1], 3), new AiDraftGrade(items[2], 0)], drafts);
    }

    // Bug: an email or order number in the search leaves the site, or a long summary is sent whole.
    [Fact]
    public async Task Drafts_SendTheMaskedSearch_AndCapSummaries()
    {
        var chat = new FakeChat(_ => """{"grades": []}""");

        await AiReviewService.DraftGradesAsync(chat, "order 1234567 for jane.doe@example.com", [new(Guid.NewGuid(), "Orders", new string('s', 600))], default);

        var sent = JsonDocument.Parse(chat.Calls.Single()[1].Text).RootElement;
        Assert.Equal("order {number} for {email}", sent.GetProperty("search").GetString());
        Assert.Equal(AiReviewService.MaxSummaryLength, sent.GetProperty("results")[0].GetProperty("summary").GetString()!.Length);
    }

    // Bug: Draft with AI runs although the index has AI review off or no service is registered (the button only hides it), or a failing
    // service throws out of the command.
    [Theory]
    [InlineData(false, true, false, "AI review is off for this index. Turn it on in Index settings.", false, 0)]
    [InlineData(true, false, false, "AI review is off for this index. Turn it on in Index settings.", false, 0)]
    [InlineData(true, true, true, null, true, 0)]
    [InlineData(true, true, false, null, false, 1)]
    public async Task DraftCommand_IsRefusedWhenOff_AndFlagsAFailure(bool on, bool registered, bool fails, string? error, bool failed, int grades)
    {
        var chat = new FakeChat(_ => fails ? throw new HttpRequestException("secret detail") : """{"grades": [{"result": 1, "grade": 2}]}""");

        var result = await XperienceCommunity.Lucene.Suite.Admin.UIPages.RelevancePage.BuildDrafts(Service(registered ? chat : null, on), Index, "lathe",
            [new(Guid.NewGuid(), "Lathe", null)], default);

        Assert.Equal((error, failed, grades), (result.Error, result.Failed, result.Grades.Count));
        Assert.Equal(on && registered ? 1 : 0, chat.Calls.Count);
    }

    // Bug: a draft grades a result by another item's title or summary, or sends no summary although the index stores one.
    [Fact]
    public void DraftInputs_TakeTheTitleField_AndTheFirstStoredTextOfTheOtherSearchedFields()
    {
        Guid lathe = Guid.NewGuid(), chisel = Guid.NewGuid();
        IReadOnlyList<SuiteSearchHit> hits =
        [
            new(lathe, 1, new Dictionary<string, IReadOnlyList<string>> { ["Title"] = ["Lathe"], ["Body"] = ["A wood lathe."] }),
            new(chisel, 1, new Dictionary<string, IReadOnlyList<string>> { ["Title"] = ["Chisel"], ["Summary"] = [" "], ["Body"] = ["Sharp."] }),
            new(lathe, 1, new Dictionary<string, IReadOnlyList<string>> { ["Title"] = ["Other"], ["Summary"] = ["Later hit."] }),
        ];

        var inputs = XperienceCommunity.Lucene.Suite.Admin.UIPages.RelevancePage.DraftInputs(hits, ["Title", "Summary", "Body"]);

        Assert.Equal([new AiGradeInput(lathe, "Lathe", "A wood lathe."), new AiGradeInput(chisel, "Chisel", "Sharp.")], inputs);
    }

    // Bug: a word only restricted documents (or documents written without access in an index that has it) hold goes to the model, or numbers
    // and fragments crowd out the site's words.
    [Fact]
    public void PublicTerms_ComeOnlyFromPublicDocuments_MostFrequentFirst()
    {
        using var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48))))
        {
            void Add(string title, SuiteAccess? access)
            {
                var document = new Document { new TextField("Title", title, Field.Store.NO) };
                foreach (string token in access?.Tokens ?? [])
                {
                    document.Add(new StringField(SuiteAccess.FieldName, token, Field.Store.NO));
                }

                writer.AddDocument(document);
            }

            Add("lathe lathe maple 1234567 sku1234567 ab", SuiteAccess.Public);
            Add("lathe walnut", null);
            Add("maple", SuiteAccess.Public);
            Add("lathe", SuiteAccess.Public);
            for (int i = 0; i < 5; i++)
            {
                Add("merger lathe", SuiteAccess.Roles(["Board"]));
                Add("payroll", SuiteAccess.Members);
            }
        }

        using var reader = DirectoryReader.Open(directory);

        Assert.Equal(["lathe", "maple"], AiReviewService.PublicTerms(reader, Public(securedIndexed: true), ["Title"], 200));
        Assert.Equal(["lathe"], AiReviewService.PublicTerms(reader, Public(securedIndexed: true), ["Title"], 1));
    }

    // Bug: an index written without the access field while secured items are indexed sends the words of every document, secured ones included;
    // or one without secured items sends none.
    [Theory]
    [InlineData(true, new string[0])]
    [InlineData(false, new[] { "lathe", "payroll" })]
    public void PublicTerms_OfAnIndexWithoutTheAccessField_FailClosed_WhenSecuredItemsAreIndexed(bool securedIndexed, string[] expected)
    {
        using var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48))))
        {
            writer.AddDocument(new Document { new TextField("Title", "lathe lathe", Field.Store.NO) });
            writer.AddDocument(new Document { new TextField("Title", "lathe payroll", Field.Store.NO) });
        }

        using var reader = DirectoryReader.Open(directory);

        Assert.Equal(expected, AiReviewService.PublicTerms(reader, Public(securedIndexed), ["Title"], 200));
    }

    /// <summary>The access of a visitor who is not signed in, on a site that indexes secured items or not.</summary>
    private static SuiteVisitorAccess Public(bool securedIndexed) => SuiteVisitorAccess.Public("products", leavesSite: true, services: new ServiceCollection()
        .AddSiteAccess()
        .AddSingleton(Options.Create(new LuceneSearchOptions { IncludeSecuredItems = securedIndexed }))
        .BuildServiceProvider());

    /// <summary>A review service whose chat client, setting, suggestion lists and options the test chooses; reads no database.</summary>
    private static AiReviewService Service(IChatClient? chat, bool on = true, SuggestionLists? lists = null, SuiteSearchOptions? options = null)
    {
        options ??= new SuiteSearchOptions();
        var services = new ServiceCollection();
        if (chat is not null)
        {
            services.AddSingleton(chat);
        }

        var settings = EffectiveIndexSettings.Defaults(options, Index) with { AiReview = on };
        return new AiReviewService(services.BuildServiceProvider(), null!, null!, new FixedSuggestionLists(lists ?? SuggestionLists.Empty), null!, null!,
            new FixedIndexSettings(options, settings), Options.Create(options), TimeProvider.System, NullLogger<AiReviewService>.Instance);
    }

    // An email, a phone-number-like run or six digits in a row.
    [GeneratedRegex(@"@|\d{6,}|\d[\s\-]\d{3}[\s\-]\d")]
    private static partial Regex Personal();
}
