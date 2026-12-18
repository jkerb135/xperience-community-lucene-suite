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
    /// <remarks>Serialized by CI/CD; a site keeps production tuning out of deployments by excluding the type in repository.config.</remarks>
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
        ContinuousIntegrationSettings = { Enabled = true },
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

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int IndexSettingsID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(IndexSettingsID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexSettingsID), value);
    }

    /// <summary>Namespace of <see cref="GuidFor"/>; changing it would give every index a new identity in CI/CD repositories.</summary>
    private static readonly Guid GuidNamespace = new("5b0f3c2e-8d4a-4e6b-9a71-2f6c1d8e4b90");

    /// <summary>
    /// The GUID of the settings row for <paramref name="indexName"/>: the same in every database, ignoring case, so a CI/CD restore updates
    /// the index's existing row instead of inserting a second one (IndexName is unique).
    /// </summary>
    /// <param name="indexName">Kentico Lucene index name.</param>
    /// <returns>A name-based (version 5) GUID.</returns>
    internal static Guid GuidFor(string indexName)
    {
        ArgumentNullException.ThrowIfNull(indexName);

        // RFC 9562 version 5: SHA-1 over the namespace bytes (big-endian) and the name, then version and variant bits.
        Span<byte> name = stackalloc byte[16 + System.Text.Encoding.UTF8.GetMaxByteCount(indexName.Length)];
        GuidNamespace.TryWriteBytes(name, bigEndian: true, out _);
        int length = 16 + System.Text.Encoding.UTF8.GetBytes(indexName.ToUpperInvariant(), name[16..]);
        Span<byte> hash = stackalloc byte[20];
        System.Security.Cryptography.SHA1.HashData(name[..length], hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }

    /// <summary>Stable identifier; <see cref="GuidFor"/> of the index name for rows the admin creates.</summary>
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

    /// <summary>A search with fewer hits than this gets a "Did you mean" correction; 0 turns it off; null uses <c>LuceneSuite:Suggestions:DidYouMeanBelow</c>.</summary>
    [DatabaseField]
    public virtual int? SuggestionDidYouMeanBelow
    {
        get => GetInteger(nameof(SuggestionDidYouMeanBelow));
        set => SetValue(nameof(SuggestionDidYouMeanBelow), value);
    }

    /// <summary>Whether searches of the index also search a typo-corrected variant of the text; null uses <c>LuceneSuite:Typos:Enabled</c>.</summary>
    [DatabaseField]
    public virtual bool? TypoEnabled
    {
        get => GetValue(nameof(TypoEnabled)) is { } value and not DBNull ? ValidationHelper.GetBoolean(value, false, CultureInfo.InvariantCulture) : null;
        set => SetValue(nameof(TypoEnabled), value);
    }

    /// <summary>Shortest typed word (characters) that is corrected; null uses <c>LuceneSuite:Typos:MinWordLength</c>.</summary>
    [DatabaseField]
    public virtual int? TypoMinWordLength
    {
        get => GetInteger(nameof(TypoMinWordLength));
        set => SetValue(nameof(TypoMinWordLength), value);
    }

    /// <summary>Shortest typed word (characters) corrected within two edits instead of one; null uses <c>LuceneSuite:Typos:TwoEditMinLength</c>.</summary>
    [DatabaseField]
    public virtual int? TypoTwoEditMinLength
    {
        get => GetInteger(nameof(TypoTwoEditMinLength));
        set => SetValue(nameof(TypoTwoEditMinLength), value);
    }

    /// <summary>Score weight of the typo-corrected variant; null uses <c>LuceneSuite:Typos:Weight</c>.</summary>
    [DatabaseField]
    public virtual double? TypoWeight
    {
        get => GetDouble(nameof(TypoWeight));
        set => SetValue(nameof(TypoWeight), value);
    }

    /// <summary>Identifier of the registered ranking method every search of the index uses; null uses the standard ranking.</summary>
    [DatabaseField]
    public virtual string? RankingMethod
    {
        get => GetValue(nameof(RankingMethod)) is string value ? value : null;
        set => SetValue(nameof(RankingMethod), value);
    }

    /// <summary>Whether sentence-like searches are turned into filter values by the site's chat client; null or false leaves them as text.</summary>
    [DatabaseField]
    public virtual bool? NaturalLanguageFilters
    {
        get => GetValue(nameof(NaturalLanguageFilters)) is bool value ? value : null;
        set => SetValue(nameof(NaturalLanguageFilters), value);
    }

    /// <summary>Whether Search reports offers AI review of the index's searches with the site's chat client; null or false hides it.</summary>
    [DatabaseField]
    public virtual bool? AiReview
    {
        get => GetValue(nameof(AiReview)) is bool value ? value : null;
        set => SetValue(nameof(AiReview), value);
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
