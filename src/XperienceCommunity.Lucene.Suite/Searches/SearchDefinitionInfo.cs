using System.Data;
using System.Globalization;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.Searches;

[assembly: RegisterObjectType(typeof(SearchDefinitionInfo), SearchDefinitionInfo.OBJECT_TYPE)]

namespace XperienceCommunity.Lucene.Suite.Searches;

/// <summary>A search set up in the admin over one Lucene index, served by name like a code-declared search; stored in module class <c>LuceneSuite.SearchDefinition</c>.</summary>
public class SearchDefinitionInfo : AbstractInfo<SearchDefinitionInfo, IInfoProvider<SearchDefinitionInfo>>
{
    /// <summary>Object type identifier.</summary>
    public const string OBJECT_TYPE = "lucenesuite.searchdefinition";

    /// <summary>Module class code name; the table name is this with the dot replaced by an underscore.</summary>
    public const string CLASS_NAME = "LuceneSuite.SearchDefinition";

    /// <summary>Maximum length of <see cref="SearchName"/>, the length analytics keep for a search's source.</summary>
    public const int SearchNameMaxLength = 100;

    /// <summary>Type information.</summary>
    /// <remarks>Serialized by CI/CD; a site keeps production searches out of deployments by excluding the type in repository.config.</remarks>
    public static readonly ObjectTypeInfo TYPEINFO = new(
        typeof(IInfoProvider<SearchDefinitionInfo>),
        OBJECT_TYPE,
        CLASS_NAME,
        nameof(SearchDefinitionID),
        nameof(LastModified),
        nameof(SearchDefinitionGuid),
        null,
        nameof(SearchName),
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
    public SearchDefinitionInfo()
        : base(TYPEINFO)
    {
    }

    /// <summary>Creates an instance from a data row.</summary>
    /// <param name="dr">Row holding the search's columns.</param>
    public SearchDefinitionInfo(DataRow dr)
        : base(TYPEINFO, dr)
    {
    }

    /// <summary>Saves through the provider, which fills LastModified and the GUID when they are empty (as in a CI/CD restore) and raises the object events.</summary>
    protected override void SetObject() => Provider.Set(this);

    /// <summary>Deletes through the provider, which raises the object events.</summary>
    protected override void DeleteObject() => Provider.Delete(this);

    /// <summary>Primary key.</summary>
    [DatabaseField]
    public virtual int SearchDefinitionID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(SearchDefinitionID)), 0, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SearchDefinitionID), value);
    }

    /// <summary>Stable identifier.</summary>
    [DatabaseField]
    public virtual Guid SearchDefinitionGuid
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(SearchDefinitionGuid)), Guid.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SearchDefinitionGuid), value);
    }

    /// <summary>Searched Kentico Lucene index.</summary>
    [DatabaseField]
    public virtual string IndexName
    {
        get => ValidationHelper.GetString(GetValue(nameof(IndexName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(IndexName), value);
    }

    /// <summary>The name pages and widgets ask for, unique site-wide ignoring case; also the search's source in Search reports.</summary>
    [DatabaseField]
    public virtual string SearchName
    {
        get => ValidationHelper.GetString(GetValue(nameof(SearchName)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(SearchName), value);
    }

    /// <summary>The search's settings as versioned JSON: hit mapping, page size, tracking, show-only restriction, visitor filters and sort options.</summary>
    [DatabaseField]
    public virtual string Definition
    {
        get => ValidationHelper.GetString(GetValue(nameof(Definition)), string.Empty, CultureInfo.InvariantCulture);
        set => SetValue(nameof(Definition), value);
    }

    /// <summary>Last change, maintained by Kentico.</summary>
    [DatabaseField]
    public virtual DateTime LastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(LastModified)), DateTimeHelper.ZERO_TIME, CultureInfo.InvariantCulture);
        set => SetValue(nameof(LastModified), value);
    }
}
