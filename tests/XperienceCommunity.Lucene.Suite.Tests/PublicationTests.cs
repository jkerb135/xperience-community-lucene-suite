namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class PublicationTests
{
    private static readonly DateTime Now = new(2026, 10, 12, 10, 0, 0, DateTimeKind.Utc);

    // Bug: an item goes live a tick late or stays live through its unpublish moment, or a draft with an old end date reads as unpublished.
    [Fact]
    public void Status_IsFromInclusive_UntilExclusive_AndDraftWithoutAPublishDate()
    {
        Assert.Equal(PublishStatus.Draft, Publication.Draft.StatusAt(Now));
        Assert.Equal(PublishStatus.Scheduled, new Publication(Now.AddTicks(1), null).StatusAt(Now));
        Assert.Equal(PublishStatus.Published, new Publication(Now, null).StatusAt(Now));
        Assert.Equal(PublishStatus.Published, new Publication(Now.AddDays(-1), Now.AddTicks(1)).StatusAt(Now));
        Assert.Equal(PublishStatus.Unpublished, new Publication(Now.AddDays(-1), Now).StatusAt(Now));
        Assert.Equal(PublishStatus.Published, Publication.Always.StatusAt(Now));
    }

    // Bug: a warm cache keeps serving the set it built first, so a scheduled item never goes live (or never ends) without a save.
    [Fact]
    public void PublishedSet_SwitchesAtEachDate_WithoutAReload()
    {
        var set = new PublishedSet<string, string[]>(
            [
                (new Publication(Now.AddHours(-1), null), "always"),
                (new Publication(Now.AddHours(1), Now.AddHours(2)), "window"),
                (Publication.Draft, "draft"),
            ],
            items => [.. items]);

        Assert.Equal(["always"], set.At(Now));
        Assert.Same(set.At(Now), set.At(Now.AddHours(1).AddTicks(-1)));
        Assert.Equal(["always", "window"], set.At(Now.AddHours(1)));
        Assert.Equal(["always"], set.At(Now.AddHours(2)));
    }
}
