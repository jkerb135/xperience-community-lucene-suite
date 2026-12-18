using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Segments;

[assembly: RegisterObjectType(typeof(SegmentInfo), SegmentInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Segments;

/// <summary>
/// A report segment: a named set of rule conditions (without actions) that describes a group of searchers, such as signed-in members. One list
/// for the whole site; stored in module class <c>LuceneSuite.Segment</c>.
/// </summary>
public class SegmentInfo : AbstractInfo<SegmentInfo, IInfoProvider<SegmentInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.segment";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.Segment";

    /// <summary>Maximum length of <see cref="DisplayName"/>.</summary>
    public const int DisplayNameMaxLength = 200;

    /// <summary>Most segments enabled at once.</summary>
    internal const int MaxEnabled = 20;

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD; a site keeps production segments out of deployments by excluding the type in repository.config.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<SegmentInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(SegmentID),
        nameof(LastModified),
        nameof(SegmentGuid),
        null,
        nameof(DisplayName),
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
    public SegmentInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    /// <param name="dr">The row.</param>
    public SegmentInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int SegmentID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SegmentID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SegmentID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid SegmentGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(SegmentGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SegmentGuid), value);
    }

    /// <summary>Name shown to marketers.</summary>
    [DatabaseField]
    public virtual string DisplayName
    {
        get => ValidationHelper.GetString(GetValue(nameof(DisplayName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DisplayName), value);
    }

    /// <summary>Conditions JSON in the rules' grouped shape, without actions.</summary>
    [DatabaseField]
    public virtual string Conditions
    {
        get => ValidationHelper.GetString(GetValue(nameof(Conditions)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Conditions), value);
    }

    /// <summary>Whether searches are counted for the segment.</summary>
    [DatabaseField]
    public virtual bool Enabled
    {
        get => ValidationHelper.GetBoolean(GetValue(nameof(Enabled)), false, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Enabled), value);
    }

    /// <summary>
    /// When the segment was first enabled, so its reports start there; null while it never was. The column holds server-local time, as Kentico's
    /// forms and CI/CD expect.
    /// </summary>
    [DatabaseField]
    public virtual DateTime? RecordedSinceUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(RecordedSinceUtc)) as DateTime?);
        set => SetValue(nameof(RecordedSinceUtc), ServerTime.FromUtc(value));
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }
}
