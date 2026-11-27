using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.IndexSettings;

[assembly: RegisterObjectType(typeof(IndexSettingsInfo), IndexSettingsInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>
/// Marketer tuning settings of one Lucene index, stored in module class <c>LuceneSuite.IndexSettings</c> (one row per index).
/// Every setting is nullable: null means "use the appsettings default".
/// </summary>
public class IndexSettingsInfo : AbstractInfo<IndexSettingsInfo, IInfoProvider<IndexSettingsInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.indexsettings";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.IndexSettings";

    /// <summary>Type information.</summary>
    /// <remarks>CI/CD is off because index settings are marketer data edited in production; a restore would overwrite them.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<IndexSettingsInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(IndexSettingsID),
        nameof(LastModified),
        nameof(IndexSettingsGuid),
        null,
        nameof(IndexName),
        null,
        null,
        null)
    {
        ContinuousIntegrationSettings = { Enabled = false },
        LogEvents = true,
        TouchCacheDependencies = true,
        SupportsInvalidation = true,
        SupportsCloning = false,
    };

    /// <summary>Creates an empty instance; every setting is null (appsettings default).</summary>
    public IndexSettingsInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    /// <param name="dr">Row holding the settings' columns.</param>
    public IndexSettingsInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int IndexSettingsID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(IndexSettingsID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexSettingsID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid IndexSettingsGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(IndexSettingsGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexSettingsGuid), value);
    }

    /// <summary>Kentico Lucene index the settings apply to; unique.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Searched fields and their weights as a JSON object (field → weight), in priority order; null uses <c>LuceneSuite:SearchFields</c>.</summary>
    [DatabaseField]
    public virtual string? FieldWeights
    {
        get => GetValue(nameof(FieldWeights)) is string value ? value : null;
        set => SetValue(nameof(FieldWeights), value);
    }

    /// <summary>Score weight of a synonym variant; null uses <c>LuceneSuite:Synonyms:Weight</c>.</summary>
    [DatabaseField]
    public virtual double? SynonymWeight
    {
        get => GetDouble(nameof(SynonymWeight));
        set => SetValue(nameof(SynonymWeight), value);
    }

    /// <summary>Most query variants built from synonyms per search; null uses <c>LuceneSuite:Synonyms:MaxExpansions</c>.</summary>
    [DatabaseField]
    public virtual int? SynonymMaxExpansions
    {
        get => GetInteger(nameof(SynonymMaxExpansions));
        set => SetValue(nameof(SynonymMaxExpansions), value);
    }

    /// <summary>Score multiplier of a +100 rule boost; null uses <c>LuceneSuite:Rules:MaxBoostFactor</c>.</summary>
    [DatabaseField]
    public virtual double? RuleMaxBoostFactor
    {
        get => GetDouble(nameof(RuleMaxBoostFactor));
        set => SetValue(nameof(RuleMaxBoostFactor), value);
    }

    /// <summary>Most values returned per facet dimension; null uses <c>LuceneSuite:FacetValuesPerDimension</c>.</summary>
    [DatabaseField]
    public virtual int? FacetValuesPerDimension
    {
        get => GetInteger(nameof(FacetValuesPerDimension));
        set => SetValue(nameof(FacetValuesPerDimension), value);
    }

    /// <summary>Most suggestions returned when the caller does not ask for a number; null uses <c>LuceneSuite:Suggestions:MaxResults</c>.</summary>
    [DatabaseField]
    public virtual int? SuggestionMaxResults
    {
        get => GetInteger(nameof(SuggestionMaxResults));
        set => SetValue(nameof(SuggestionMaxResults), value);
    }

    /// <summary>Shortest input that gets suggestions; null uses <c>LuceneSuite:Suggestions:MinInputLength</c>.</summary>
    [DatabaseField]
    public virtual int? SuggestionMinInputLength
    {
        get => GetInteger(nameof(SuggestionMinInputLength));
        set => SetValue(nameof(SuggestionMinInputLength), value);
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }

    /// <summary>Reads a nullable floating-point column.</summary>
    /// <param name="column">Column name.</param>
    /// <returns>The stored value; null when the column is NULL; NaN (rejected by validation) when it cannot be read as a number.</returns>
    private double? GetDouble(string column) =>
        GetValue(column) is { } value and not DBNull ? ValidationHelper.GetDouble(value, double.NaN, CultureInfo.InvariantCulture) : null;

    /// <summary>Reads a nullable integer column.</summary>
    /// <param name="column">Column name.</param>
    /// <returns>The stored value; null when the column is NULL; <see cref="int.MinValue"/> (rejected by validation) when it cannot be read as a number.</returns>
    private int? GetInteger(string column) =>
        GetValue(column) is { } value and not DBNull ? ValidationHelper.GetInteger(value, int.MinValue, CultureInfo.InvariantCulture) : null;
}
