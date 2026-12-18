using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Relevance;

[assembly: RegisterObjectType(typeof(RelevanceGradeInfo), RelevanceGradeInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Relevance;

/// <summary>
/// A person's (or a drafted) judgment of how well one item answers one search of an index, from 0 (not relevant) to 3 (perfect). A row without
/// an item lists the search for grading. Unique per index, language, search and item; stored in module class <c>LuceneSuite.RelevanceGrade</c>.
/// </summary>
public class RelevanceGradeInfo : AbstractInfo<RelevanceGradeInfo, IInfoProvider<RelevanceGradeInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.relevancegrade";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.RelevanceGrade";

    /// <summary>The lowest grade: the item does not answer the search.</summary>
    public const int MinGrade = 0;

    /// <summary>The highest grade: the item is the answer.</summary>
    public const int MaxGrade = 3;

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD, so a site's judged searches travel with its other search settings.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<RelevanceGradeInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(RelevanceGradeID),
        nameof(LastModified),
        nameof(RelevanceGradeGuid),
        null,
        nameof(QueryText),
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
    public RelevanceGradeInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    /// <param name="dr">The row.</param>
    public RelevanceGradeInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int RelevanceGradeID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(RelevanceGradeID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(RelevanceGradeID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid RelevanceGradeGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(RelevanceGradeGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(RelevanceGradeGuid), value);
    }

    /// <summary>The graded index's name.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>The content language the search runs in; null for a search of every language.</summary>
    [DatabaseField]
    public virtual string? LanguageName
    {
        get => GetValue(nameof(LanguageName)) as string;
        set => SetValue(nameof(LanguageName), value);
    }

    /// <summary>The search, in the form the reports store it (trimmed, lower-cased, emails and long numbers masked).</summary>
    [DatabaseField]
    public virtual string QueryText
    {
        get => ValidationHelper.GetString(GetValue(nameof(QueryText)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(QueryText), value);
    }

    /// <summary>The graded item; null for the row that lists the search for grading.</summary>
    [DatabaseField]
    public virtual Guid? ItemGuid
    {
        get => GetValue(nameof(ItemGuid)) as Guid?;
        set => SetValue(nameof(ItemGuid), value);
    }

    /// <summary>The grade, <see cref="MinGrade"/> to <see cref="MaxGrade"/>; 0 on the row that lists the search.</summary>
    [DatabaseField]
    public virtual int Grade
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(Grade)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Grade), value);
    }

    /// <summary>Whether the grade was drafted and not yet confirmed by a person; drafts never count toward the measure.</summary>
    [DatabaseField]
    public virtual bool IsDraft
    {
        get => ValidationHelper.GetBoolean(GetValue(nameof(IsDraft)), false, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IsDraft), value);
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }
}
