using System.Globalization;

using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Valid from and Valid until on servers outside UTC; the zone is passed in, so the tests mean the same on a machine in any zone.</summary>
public sealed class RuleDateTests
{
    /// <summary>A server five hours behind UTC, without daylight saving.</summary>
    internal static readonly TimeZoneInfo UtcMinus5 = Zone(-5);

    private static readonly StoredRule Unsaved = StoredRule.New with { DisplayName = "Sale", Actions = """{"userData":{}}""" };

    /// <summary>A server time zone with a fixed offset.</summary>
    /// <param name="offsetHours">Hours ahead of UTC; negative is behind.</param>
    internal static TimeZoneInfo Zone(int offsetHours) =>
        TimeZoneInfo.CreateCustomTimeZone($"test{offsetHours}", TimeSpan.FromHours(offsetHours), null, null);

    // Bug: the engine reads the server-local date as UTC, so the rule starts hours early or late.
    [Theory]
    [InlineData(-5, "2026-12-01T13:00:00")]
    [InlineData(2, "2026-12-01T06:00:00")]
    public void SavedRule_StartsAndEndsAtTheChosenLocalTimes(int offsetHours, string startUtc)
    {
        var start = Utc(startUtc);
        var model = RuleEditMapping.FromRule(Unsaved, Zone(offsetHours));
        model.ValidFrom = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local);
        model.ValidUntil = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Local);

        var rule = RuleEditMapping.Validate(model, Unsaved, "articles", KnownNames.Every, Zone(offsetHours)).Definition!;

        Assert.False(Fires(rule, start.AddMinutes(-1)));
        Assert.True(Fires(rule, start));
        Assert.False(Fires(rule, start.AddHours(1)));
    }

    // Bug: a date converted on load but not on save (or the reverse) moves by the offset with every save.
    [Fact]
    public void OpenAndSave_ShowsServerTime_AndKeepsBothDates()
    {
        var stored = Unsaved with { ValidFromUtc = Utc("2099-01-01T00:00:00"), ValidUntilUtc = Utc("2099-02-01T00:00:00") };

        var model = RuleEditMapping.FromRule(stored, UtcMinus5);
        var saved = Save(model, stored, UtcMinus5);

        Assert.Equal(new DateTime(2098, 12, 31, 19, 0, 0), model.ValidFrom);
        Assert.Equal((stored.ValidFromUtc, stored.ValidUntilUtc), (saved.ValidFromUtc, saved.ValidUntilUtc));
    }

    // Bug: the list or the status line still reads the form's date as UTC, so the two name different instants.
    [Theory]
    [InlineData(-5, "Scheduled", "2026-12-01 13:00")]
    [InlineData(2, "Active", "2026-12-01 06:00")]
    public void ListAndStatusLine_NameTheSameInstant(int offsetHours, string status, string listed)
    {
        var now = Utc("2026-12-01T10:00:00");
        var model = RuleEditMapping.FromRule(Unsaved, Zone(offsetHours));
        model.ValidFrom = new DateTime(2026, 12, 1, 8, 0, 0);

        var line = RuleStatusFormComponent.Describe(true, RuleStatusFormComponent.ParseUtc("2026-12-01T08:00:00", Zone(offsetHours)), null, now);
        var saved = Save(model, Unsaved, Zone(offsetHours));
        var row = new RuleListRow(1, saved.DisplayName, saved.Enabled, saved.Priority, saved.ValidFromUtc, saved.ValidUntilUtc, default);

        Assert.Equal((status, status), (RuleListing.Of(row, now).ToString(), line.Status));
        Assert.Equal(listed, RuleListing.Date(row.ValidFromUtc));
        Assert.Equal(status == "Scheduled" ? $"starts {listed} UTC" : "fires on matching searches", line.Detail);
    }

    // Bug: the conversion throws for a time the clock skips, or past the last date there is, and no rule of the index loads.
    [Theory]
    [InlineData("2026-03-08T02:30:00", "2026-03-08T07:30:00")]
    [InlineData("2026-11-01T01:30:00", "2026-11-01T06:30:00")]
    [InlineData("9999-12-31T23:59:59", "9999-12-31T23:59:59.9999999")]
    public void DaylightSavingAndLastDate_SaveAndEvaluate(string local, string expectedUtc)
    {
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var model = RuleEditMapping.FromRule(Unsaved, newYork);
        model.ValidUntil = DateTime.Parse(local, CultureInfo.InvariantCulture);

        var saved = Save(model, Unsaved, newYork);
        var again = Save(RuleEditMapping.FromRule(saved, newYork), saved, newYork);

        Assert.Equal((Utc(expectedUtc), Utc(expectedUtc)), (saved.ValidUntilUtc, again.ValidUntilUtc));
        var rule = RuleEditMapping.Validate(model, Unsaved, "articles", KnownNames.Every, newYork).Definition!;
        Assert.True(Fires(rule, Utc(expectedUtc).AddMinutes(-1)));
        Assert.False(Fires(rule, Utc(expectedUtc)));
    }

    /// <summary>Saves the form as the edit page does.</summary>
    private static StoredRule Save(RuleEditModel model, StoredRule stored, TimeZoneInfo zone) =>
        RuleEditMapping.Apply(model, RuleEditMapping.Validate(model, stored, "articles", KnownNames.Every, zone).Definition!, stored);

    /// <summary>Whether the engine fires the rule on a search at the moment.</summary>
    private static bool Fires(RuleDefinition rule, DateTime nowUtc) =>
        RuleEngine.Evaluate([rule], new RuleInput("articles", "coffee", new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(new HashSet<string>()), nowUtc, new Lazy<bool>(() => false), new Lazy<IReadOnlySet<string>>(new HashSet<string>()))).FiredRuleIds.Count > 0;

    /// <summary>An ISO 8601 text as a UTC instant.</summary>
    private static DateTime Utc(string value) => DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
