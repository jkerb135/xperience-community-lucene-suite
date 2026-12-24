using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Suggestions;

[assembly: RegisterObjectType(typeof(CuratedSuggestionInfo), CuratedSuggestionInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>
/// A query text a marketer adds to the suggestions of one Lucene index, offered before the texts of past searches; stored in module class
/// <c>LuceneSuite.CuratedSuggestion</c>.
/// </summary>
public class CuratedSuggestionInfo : AbstractInfo<CuratedSuggestionInfo, IInfoProvider<CuratedSuggestionInfo>>, IPublishable
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.curatedsuggestion";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.CuratedSuggestion";

    /// <summary>Maximum length of <see cref="Text"/> and <see cref="MatchKey"/>.</summary>
    public const int TextMaxLength = 100;

    /// <summary>
    /// Most suggestions of one index, enabled or not. Suggestions read only the index's first this many, by <see cref="SortOrder"/>, then
    /// <see cref="Text"/>. Saving never checks it, so a CI/CD restore or code that writes rows is never refused; code that adds a suggestion
    /// for a user counts the index's rows and refuses the add at this many, inside a transaction that holds an update lock on those rows
    /// (UPDLOCK, HOLDLOCK), so two adds at one below the limit cannot both pass.
    /// </summary>
    public const int MaxPerIndex = 100;

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD with its order; a site keeps production tuning out of deployments by excluding the type in repository.config.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<CuratedSuggestionInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(CuratedSuggestionID),
        nameof(LastModified),
        nameof(CuratedSuggestionGuid),
        null,
        nameof(Text),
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
    public CuratedSuggestionInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    public CuratedSuggestionInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int CuratedSuggestionID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(CuratedSuggestionID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(CuratedSuggestionID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid CuratedSuggestionGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(CuratedSuggestionGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(CuratedSuggestionGuid), value);
    }

    /// <summary>Targeted Kentico Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>Content language whose visitors get the suggestion; null for every language.</summary>
    [DatabaseField]
    public virtual string? LanguageName
    {
        get => GetValue(nameof(LanguageName)) as string;
        set => SetValue(nameof(LanguageName), value);
    }

    /// <summary>The suggested text as entered and shown (at most <see cref="TextMaxLength"/> characters).</summary>
    [DatabaseField]
    public virtual string Text
    {
        get => ValidationHelper.GetString(GetValue(nameof(Text)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Text), value);
    }

    /// <summary>
    /// <see cref="Text"/> lower-cased, with whitespace collapsed and punctuation trimmed from each word; part of the unique key (index, language,
    /// match key). Suggestions recompute it from <see cref="Text"/>.
    /// </summary>
    [DatabaseField]
    public virtual string MatchKey
    {
        get => ValidationHelper.GetString(GetValue(nameof(MatchKey)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(MatchKey), value);
    }

    /// <summary>When the suggestion went or goes live, in UTC; null for a draft. The column holds server-local time, as Kentico's forms and CI/CD expect.</summary>
    [DatabaseField]
    public virtual DateTime? PublishedFromUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(PublishedFromUtc)) as DateTime?);
        set => SetValue(nameof(PublishedFromUtc), ServerTime.FromUtc(value));
    }

    /// <summary>When the suggestion stopped or stops being live, in UTC; null while it stays live. The column holds server-local time.</summary>
    [DatabaseField]
    public virtual DateTime? PublishedUntilUtc
    {
        get => ServerTime.ToUtc(GetValue(nameof(PublishedUntilUtc)) as DateTime?);
        set => SetValue(nameof(PublishedUntilUtc), ServerTime.FromUtc(value));
    }

    /// <summary>Place in the index's list, lowest first; equal values are ordered by <see cref="Text"/>.</summary>
    [DatabaseField]
    public virtual int SortOrder
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SortOrder)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SortOrder), value);
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }
}
