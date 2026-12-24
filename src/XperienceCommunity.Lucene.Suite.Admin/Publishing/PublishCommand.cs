using System.Globalization;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Admin.Publishing;

/// <summary>What a publish command does to an item.</summary>
internal enum PublishAction
{
    /// <summary>Live now; a scheduled item keeps its unpublish date.</summary>
    Publish,

    /// <summary>Live from a date (now when it has passed), optionally until a later one.</summary>
    Schedule,

    /// <summary>A scheduled item back to a draft.</summary>
    CancelSchedule,

    /// <summary>A live item out of effect now.</summary>
    Unpublish,

    /// <summary>A live item's unpublish date set, or cleared to keep it live.</summary>
    ScheduleUnpublish,
}

/// <summary>Arguments of the edit pages' Publish command.</summary>
public sealed class PublishArguments
{
    /// <summary>Publish, Schedule, CancelSchedule, Unpublish or ScheduleUnpublish.</summary>
    public string? Action { get; set; }

    /// <summary>The item's version when the page loaded it; a mismatch means someone else changed it.</summary>
    public string? Version { get; set; }

    /// <summary>Schedule's publish date, as an ISO 8601 instant.</summary>
    public string? FromUtc { get; set; }

    /// <summary>The unpublish date of Schedule and ScheduleUnpublish, as an ISO 8601 instant; empty for none.</summary>
    public string? UntilUtc { get; set; }
}

/// <summary>A refused Publish command; a success reloads the page instead.</summary>
public sealed class PublishCommandResult
{
    /// <summary>Why nothing changed.</summary>
    public string? Alert { get; init; }

    /// <summary>Whether the alert offers Reload: the item changed since the page loaded it.</summary>
    public bool Reload { get; init; }
}

/// <summary>The outcome of a Publish command: the success message, or the refusal the status bar shows.</summary>
/// <param name="Message">The success message; null when refused.</param>
/// <param name="Refused">The refusal; null on success.</param>
internal sealed record PublishOutcome(string? Message, PublishCommandResult? Refused);

/// <summary>Runs the edit pages' Publish command: checks the version, moves the item's publication and saves it.</summary>
internal static class PublishCommand
{
    /// <summary>The version token of an item: its LastModified in the round-trip format.</summary>
    /// <param name="lastModified">The item's LastModified.</param>
    public static string VersionOf(DateTime lastModified) => lastModified.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Applies the command to a stored item and saves it.</summary>
    /// <param name="item">The item; null when it was deleted or belongs to another index.</param>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="nowUtc">The moment of the change.</param>
    /// <param name="save">Saves the item; called only when its publication changed.</param>
    /// <returns>The success message, or why nothing changed.</returns>
    public static PublishOutcome Run(IPublishable? item, PublishArguments arguments, DateTime nowUtc, Action save)
    {
        if (item is null)
        {
            return Refuse("lucenesuite.admin.publish.error.missing", reload: false);
        }

        if (arguments.Version != VersionOf(item.LastModified))
        {
            return Refuse("lucenesuite.admin.publish.error.changed", reload: true);
        }

        if (!Enum.TryParse<PublishAction>(arguments.Action, ignoreCase: false, out var action) || !Enum.IsDefined(action))
        {
            return Refuse("lucenesuite.admin.publish.error.action", reload: false);
        }

        var (next, error) = Apply(item.Publication(), action, ParseUtc(arguments.FromUtc), ParseUtc(arguments.UntilUtc), nowUtc);
        if (next is not { } publication)
        {
            // A wrong state means the page shows an old status, so Reload is what fixes it.
            return Refuse(error!, reload: error == WrongState);
        }

        item.SetPublication(publication);
        save();
        return new PublishOutcome(LuceneSuiteAdminResources.Get(action switch
        {
            PublishAction.Publish => "lucenesuite.admin.publish.done.publish",
            PublishAction.Schedule => "lucenesuite.admin.publish.done.schedule",
            PublishAction.CancelSchedule => "lucenesuite.admin.publish.done.cancelschedule",
            PublishAction.Unpublish => "lucenesuite.admin.publish.done.unpublish",
            _ => "lucenesuite.admin.publish.done.scheduleunpublish",
        }), null);
    }

    /// <summary>Key of the refusal of an action the item's status doesn't offer.</summary>
    internal const string WrongState = "lucenesuite.admin.publish.error.wrongstate";

    /// <summary>The publication an action leaves, or why it is refused.</summary>
    /// <param name="current">The item's publication.</param>
    /// <param name="action">The action.</param>
    /// <param name="fromUtc">Schedule's publish date.</param>
    /// <param name="untilUtc">The unpublish date of Schedule and ScheduleUnpublish; null for none.</param>
    /// <param name="nowUtc">The moment of the change.</param>
    /// <returns>The new publication, or the resource key of the refusal.</returns>
    internal static (Publication? Next, string? Error) Apply(Publication current, PublishAction action, DateTime? fromUtc, DateTime? untilUtc, DateTime nowUtc)
    {
        var status = current.StatusAt(nowUtc);
        bool notLive = status is PublishStatus.Draft or PublishStatus.Unpublished or PublishStatus.Scheduled;
        switch (action)
        {
            case PublishAction.Publish when notLive:
                return (new Publication(nowUtc, status == PublishStatus.Scheduled ? current.UntilUtc : null), null);
            case PublishAction.Schedule when notLive:
                if (fromUtc is not { } from)
                {
                    return (null, "lucenesuite.admin.publish.error.fromrequired");
                }

                // A publish date that has just passed (the dialog was open a while) publishes now.
                var start = from < nowUtc ? nowUtc : from;
                return Until(untilUtc, start, nowUtc) is { } refusal ? (null, refusal) : (new Publication(start, untilUtc), null);
            case PublishAction.CancelSchedule when status == PublishStatus.Scheduled:
                return (Publication.Draft, null);
            case PublishAction.Unpublish when status == PublishStatus.Published:
                return (current with { UntilUtc = nowUtc }, null);
            case PublishAction.ScheduleUnpublish when status == PublishStatus.Published:
                return Until(untilUtc, current.FromUtc!.Value, nowUtc) is { } error ? (null, error) : (current with { UntilUtc = untilUtc }, null);
            default:
                return (null, WrongState);
        }
    }

    /// <summary>Why an unpublish date can't be set, or null.</summary>
    /// <param name="untilUtc">The unpublish date; null for none, which is always allowed.</param>
    /// <param name="fromUtc">The publish date it must follow.</param>
    /// <param name="nowUtc">The moment of the change.</param>
    private static string? Until(DateTime? untilUtc, DateTime fromUtc, DateTime nowUtc) =>
        untilUtc <= nowUtc ? "lucenesuite.admin.publish.error.untilpast"
        : untilUtc <= fromUtc ? "lucenesuite.admin.publish.error.untilafterfrom"
        : null;

    /// <summary>A command date as a UTC instant.</summary>
    /// <param name="value">ISO 8601 instant; one without an offset is read as UTC.</param>
    /// <returns>The instant, or null for an empty or unreadable value.</returns>
    private static DateTime? ParseUtc(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
            : null;

    /// <summary>A refusal with the text of a resource key.</summary>
    /// <param name="key">The resource key.</param>
    /// <param name="reload">Whether the alert offers Reload.</param>
    private static PublishOutcome Refuse(string key, bool reload) =>
        new(null, new PublishCommandResult { Alert = LuceneSuiteAdminResources.Get(key), Reload = reload });
}
