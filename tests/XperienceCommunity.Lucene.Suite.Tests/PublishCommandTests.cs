using XperienceCommunity.Lucene.Suite.Admin.Publishing;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class PublishCommandTests
{
    private static readonly DateTime Now = new(2026, 10, 12, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Modified = new(2026, 10, 1, 8, 30, 15, 123, DateTimeKind.Utc);

    private static readonly Publication Live = new(Now.AddDays(-3), null);
    private static readonly Publication Scheduled = new(Now.AddDays(2), Now.AddDays(9));
    private static readonly Publication Ended = new(Now.AddDays(-3), Now.AddDays(-1));

    public static TheoryData<string, string, string?, string?, string> Allowed => new()
    {
        // From, action, publish date, unpublish date, expected "from|until" ("-" for none).
        { "draft", "Publish", null, null, "0|-" },
        { "ended", "Publish", null, null, "0|-" },
        { "scheduled", "Publish", null, null, "0|9" },
        { "draft", "Schedule", "2026-10-14T10:00:00Z", null, "2|-" },
        { "draft", "Schedule", "2026-10-14T10:00:00Z", "2026-10-20T10:00:00Z", "2|8" },
        { "scheduled", "Schedule", "2026-10-13T10:00:00Z", "", "1|-" },
        // The dialog stayed open past the chosen publish date: live from now.
        { "draft", "Schedule", "2026-10-12T09:00:00Z", null, "0|-" },
        { "scheduled", "CancelSchedule", null, null, "-|-" },
        { "live", "Unpublish", null, null, "-3|0" },
        { "live", "ScheduleUnpublish", null, "2026-10-15T10:00:00Z", "-3|3" },
        { "live", "ScheduleUnpublish", null, "", "-3|-" },
    };

    // Bug: an action leaves the wrong dates, restarts a scheduled item's end, or a stale publish date schedules an item in the past.
    [Theory]
    [MemberData(nameof(Allowed))]
    public void AllowedAction_MovesTheDates_AndSaves(string from, string action, string? fromUtc, string? untilUtc, string expected)
    {
        var item = new Item(Of(from));
        bool saved = false;

        var outcome = PublishCommand.Run(item, Arguments(action, fromUtc, untilUtc), Now, () => saved = true);

        Assert.Null(outcome.Refused);
        Assert.NotNull(outcome.Message);
        Assert.True(saved);
        Assert.Equal(expected, Describe(item.Publication()));
    }

    // Bug: an action the status doesn't offer, or invalid dates, change the item or are refused without saying how to recover.
    [Theory]
    [InlineData("live", "Publish", null, null, "lucenesuite.admin.publish.error.wrongstate", true)]
    [InlineData("draft", "Unpublish", null, null, "lucenesuite.admin.publish.error.wrongstate", true)]
    [InlineData("ended", "Unpublish", null, null, "lucenesuite.admin.publish.error.wrongstate", true)]
    [InlineData("scheduled", "Unpublish", null, null, "lucenesuite.admin.publish.error.wrongstate", true)]
    [InlineData("live", "CancelSchedule", null, null, "lucenesuite.admin.publish.error.wrongstate", true)]
    [InlineData("draft", "Schedule", null, null, "lucenesuite.admin.publish.error.fromrequired", false)]
    [InlineData("draft", "Schedule", "2026-10-14T10:00:00Z", "2026-10-14T10:00:00Z", "lucenesuite.admin.publish.error.untilafterfrom", false)]
    [InlineData("live", "ScheduleUnpublish", null, "2026-10-12T10:00:00Z", "lucenesuite.admin.publish.error.untilpast", false)]
    [InlineData("draft", "Delete", null, null, "lucenesuite.admin.publish.error.action", false)]
    [InlineData("draft", "publish", null, null, "lucenesuite.admin.publish.error.action", false)]
    [InlineData("draft", "7", null, null, "lucenesuite.admin.publish.error.action", false)]
    public void RefusedAction_ChangesNothing(string from, string action, string? fromUtc, string? untilUtc, string key, bool reload)
    {
        var item = new Item(Of(from));

        var outcome = PublishCommand.Run(item, Arguments(action, fromUtc, untilUtc), Now, () => Assert.Fail("Saved."));

        Assert.Equal((Text(key), reload), (outcome.Refused!.Alert, outcome.Refused.Reload));
        Assert.Equal(Of(from), item.Publication());
    }

    // Bug: a publish built on an old copy of the item overwrites someone else's change, or a deleted item fails with an exception.
    [Fact]
    public void StaleVersionOrMissingItem_IsRefused()
    {
        var item = new Item(Publication.Draft);
        var stale = Arguments("Publish", null, null) with { Version = PublishCommand.VersionOf(Modified.AddMilliseconds(1)) };

        var changed = PublishCommand.Run(item, stale, Now, () => Assert.Fail("Saved."));
        var missing = PublishCommand.Run(null, Arguments("Publish", null, null), Now, () => Assert.Fail("Saved."));

        Assert.Equal((Text("lucenesuite.admin.publish.error.changed"), true), (changed.Refused!.Alert, changed.Refused.Reload));
        Assert.Equal(Publication.Draft, item.Publication());
        Assert.Equal((Text("lucenesuite.admin.publish.error.missing"), false), (missing.Refused!.Alert, missing.Refused.Reload));
    }

    /// <summary>The sample publication a test row names.</summary>
    private static Publication Of(string name) => name switch
    {
        "live" => Live,
        "scheduled" => Scheduled,
        "ended" => Ended,
        _ => Publication.Draft,
    };

    /// <summary>The command's arguments with the current version.</summary>
    private static PublishArgumentsRecord Arguments(string action, string? fromUtc, string? untilUtc) =>
        new(action, PublishCommand.VersionOf(Modified), fromUtc, untilUtc);

    /// <summary>The dates as whole days from <see cref="Now"/>, "-" for none.</summary>
    private static string Describe(Publication publication) =>
        $"{Days(publication.FromUtc)}|{Days(publication.UntilUtc)}";

    private static string Days(DateTime? value) => value is { } date ? ((int)(date - Now).TotalDays).ToString(System.Globalization.CultureInfo.InvariantCulture) : "-";

    /// <summary>The English text of an admin resource key.</summary>
    private static string Text(string key) => Admin.Resources.LuceneSuiteAdminResources.Get(key);

    /// <summary>The command arguments as a record, so a test can change one value.</summary>
    private sealed record PublishArgumentsRecord(string Action, string? Version, string? FromUtc, string? UntilUtc)
    {
        public static implicit operator PublishArguments(PublishArgumentsRecord value) =>
            new() { Action = value.Action, Version = value.Version, FromUtc = value.FromUtc, UntilUtc = value.UntilUtc };
    }

    /// <summary>A stored item with a publication.</summary>
    private sealed class Item(Publication publication) : IPublishable
    {
        public DateTime? PublishedFromUtc { get; set; } = publication.FromUtc;

        public DateTime? PublishedUntilUtc { get; set; } = publication.UntilUtc;

        public DateTime LastModified => Modified;
    }
}
