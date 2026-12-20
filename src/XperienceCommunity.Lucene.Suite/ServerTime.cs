namespace XperienceCommunity.Lucene.Suite;

/// <summary>Converts between UTC and the dates Kentico stores in its own convention: the server's local time, without an offset.</summary>
internal static class ServerTime
{
    /// <summary>A stored or form date as a UTC instant.</summary>
    /// <param name="local">Server-local date, read by its digits whatever its kind; null stays null.</param>
    /// <param name="zone">The server's time zone; null is this machine's, the one Kentico uses.</param>
    /// <returns>The instant; an hour that daylight saving skips or repeats counts as standard time, and an instant past the last date is the last date.</returns>
    public static DateTime? ToUtc(DateTime? local, TimeZoneInfo? zone = null)
    {
        if (local is not { } date)
        {
            return null;
        }

        // TimeZoneInfo.ConvertTimeToUtc throws for a skipped hour; GetUtcOffset gives the standard offset, as Kentico's own conversion does.
        var offset = (zone ?? TimeZoneInfo.Local).GetUtcOffset(DateTime.SpecifyKind(date, DateTimeKind.Unspecified));
        return new DateTime(Math.Clamp(date.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
    }

    /// <summary>A date as UTC: one of the Local kind is converted, any other is taken as UTC.</summary>
    /// <param name="date">The date.</param>
    /// <returns>The date in UTC.</returns>
    public static DateTime AsUtc(DateTime date) => date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : date;

    /// <summary>A UTC instant as the date to store or show in a form.</summary>
    /// <param name="utc">UTC instant; a date of the Local kind is converted to UTC first; null stays null.</param>
    /// <param name="zone">The server's time zone; null is this machine's, the one Kentico uses.</param>
    public static DateTime? FromUtc(DateTime? utc, TimeZoneInfo? zone = null) =>
        utc is { } date
            ? DateTime.SpecifyKind(
                TimeZoneInfo.ConvertTimeFromUtc(AsUtc(date), zone ?? TimeZoneInfo.Local),
                DateTimeKind.Unspecified)
            : null;
}
