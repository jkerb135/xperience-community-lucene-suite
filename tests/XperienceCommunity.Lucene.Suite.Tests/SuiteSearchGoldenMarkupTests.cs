namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// Golden markup of the search box, hits, pagination and related items: the exact bytes sites style and override, with search IDs replaced by <c>id</c>. A change
/// here is a markup change for every site.
/// </summary>
public sealed partial class SuiteSearchComponentsTests
{
    /// <summary>The typed query of the box goldens: surrounding spaces and markup, which the box trims and encodes.</summary>
    private static readonly string BoxQuery = "?q=" + Uri.EscapeDataString("  <b>Oak</b> Chisel ");

    private const string GoldenInterpretation =
        """
        <p class="lucene-suite-interpretation">
            Showing price: 10&#x2013;25; sort: Price, low to high for “&lt;script&gt;alert(1)&lt;/script&gt; mallet”
            <a href="?q=%3Cscript%3Ealert(1)%3C%2Fscript%3E%20mallet%20under%2025%20dollars%20please&amp;nl=off" rel="nofollow">Search the words instead</a>
        </p>
        """;

    private const string GoldenSuggestBox =
        """
        <form class="lucene-suite-search-box" role="search" method="get" action="/search" data-lucene-suite-suggest="/lucenesuite/suggest" data-lucene-suite-index="components-test" data-lucene-suite-min-length="2" lang="en-US" data-lucene-suite-strings="{&quot;Suggestions.Available&quot;:{&quot;one&quot;:&quot;{count} suggestion available&quot;,&quot;other&quot;:&quot;{count} suggestions available&quot;},&quot;Autocomplete.Suggestions&quot;:&quot;Suggested searches&quot;,&quot;Autocomplete.Results&quot;:&quot;Results&quot;,&quot;Autocomplete.DidYouMeanLabel&quot;:&quot;Did you mean&quot;,&quot;Autocomplete.Recent&quot;:&quot;Recent searches&quot;,&quot;Autocomplete.RecentCleared&quot;:&quot;Recent searches cleared&quot;,&quot;DidYouMean&quot;:&quot;Did you mean {suggestion}?&quot;}">
            <fieldset class="lucene-suite-search-box__fields">
                <div class="lucene-suite-suggest">
                <label class="lucene-suite-search-box__label">
                    <span class="lucene-suite-search-box__label-text">Search</span>
                    <input class="lucene-suite-search-box__input" id="lucene-suite-q-1" type="search" name="q" value="&lt;b&gt;Oak&lt;/b&gt; Chisel" placeholder="Find tools" maxlength="256" autocomplete="off" />
                </label>
                <ul class="lucene-suite-suggest__list" id="lucene-suite-q-1-listbox" role="listbox" aria-label="Suggestions" hidden></ul>
                </div>
                <div class="lucene-suite-suggest__status" id="lucene-suite-q-1-status" role="status" aria-live="polite" aria-atomic="true"></div>
                <button class="lucene-suite-search-box__submit" type="submit">Search</button>
            </fieldset>
        </form>
        <link rel="stylesheet" href="/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.css" />
        <script type="module" src="/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js"></script>
        """;

    private const string GoldenPlainBox =
        """
        <form class="lucene-suite-search-box" role="search" method="get" action="/search" lang="en-US" data-lucene-suite-strings="{&quot;Suggestions.Available&quot;:{&quot;one&quot;:&quot;{count} suggestion available&quot;,&quot;other&quot;:&quot;{count} suggestions available&quot;},&quot;Autocomplete.Suggestions&quot;:&quot;Suggested searches&quot;,&quot;Autocomplete.Results&quot;:&quot;Results&quot;,&quot;Autocomplete.DidYouMeanLabel&quot;:&quot;Did you mean&quot;,&quot;Autocomplete.Recent&quot;:&quot;Recent searches&quot;,&quot;Autocomplete.RecentCleared&quot;:&quot;Recent searches cleared&quot;,&quot;DidYouMean&quot;:&quot;Did you mean {suggestion}?&quot;}">
            <fieldset class="lucene-suite-search-box__fields">
                <label class="lucene-suite-search-box__label">
                    <span class="lucene-suite-search-box__label-text">Search</span>
                    <input class="lucene-suite-search-box__input" type="search" name="q" value="&lt;b&gt;Oak&lt;/b&gt; Chisel" placeholder="Find tools" maxlength="256" autocomplete="off" />
                </label>
                <button class="lucene-suite-search-box__submit" type="submit">Search</button>
            </fieldset>
        </form>
        """;

    private const string GoldenPreviewBox =
        """
        <form class="lucene-suite-search-box" role="search" method="get" action="/search" lang="en-US" data-lucene-suite-strings="{&quot;Suggestions.Available&quot;:{&quot;one&quot;:&quot;{count} suggestion available&quot;,&quot;other&quot;:&quot;{count} suggestions available&quot;},&quot;Autocomplete.Suggestions&quot;:&quot;Suggested searches&quot;,&quot;Autocomplete.Results&quot;:&quot;Results&quot;,&quot;Autocomplete.DidYouMeanLabel&quot;:&quot;Did you mean&quot;,&quot;Autocomplete.Recent&quot;:&quot;Recent searches&quot;,&quot;Autocomplete.RecentCleared&quot;:&quot;Recent searches cleared&quot;,&quot;DidYouMean&quot;:&quot;Did you mean {suggestion}?&quot;}">
            <fieldset class="lucene-suite-search-box__fields" disabled="disabled">
                <label class="lucene-suite-search-box__label">
                    <span class="lucene-suite-search-box__label-text">Search</span>
                    <input class="lucene-suite-search-box__input" type="search" name="q" value="&lt;b&gt;Oak&lt;/b&gt; Chisel" placeholder="Find tools" maxlength="256" autocomplete="off" />
                </label>
                <button class="lucene-suite-search-box__submit" type="submit">Search</button>
            </fieldset>
        </form>
        """;

    private const string GoldenTrackedHits =
        """
        <section class="lucene-suite-results" aria-label="Search results">
                    <ol class="lucene-suite-results__list" start="1" data-lucene-suite-results data-lucene-suite-events="/lucenesuite/events" data-lucene-suite-search="id" data-lucene-suite-sequence="1" data-lucene-suite-query="">
                        <li class="lucene-suite-results__item">
                            <a class="test-card">Mallet</a> <span class="test-price">10.0</span>

                        </li>
                        <li class="lucene-suite-results__item">
                                <a class="lucene-suite-results__title" href="/journal/sharpening?sr=id.1.2" data-lucene-suite-item="id" data-lucene-suite-position="2" data-lucene-suite-title="Sharpening guide">Sharpening guide</a>
            <p class="lucene-suite-results__summary">Notes &amp; tips</p>

                        </li>
                        <li class="lucene-suite-results__item">
                            <a class="test-card" href="/shop/oak-chisel?sr=id.1.3" data-lucene-suite-item="id" data-lucene-suite-position="3" data-lucene-suite-title="Oak chisel">Oak chisel</a> <span class="test-price">30.0</span>

                        </li>
                        <li class="lucene-suite-results__item">
                                <span class="lucene-suite-results__title">Finishing oils</span>

                        </li>
                        <li class="lucene-suite-results__item">
                            <a class="test-card" href="https://external.example/gouge">Gouge</a> <span class="test-price">50.0</span>

                        </li>
        </ol>    </section>
                <script type="module" src="/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-results.js"></script>
        """;

    private const string GoldenPreviewHits =
        """
        <section class="lucene-suite-results" aria-label="Search results">
                    <ol class="lucene-suite-results__list" start="1">
                        <li class="lucene-suite-results__item">
                            <a class="test-card">Mallet</a> <span class="test-price">10.0</span>

                        </li>
                        <li class="lucene-suite-results__item">
                                <a class="lucene-suite-results__title" href="/journal/sharpening">Sharpening guide</a>
            <p class="lucene-suite-results__summary">Notes &amp; tips</p>

                        </li>
                        <li class="lucene-suite-results__item">
                            <a class="test-card" href="/shop/oak-chisel">Oak chisel</a> <span class="test-price">30.0</span>

                        </li>
                        <li class="lucene-suite-results__item">
                                <span class="lucene-suite-results__title">Finishing oils</span>

                        </li>
                        <li class="lucene-suite-results__item">
                            <a class="test-card" href="https://external.example/gouge">Gouge</a> <span class="test-price">50.0</span>

                        </li>
        </ol>    </section>
        """;

    private const string GoldenRelated =
        """
        <section class="lucene-suite-related">
            <h2 class="lucene-suite-related__heading">Related tools</h2>
            <ul class="lucene-suite-related__list">
                    <li class="lucene-suite-related__item">
                            <a class="lucene-suite-results__title" href="/journal/chisel-guide">Chisel guide</a>
            <p class="lucene-suite-results__summary">Notes &amp; tips</p>

                    </li>
                    <li class="lucene-suite-related__item">
                        <a class="test-card" href="/shop/oak-mallet">Oak mallet</a> <span class="test-price">10.0</span>

                    </li>
            </ul>
        </section>
        """;

    private const string GoldenNoHits =
        """
        <section class="lucene-suite-results" aria-label="Search results">
                    <p class="lucene-suite-results__status">0 results for “&lt;b&gt;zqx&lt;/b&gt;”</p>
            </section>
        """;

    private const string GoldenTrackedPagination =
        """
        <nav class="lucene-suite-pagination" aria-label="Search results pages">
            <ul class="lucene-suite-pagination__list">
                    <li><a class="lucene-suite-pagination__previous" href="?price=..1000&amp;sort=price&amp;page=2&amp;sid=id&amp;seq=2" rel="prev nofollow">Previous</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;sid=id&amp;seq=2" rel="nofollow">1</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=2&amp;sid=id&amp;seq=2" rel="nofollow">2</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=3&amp;sid=id&amp;seq=2" rel="nofollow" aria-current="page">3</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=4&amp;sid=id&amp;seq=2" rel="nofollow">4</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=5&amp;sid=id&amp;seq=2" rel="nofollow">5</a></li>
                    <li><a class="lucene-suite-pagination__next" href="?price=..1000&amp;sort=price&amp;page=4&amp;sid=id&amp;seq=2" rel="next nofollow">Next</a></li>
            </ul>
        </nav>
        """;

    private const string GoldenPreviewPagination =
        """
        <nav class="lucene-suite-pagination" aria-label="Search results pages">
            <ul class="lucene-suite-pagination__list">
                    <li><a class="lucene-suite-pagination__previous" href="?price=..1000&amp;sort=price&amp;page=2" rel="prev nofollow">Previous</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price" rel="nofollow">1</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=2" rel="nofollow">2</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=3" rel="nofollow" aria-current="page">3</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=4" rel="nofollow">4</a></li>
                    <li><a class="lucene-suite-pagination__page" href="?price=..1000&amp;sort=price&amp;page=5" rel="nofollow">5</a></li>
                    <li><a class="lucene-suite-pagination__next" href="?price=..1000&amp;sort=price&amp;page=4" rel="next nofollow">Next</a></li>
            </ul>
        </nav>
        """;

    [Theory]
    [InlineData("&part=box&helper=tag", "/test/components", "/search")]
    [InlineData("&part=box&helper=html", "/test/components", "/search")]
    [InlineData("", "/test/widget/box/Store/page", "/search-results")]
    public async Task SearchBox_WithSuggestions_IsTheGoldenMarkup(string query, string path, string action)
    {
        await using var host = await Start(o => o.SuggestionIndexes = [Index]);

        string box = Region(await Get(host, BoxQuery + query, path: path), "box");

        Assert.Equal(Golden(GoldenSuggestBox).Replace("action=\"/search\"", $"action=\"{action}\"", StringComparison.Ordinal), box);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchBox_WithoutSuggestions_OrInPreview_IsTheGoldenMarkup(bool preview)
    {
        await using var host = await Start();

        string box = Region(await Get(host, BoxQuery + "&part=box", preview), "box");

        Assert.Equal(Golden(preview ? GoldenPreviewBox : GoldenPlainBox), box);
    }

    [Theory]
    [InlineData("tag", false)]
    [InlineData("html", false)]
    [InlineData("tag", true)]
    public async Task Hits_AreTheGoldenMarkup_TrackedAndInPreview(string helper, bool preview)
    {
        await using var host = await Start();

        string hits = Region(await Get(host, $"{All}&part=hits&helper={helper}", preview), "hits");

        Assert.Equal(Golden(preview ? GoldenPreviewHits : GoldenTrackedHits), Ids().Replace(hits, "id"));
    }

    [Fact]
    public async Task HitsWithoutResults_AreTheGoldenMarkup()
    {
        await using var host = await Start();

        string hits = Region(await Get(host, "?q=" + Uri.EscapeDataString("  <b>zqx</b> ") + "&part=hits"), "hits");

        Assert.Equal(Golden(GoldenNoHits), hits);
    }

    [Theory]
    [InlineData("tag", false)]
    [InlineData("html", false)]
    [InlineData("tag", true)]
    public async Task Pagination_IsTheGoldenMarkup_TrackedAndInPreview(string helper, bool preview)
    {
        await using var host = await Start(o => o.PageSize = 1);

        string pagination = Region(await Get(host, $"{All}&page=3&part=pagination&helper={helper}", preview), "pagination");

        Assert.Equal(Golden(preview ? GoldenPreviewPagination : GoldenTrackedPagination), Ids().Replace(pagination, "id"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("&widget=1&heading=Related%20tools")]
    public async Task Related_IsTheGoldenMarkup_Untracked(string kind)
    {
        await using var host = await Start(searcher: RelatedSearcher.Value);

        string related = Region(await Get(host, $"?item={Chisel}&count=2{kind}", path: RelatedPage), "related");

        Assert.Equal(Golden(GoldenRelated), related);
    }

    // The chat client keeps the visitor's markup word as the text: it must be encoded, and the link searches the sentence as typed.
    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task Interpretation_IsTheGoldenMarkup_WithTheTextEncoded(string helper)
    {
        await using var host = await StartInterpreting(new FakeChat(_ => """{"filters":{"price":["10..25"],"sort":["price"]},"text":"<script>alert(1)</script> mallet"}"""));

        string notice = Region(await Get(host, $"{InterpretedQuery}&part=interpretation&helper={helper}"), "interpretation");

        Assert.Equal(Golden(GoldenInterpretation), notice);
    }

    /// <summary>A golden with LF line endings, whatever the checkout wrote.</summary>
    private static string Golden(string golden) => golden.ReplaceLineEndings("\n");
}
