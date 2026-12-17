using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.AbTesting;

[assembly: RegisterObjectType(typeof(TestVariantInfo), TestVariantInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// One variant of an A/B test (<see cref="TestInfo"/>) and its share of the test's visitors; stored in module class <c>LuceneSuite.TestVariant</c>.
/// A test's variants have distinct keys.
/// </summary>
public class TestVariantInfo : AbstractInfo<TestVariantInfo, IInfoProvider<TestVariantInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.testvariant";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.TestVariant";

    /// <summary>Maximum length of <see cref="DisplayName"/>.</summary>
    public const int DisplayNameMaxLength = 100;

    /// <summary>Most characters of <see cref="VariantKey"/>.</summary>
    internal const int VariantKeyMaxLength = 20;

    /// <summary>Type information; a child of <see cref="TestInfo"/>, identified within its test by <see cref="VariantKey"/>.</summary>
    /// <remarks>Serialized by CI/CD with its test.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<TestVariantInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(VariantID),
        nameof(LastModified),
        null,
        nameof(VariantKey),
        nameof(DisplayName),
        null,
        nameof(TestID),
        TestInfo.OBJECT_TYPE)
    {
        ContinuousIntegrationSettings = { Enabled = true },
        LogEvents = true,
        TouchCacheDependencies = true,
        SupportsInvalidation = true,
        SupportsCloning = false,
    };

    /// <summary>Creates an empty instance.</summary>
    public TestVariantInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    public TestVariantInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified when it is empty and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int VariantID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(VariantID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(VariantID), value);
    }

    /// <summary>The test the variant belongs to.</summary>
    [DatabaseField]
    public virtual int TestID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(TestID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(TestID), value);
    }

    /// <summary>"control", "b", "c" or "d"; the variant cookie names the variant by it.</summary>
    [DatabaseField]
    public virtual string VariantKey
    {
        get => ValidationHelper.GetString(GetValue(nameof(VariantKey)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(VariantKey), value);
    }

    /// <summary>Name shown to marketers (at most <see cref="DisplayNameMaxLength"/> characters).</summary>
    [DatabaseField]
    public virtual string DisplayName
    {
        get => ValidationHelper.GetString(GetValue(nameof(DisplayName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(DisplayName), value);
    }

    /// <summary>Percent of the test's visitors assigned to the variant, 1–100; a test's variants add up to 100.</summary>
    [DatabaseField]
    public virtual int TrafficPercent
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(TrafficPercent)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(TrafficPercent), value);
    }

    /// <summary>JSON describing what the variant changes in a search; null changes nothing.</summary>
    [DatabaseField]
    public virtual string? Changes
    {
        get => GetValue(nameof(Changes)) as string;
        set => SetValue(nameof(Changes), value);
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }
}
