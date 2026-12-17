using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.AbTesting;

[assembly: RegisterObjectType(typeof(TestDailyInfo), TestDailyInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// Daily counts of one A/B test variant: one row per (UTC day, test, variant), counted by the same rollup pass and with the same rules as
/// the daily search counts, from the searches that counted toward the variant. Deleted with its test.
/// </summary>
public class TestDailyInfo : AbstractInfo<TestDailyInfo, IInfoProvider<TestDailyInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.testdaily";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.TestDaily";

    /// <summary>Type information.</summary>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<TestDailyInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(TestDailyID),
        null,
        null,
        null,
        null,
        null,
        null,
        null)
    {
        ContinuousIntegrationSettings = { Enabled = false },
        LogEvents = false,
        TouchCacheDependencies = false,
        SupportsInvalidation = false,
        SupportsCloning = false,
    };

    /// <summary>Creates an empty instance.</summary>
    public TestDailyInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    public TestDailyInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int TestDailyID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(TestDailyID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(TestDailyID), value);
    }

    /// <summary>UTC day the logical searches started on (time part is midnight).</summary>
    [DatabaseField]
    public virtual DateTime Day
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(Day)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Day), value);
    }

    /// <summary>The test, by <see cref="TestInfo.TestGuid"/>.</summary>
    [DatabaseField]
    public virtual Guid TestGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(TestGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(TestGuid), value);
    }

    /// <summary>The variant ("control", "b", "c" or "d").</summary>
    [DatabaseField]
    public virtual string VariantKey
    {
        get => ValidationHelper.GetString(GetValue(nameof(VariantKey)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(VariantKey), value);
    }

    /// <summary>The test's index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Logical searches of the variant that started on the day.</summary>
    [DatabaseField]
    public virtual int Searches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Searches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Searches), value);
    }

    /// <summary>Of those, searches whose counted text found nothing.</summary>
    [DatabaseField]
    public virtual int ZeroResultSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(ZeroResultSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ZeroResultSearches), value);
    }

    /// <summary>Searches with at least one counted click.</summary>
    [DatabaseField]
    public virtual int ClickedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(ClickedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ClickedSearches), value);
    }

    /// <summary>Counted clicks (distinct items per search).</summary>
    [DatabaseField]
    public virtual int Clicks
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Clicks)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Clicks), value);
    }

    /// <summary>Sum of the 1-based positions of the counted clicks; divide by Clicks for the average position.</summary>
    [DatabaseField]
    public virtual long ClickPositionSum
    {
        get => ValidationHelper.GetLong(GetValue(nameof(ClickPositionSum)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ClickPositionSum), value);
    }

    /// <summary>Searches with at least one counted conversion.</summary>
    [DatabaseField]
    public virtual int ConvertedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(ConvertedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ConvertedSearches), value);
    }

    /// <summary>Counted conversions.</summary>
    [DatabaseField]
    public virtual int Conversions
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Conversions)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Conversions), value);
    }

    /// <summary>Distinct search sessions among the day's searches of the variant.</summary>
    [DatabaseField]
    public virtual int SessionCount
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SessionCount)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SessionCount), value);
    }
}
