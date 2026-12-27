using System.Globalization;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Publish dates on servers outside UTC; the zone is passed in, so the tests mean the same on a machine in any zone.</summary>
public sealed class RuleDateTests
{
    /// <summary>A server time zone with a fixed offset.</summary>
    /// <param name="offsetHours">Hours ahead of UTC; negative is behind.</param>
    internal static TimeZoneInfo Zone(int offsetHours) =>
        TimeZoneInfo.CreateCustomTimeZone($"test{offsetHours}", TimeSpan.FromHours(offsetHours), null, null);

    // Bug: the conversion to and from the server-local column throws for a time the clock skips or repeats, or past the last date there is,
    // and no item of the index loads; or a stored date moves with every read.
    [Theory]
    [InlineData("2026-03-08T07:30:00")]
    [InlineData("2026-11-01T06:30:00")]
    [InlineData("9999-12-31T23:59:59.9999999")]
    public void PublishDates_RoundTripThroughServerTime_AcrossDaylightSavingAndTheLastDate(string utc)
    {
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var instant = DateTime.Parse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        var stored = ServerTime.FromUtc(instant, newYork);

        Assert.Equal(instant, ServerTime.ToUtc(stored, newYork));
    }
}
