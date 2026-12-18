using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Analytics;

[assembly: RegisterObjectType(typeof(SearchDailyInfo), SearchDailyInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Daily KPIs of one query on one index: one row per (UTC day, index, endpoint, language, counted query text).</summary>
public class SearchDailyInfo : AbstractInfo<SearchDailyInfo, IInfoProvider<SearchDailyInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.searchdaily";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.SearchDaily";

    /// <summary>Number of latency histogram buckets (<c>LatencyBucket0</c> … <c>LatencyBucket9</c>).</summary>
    public const int LatencyBucketCount = 10;

    /// <summary>Type information.</summary>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<SearchDailyInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(SearchDailyID),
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
    public SearchDailyInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Sets a new row's defaults: a row of all searches unless <see cref="SegmentID"/> is set, since a bulk insert sends no database default.</summary>
    protected override void LoadDefaultData()
    {
        base.LoadDefaultData();
        SetValue(nameof(SegmentID), 0);
    }

    /// <summary>Creates an instance from a data row.</summary>
    public SearchDailyInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int SearchDailyID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SearchDailyID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SearchDailyID), value);
    }

    /// <summary>UTC day the logical searches started on (time part is midnight).</summary>
    [DatabaseField]
    public virtual DateTime Day
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(Day)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Day), value);
    }

    /// <summary>Searched Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Search endpoint the logical searches came from, as recorded on their first row; null for page searches.</summary>
    [DatabaseField]
    public virtual string? Endpoint
    {
        get => GetValue(nameof(Endpoint)) as string;
        set => SetValue(nameof(Endpoint), value);
    }

    /// <summary>Content language the logical searches were limited to, as recorded on their first row; null when not limited or rolled up before languages were recorded.</summary>
    [DatabaseField]
    public virtual string? LanguageName
    {
        get => GetValue(nameof(LanguageName)) as string;
        set => SetValue(nameof(LanguageName), value);
    }

    /// <summary>Counted query text; '' is the browse (match-all) bucket.</summary>
    [DatabaseField]
    public virtual string QueryText
    {
        get => ValidationHelper.GetString(GetValue(nameof(QueryText)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(QueryText), value);
    }

    /// <summary>Logical searches.</summary>
    [DatabaseField]
    public virtual int Searches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Searches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Searches), value);
    }

    /// <summary>Logical searches where every request with the counted text returned no results.</summary>
    [DatabaseField]
    public virtual int ZeroResultSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(ZeroResultSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ZeroResultSearches), value);
    }

    /// <summary>Logical searches with at least one explicit submit.</summary>
    [DatabaseField]
    public virtual int SubmittedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SubmittedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SubmittedSearches), value);
    }

    /// <summary>Logical searches with at least one counted click.</summary>
    [DatabaseField]
    public virtual int ClickedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(ClickedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ClickedSearches), value);
    }

    /// <summary>Counted clicks (one per logical search and item).</summary>
    [DatabaseField]
    public virtual int Clicks
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Clicks)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Clicks), value);
    }

    /// <summary>Sum of the 1-based positions of counted clicks; divide by Clicks for the average position.</summary>
    [DatabaseField]
    public virtual long ClickPositionSum
    {
        get => ValidationHelper.GetLong(GetValue(nameof(ClickPositionSum)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ClickPositionSum), value);
    }

    /// <summary>Logical searches with at least one counted conversion.</summary>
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

    /// <summary>Distinct non-null session ids among the logical searches.</summary>
    [DatabaseField]
    public virtual int SessionCount
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SessionCount)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SessionCount), value);
    }

    /// <summary>Logical searches whose latency was 0–10 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket0
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket0)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket0), value);
    }

    /// <summary>Logical searches whose latency was 11–25 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket1
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket1)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket1), value);
    }

    /// <summary>Logical searches whose latency was 26–50 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket2
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket2)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket2), value);
    }

    /// <summary>Logical searches whose latency was 51–100 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket3
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket3)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket3), value);
    }

    /// <summary>Logical searches whose latency was 101–250 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket4
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket4)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket4), value);
    }

    /// <summary>Logical searches whose latency was 251–500 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket5
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket5)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket5), value);
    }

    /// <summary>Logical searches whose latency was 501–1000 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket6
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket6)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket6), value);
    }

    /// <summary>Logical searches whose latency was 1001–2500 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket7
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket7)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket7), value);
    }

    /// <summary>Logical searches whose latency was 2501–5000 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket8
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket8)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket8), value);
    }

    /// <summary>Logical searches whose latency was over 5000 ms.</summary>
    [DatabaseField]
    public virtual int LatencyBucket9
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(LatencyBucket9)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LatencyBucket9), value);
    }

    /// <summary>Logical searches that showed a "Did you mean" suggestion; rows rolled up before suggestions were measured read as 0.</summary>
    [DatabaseField]
    public virtual int DidYouMeanShownSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(DidYouMeanShownSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DidYouMeanShownSearches), value);
    }

    /// <summary>Logical searches whose "Did you mean" suggestion the visitor followed; rows rolled up before suggestions were measured read as 0.</summary>
    [DatabaseField]
    public virtual int DidYouMeanAcceptedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(DidYouMeanAcceptedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DidYouMeanAcceptedSearches), value);
    }

    /// <summary>Logical searches whose followed "Did you mean" suggestion found at least one result; rows rolled up before suggestions were measured read as 0.</summary>
    [DatabaseField]
    public virtual int DidYouMeanHelpedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(DidYouMeanHelpedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DidYouMeanHelpedSearches), value);
    }

    /// <summary>The part of <see cref="DidYouMeanShownSearches"/> whose suggestion came from popular past searches; the rest came from index terms.</summary>
    [DatabaseField]
    public virtual int DidYouMeanPopularShownSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(DidYouMeanPopularShownSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DidYouMeanPopularShownSearches), value);
    }

    /// <summary>The part of <see cref="DidYouMeanAcceptedSearches"/> whose suggestion came from popular past searches; the rest came from index terms.</summary>
    [DatabaseField]
    public virtual int DidYouMeanPopularAcceptedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(DidYouMeanPopularAcceptedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DidYouMeanPopularAcceptedSearches), value);
    }

    /// <summary>The part of <see cref="DidYouMeanHelpedSearches"/> whose suggestion came from popular past searches; the rest came from index terms.</summary>
    [DatabaseField]
    public virtual int DidYouMeanPopularHelpedSearches
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(DidYouMeanPopularHelpedSearches)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DidYouMeanPopularHelpedSearches), value);
    }

    /// <summary>The "Did you mean" suggestion shown most often for this query on this day (ties: ordinal-first); null when none was shown.</summary>
    [DatabaseField]
    public virtual string? DidYouMeanText
    {
        get => GetValue(nameof(DidYouMeanText)) as string;
        set => SetValue(nameof(DidYouMeanText), value);
    }

    /// <summary>
    /// The report segment the row counts: 0 for all searches, else the ID of a segment, whose rows count only the searches that matched it and
    /// repeat counts already in the row with 0. Every total sums the rows with 0 only.
    /// </summary>
    [DatabaseField]
    public virtual int SegmentID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SegmentID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SegmentID), value);
    }
}
