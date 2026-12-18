using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Analytics;

[assembly: RegisterObjectType(typeof(SearchEventInfo), SearchEventInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Who decided the search boundary of a <see cref="SearchEventInfo"/>.</summary>
public enum SearchEventOrigin
{
    /// <summary>The browser sent the search id and sequence.</summary>
    Client = 1,

    /// <summary>The server minted the search id (server-rendered or no-JS request).</summary>
    Server = 2,
}

/// <summary>One raw, identity-free search event: a single answered search request.</summary>
public class SearchEventInfo : AbstractInfo<SearchEventInfo, IInfoProvider<SearchEventInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.searchevent";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.SearchEvent";

    /// <summary>Maximum length of <see cref="IndexName"/>.</summary>
    public const int IndexNameMaxLength = 200;

    /// <summary>Maximum length of <see cref="QueryText"/>.</summary>
    public const int QueryTextMaxLength = 256;

    /// <summary>Maximum length of <see cref="Endpoint"/>.</summary>
    public const int EndpointMaxLength = 100;

    /// <summary>Maximum length of <see cref="LanguageName"/>, as of a Kentico content language's code name.</summary>
    public const int LanguageNameMaxLength = 200;

    /// <summary>Maximum length of <see cref="SegmentIds"/>: 20 IDs of up to 10 digits and their commas.</summary>
    public const int SegmentIdsMaxLength = 219;

    /// <summary><see cref="DidYouMeanSource"/> of a suggestion taken from popular past searches.</summary>
    public const int DidYouMeanSourcePopularSearch = 1;

    /// <summary><see cref="DidYouMeanSource"/> of a suggestion built from the index's own terms.</summary>
    public const int DidYouMeanSourceIndexTerms = 2;

    /// <summary>Type information.</summary>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<SearchEventInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(SearchEventID),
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
    public SearchEventInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    public SearchEventInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int SearchEventID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SearchEventID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SearchEventID), value);
    }

    /// <summary>Page-memory id of the logical search this request belongs to.</summary>
    [DatabaseField]
    public virtual Guid SearchId
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(SearchId)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SearchId), value);
    }

    /// <summary>1-based position of this request within <see cref="SearchId"/>.</summary>
    [DatabaseField]
    public virtual int Sequence
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Sequence)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Sequence), value);
    }

    /// <summary>Suite session cookie value, or null below the Visitor cookie level.</summary>
    [DatabaseField]
    public virtual Guid? SessionId
    {
        get => GetValue(nameof(SessionId)) as Guid?;
        set => SetValue(nameof(SessionId), value);
    }

    /// <summary>Server time (UTC) the request was answered.</summary>
    [DatabaseField]
    public virtual DateTime ReceivedUtc
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(ReceivedUtc)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(ReceivedUtc), value);
    }

    /// <summary>Searched Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Name of the search endpoint that answered the search (its WithName, else its route pattern); null for page searches and searches recorded without one.</summary>
    [DatabaseField]
    public virtual string? Endpoint
    {
        get => GetValue(nameof(Endpoint)) as string;
        set => SetValue(nameof(Endpoint), value);
    }

    /// <summary>Code name of the content language the search was limited to; null when it searched every language or was recorded before languages were.</summary>
    [DatabaseField]
    public virtual string? LanguageName
    {
        get => GetValue(nameof(LanguageName)) as string;
        set => SetValue(nameof(LanguageName), value);
    }

    /// <summary>Normalized, PII-scrubbed query text.</summary>
    [DatabaseField]
    public virtual string QueryText
    {
        get => ValidationHelper.GetString(GetValue(nameof(QueryText)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(QueryText), value);
    }

    /// <summary>1-based page number.</summary>
    [DatabaseField]
    public virtual int Page
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Page)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Page), value);
    }

    /// <summary>Hits per page.</summary>
    [DatabaseField]
    public virtual int PageSize
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(PageSize)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(PageSize), value);
    }

    /// <summary>Number of applied facet values.</summary>
    [DatabaseField]
    public virtual int FacetFilterCount
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(FacetFilterCount)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(FacetFilterCount), value);
    }

    /// <summary>Number of matching documents; null when the recording caller did not know it.</summary>
    [DatabaseField]
    public virtual int? ResultCount
    {
        get => GetValue(nameof(ResultCount)) as int?;
        set => SetValue(nameof(ResultCount), value);
    }

    /// <summary>Search time in whole milliseconds; null when the recording caller did not know it.</summary>
    [DatabaseField]
    public virtual int? LatencyMs
    {
        get => GetValue(nameof(LatencyMs)) as int?;
        set => SetValue(nameof(LatencyMs), value);
    }

    /// <summary>Whether the visitor explicitly submitted (Enter / button), or the server minted the id.</summary>
    [DatabaseField]
    public virtual bool IsSubmit
    {
        get => ValidationHelper.GetBoolean(GetValue(nameof(IsSubmit)), false, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IsSubmit), value);
    }

    /// <summary>Who decided the search boundary.</summary>
    [DatabaseField]
    public virtual SearchEventOrigin Origin
    {
        get => (SearchEventOrigin)ValidationHelper.GetInteger(GetValue(nameof(Origin)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Origin), (int)value);
    }

    /// <summary>The "Did you mean" suggestion the search showed, normalized and PII-scrubbed like <see cref="QueryText"/>; null when it showed none.</summary>
    [DatabaseField]
    public virtual string? DidYouMeanText
    {
        get => GetValue(nameof(DidYouMeanText)) as string;
        set => SetValue(nameof(DidYouMeanText), value);
    }

    /// <summary>Where <see cref="DidYouMeanText"/> came from: <see cref="DidYouMeanSourcePopularSearch"/> or <see cref="DidYouMeanSourceIndexTerms"/>; null when no suggestion was shown.</summary>
    [DatabaseField]
    public virtual int? DidYouMeanSource
    {
        get => GetValue(nameof(DidYouMeanSource)) as int?;
        set => SetValue(nameof(DidYouMeanSource), value);
    }

    /// <summary><see cref="SearchId"/> of the search whose "Did you mean" suggestion the visitor followed to start this one; null otherwise.</summary>
    [DatabaseField]
    public virtual Guid? DidYouMeanOf
    {
        get => GetValue(nameof(DidYouMeanOf)) as Guid?;
        set => SetValue(nameof(DidYouMeanOf), value);
    }

    /// <summary>
    /// The running A/B test whose variant the search used and counts toward; null for a search outside a test or one excluded from its metrics
    /// (no assignment, a viewed variant, a failed ranking method, a rebuilding index).
    /// </summary>
    [DatabaseField]
    public virtual Guid? TestGuid
    {
        get => GetValue(nameof(TestGuid)) as Guid?;
        set => SetValue(nameof(TestGuid), value);
    }

    /// <summary>Key of the variant the search counts toward ("control", "b", "c" or "d"); null exactly when <see cref="TestGuid"/> is.</summary>
    [DatabaseField]
    public virtual string? VariantKey
    {
        get => GetValue(nameof(VariantKey)) as string;
        set => SetValue(nameof(VariantKey), value);
    }

    /// <summary>
    /// IDs of the report segments the search matched, ascending and joined by commas (such as "3,7"); null when it matched none or was recorded
    /// before segments existed. Nothing about the visitor is stored.
    /// </summary>
    [DatabaseField]
    public virtual string? SegmentIds
    {
        get => GetValue(nameof(SegmentIds)) as string;
        set => SetValue(nameof(SegmentIds), value);
    }
}
