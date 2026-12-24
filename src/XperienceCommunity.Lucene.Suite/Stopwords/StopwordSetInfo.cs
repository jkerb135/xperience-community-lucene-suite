using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Stopwords;

[assembly: RegisterObjectType(typeof(StopwordSetInfo), StopwordSetInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Stopwords;

/// <summary>A named set of words removed from the query text of one Lucene index, stored in module class <c>LuceneSuite.StopwordSet</c>.</summary>
public class StopwordSetInfo : AbstractInfo<StopwordSetInfo, IInfoProvider<StopwordSetInfo>>, IPublishable
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.stopwordset";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.StopwordSet";

    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 200;

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD; a site keeps production tuning out of deployments by excluding the type in repository.config.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<StopwordSetInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(StopwordSetID),
        nameof(LastModified),
        nameof(StopwordSetGuid),
        null,
        nameof(Name),
        null,
        null,
        null)
    {
        ContinuousIntegrationSettings = { Enabled = true },
        LogEvents = true,
        TouchCacheDependencies = true,
        SupportsInvalidation = true,
        SupportsCloning = false,
    };

    /// <summary>Creates an empty instance.</summary>
    public StopwordSetInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    /// <param name="dr">Row holding the set's columns.</param>
    public StopwordSetInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int StopwordSetID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(StopwordSetID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(StopwordSetID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid StopwordSetGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(StopwordSetGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(StopwordSetGuid), value);
    }

    /// <summary>Targeted Kentico Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Name shown to marketers.</summary>
    [DatabaseField]
    public virtual string Name
    {
        get => ValidationHelper.GetString(GetValue(nameof(Name)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Name), value);
    }

    /// <summary>Words JSON (array of strings), one word per entry.</summary>
    [DatabaseField]
    public virtual string Words
    {
        get => ValidationHelper.GetString(GetValue(nameof(Words)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Words), value);
    }

    /// <summary>When the set went or goes live, in UTC; null for a draft. The column holds server-local time, as Kentico's forms and CI/CD expect.</summary>
    [DatabaseField]
    public virtual DateTime? PublishedFromUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(PublishedFromUtc)) as DateTime?);
        set => SetValue(nameof(PublishedFromUtc), ServerTime.FromUtc(value));
    }

    /// <summary>When the set stopped or stops being live, in UTC; null while it stays live. The column holds server-local time.</summary>
    [DatabaseField]
    public virtual DateTime? PublishedUntilUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(PublishedUntilUtc)) as DateTime?);
        set => SetValue(nameof(PublishedUntilUtc), ServerTime.FromUtc(value));
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }

    /// <summary>Parses this row's words; invalid stored values yield errors, never an exception.</summary>
    /// <returns>The normalized words, or every error found.</returns>
    internal StopwordParseResult ToWords() => StopwordSerializer.Parse(IndexName, Words);
}
