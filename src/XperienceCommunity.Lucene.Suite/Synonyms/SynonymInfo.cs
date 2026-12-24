using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Synonyms;

[assembly: RegisterObjectType(typeof(SynonymInfo), SynonymInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Synonyms;

/// <summary>A two-way synonym group or a one-way synonym of one Lucene index, stored in module class <c>LuceneSuite.Synonym</c>.</summary>
public class SynonymInfo : AbstractInfo<SynonymInfo, IInfoProvider<SynonymInfo>>, IPublishable
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.synonym";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.Synonym";

    /// <summary>Maximum length of <see cref="Kind"/>.</summary>
    public const int KindMaxLength = 20;

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD; a site keeps production tuning out of deployments by excluding the type in repository.config.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<SynonymInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(SynonymID),
        nameof(LastModified),
        nameof(SynonymGuid),
        null,
        nameof(Input),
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
    public SynonymInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    public SynonymInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int SynonymID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SynonymID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SynonymID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid SynonymGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(SynonymGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SynonymGuid), value);
    }

    /// <summary>Targeted Kentico Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary><c>twoWay</c> or <c>oneWay</c>.</summary>
    [DatabaseField]
    public virtual string Kind
    {
        get => ValidationHelper.GetString(GetValue(nameof(Kind)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Kind), value);
    }

    /// <summary>The term a one-way synonym expands; empty for a two-way group.</summary>
    [DatabaseField]
    public virtual string Input
    {
        get => ValidationHelper.GetString(GetValue(nameof(Input)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Input), value);
    }

    /// <summary>Terms JSON (array of strings): the group of a two-way synonym, or what a one-way input expands to.</summary>
    [DatabaseField]
    public virtual string Terms
    {
        get => ValidationHelper.GetString(GetValue(nameof(Terms)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Terms), value);
    }

    /// <summary>When the synonym went or goes live, in UTC; null for a draft. The column holds server-local time, as Kentico's forms and CI/CD expect.</summary>
    [DatabaseField]
    public virtual DateTime? PublishedFromUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(PublishedFromUtc)) as DateTime?);
        set => SetValue(nameof(PublishedFromUtc), ServerTime.FromUtc(value));
    }

    /// <summary>When the synonym stopped or stops being live, in UTC; null while it stays live. The column holds server-local time.</summary>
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

    /// <summary>Parses this row; invalid stored values yield errors, never an exception.</summary>
    internal SynonymParseResult ToDefinition() => SynonymSerializer.Parse(SynonymID, IndexName, Kind, Input, Terms);
}
