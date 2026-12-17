using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.AbTesting;

[assembly: RegisterObjectType(typeof(TestInfo), TestInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// An A/B test of one Lucene index, whose variants (<see cref="TestVariantInfo"/>) split the index's visitors; stored in module class
/// <c>LuceneSuite.Test</c>. The database allows one running test per index.
/// </summary>
public class TestInfo : AbstractInfo<TestInfo, IInfoProvider<TestInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.test";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.Test";

    /// <summary>Maximum length of <see cref="DisplayName"/>.</summary>
    public const int DisplayNameMaxLength = 200;

    /// <summary>Most characters of <see cref="Status"/>.</summary>
    internal const int StatusMaxLength = 20;

    /// <summary>Status of a test being prepared; visitors are not assigned.</summary>
    internal const string StatusDraft = "Draft";

    /// <summary>Status of the test whose variants visitors are assigned to; at most one per index.</summary>
    internal const string StatusRunning = "Running";

    /// <summary>Status of a test that ended without applying a variant.</summary>
    internal const string StatusStopped = "Stopped";

    /// <summary>Status of a test that ended with a variant applied to the index.</summary>
    internal const string StatusApplied = "Applied";

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD with its variants; a site keeps production tests out of deployments by excluding the type in repository.config.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<TestInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(TestID),
        nameof(LastModified),
        nameof(TestGuid),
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
    public TestInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    public TestInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>
    /// The concurrency token of the test: the ticks of <see cref="LastModified"/>, which every save changes. Ticks, because the saved object
    /// holds local time while a read one holds unspecified time, which round-trip text would tell apart.
    /// </summary>
    internal string Version => LastModified.Ticks.ToString(CultureInfo.InvariantCulture);

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events and deletes the test's variants.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int TestID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(TestID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(TestID), value);
    }

    /// <summary>Stable identifier; the variant cookie names the test by it.</summary>
    [DatabaseField]
    public virtual Guid TestGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(TestGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(TestGuid), value);
    }

    /// <summary>Tested Kentico Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Name shown to marketers (at most <see cref="DisplayNameMaxLength"/> characters).</summary>
    [DatabaseField]
    public virtual string DisplayName
    {
        get => ValidationHelper.GetString(GetValue(nameof(DisplayName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DisplayName), value);
    }

    /// <summary>Optional notes.</summary>
    [DatabaseField]
    public virtual string? Description
    {
        get => GetValue(nameof(Description)) as string;
        set => SetValue(nameof(Description), value);
    }

    /// <summary>"Draft", "Running", "Stopped" or "Applied"; an empty column reads as "Draft".</summary>
    [DatabaseField]
    public virtual string Status
    {
        get => ValidationHelper.GetString(GetValue(nameof(Status)), StatusDraft, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Status), value);
    }

    /// <summary>When the test started; null before it starts. The column holds server-local time, as Kentico's forms and CI/CD expect.</summary>
    [DatabaseField]
    public virtual DateTime? StartedUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(StartedUtc)) as DateTime?);
        set => SetValue(nameof(StartedUtc), ServerTime.FromUtc(value));
    }

    /// <summary>When the test stopped or was applied; null while it has not ended. The column holds server-local time, as Kentico's forms and CI/CD expect.</summary>
    [DatabaseField]
    public virtual DateTime? StoppedUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(StoppedUtc)) as DateTime?);
        set => SetValue(nameof(StoppedUtc), ServerTime.FromUtc(value));
    }

    /// <summary>Key of the variant applied to the index when the test ended; null unless <see cref="Status"/> is "Applied".</summary>
    [DatabaseField]
    public virtual string? AppliedVariantKey
    {
        get => GetValue(nameof(AppliedVariantKey)) as string;
        set => SetValue(nameof(AppliedVariantKey), value);
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }
}
