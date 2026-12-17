using System.Reflection;

using CMS.ContentEngine;

using XperienceCommunity.Lucene.Suite.ContentTypes;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class ReusableSchemaMapTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_ResolvesSchemasToTypesAndTypesToSchemas_IgnoringCase(bool otherCase)
    {
        var map = SchemaModels.Map();
        string Name(string name) => otherCase ? name.ToLowerInvariant() : name;

        Assert.Equal([SchemaModels.ArticleType, SchemaModels.ProductType], map.ContentTypes(Name(SchemaModels.ListingCardSchema)));
        Assert.Equal([SchemaModels.ProductType], map.ContentTypes(Name(SchemaModels.PricedSchema)));
        Assert.Equal([SchemaModels.ListingCardSchema, SchemaModels.PricedSchema], map.Schemas(Name(SchemaModels.ProductType)));
        Assert.Equal([SchemaModels.ListingCardSchema], map.Schemas(Name(SchemaModels.ArticleType)));
    }

    [Fact]
    public void Map_IgnoresClassesWithoutTheMapping_AndSchemaNamesThatAreNotPublicStringConstants()
    {
        var map = SchemaModels.Map();

        // Unmapped implements the listing card schema but has no content type; Legacy has only interfaces without a usable constant.
        Assert.Equal(2, map.ContentTypes(SchemaModels.ListingCardSchema).Count);
        Assert.Empty(map.Schemas(nameof(SchemaModels.Unmapped)));
        Assert.Empty(map.Schemas(SchemaModels.LegacyType));
        Assert.Empty(map.ContentTypes("LuceneSuiteTests.ReadonlyField"));
        Assert.Empty(map.ContentTypes("LuceneSuiteTests.StaticProperty"));
    }

    [Fact]
    public void Map_OfAnAssemblyWhoseTypesPartlyFailToLoad_UsesTheTypesThatLoaded()
    {
        var map = new ReusableSchemaMap([new TypesAssembly(SchemaModels.Types, failToLoadSome: true)]);

        Assert.Equal([SchemaModels.ArticleType, SchemaModels.ProductType], map.ContentTypes(SchemaModels.ListingCardSchema));
    }

    /// <summary>An assembly holding exactly the given types; optionally its <c>GetTypes</c> throws as when a dependency of one type is missing.</summary>
    /// <param name="types">The types it holds.</param>
    /// <param name="failToLoadSome">Whether <c>GetTypes</c> throws <see cref="ReflectionTypeLoadException"/> with the types plus one that failed.</param>
    internal sealed class TypesAssembly(Type[] types, bool failToLoadSome = false) : Assembly
    {
        /// <inheritdoc />
        public override Type[] GetTypes() => failToLoadSome
            ? throw new ReflectionTypeLoadException([.. types, null], [new TypeLoadException("A dependency is missing.")])
            : types;
    }
}

/// <summary>
/// Generated-style content type classes and reusable field schema interfaces for the schema map, projection and ForSchema tests. Their content type
/// names use a test-only prefix so they never match a real content type.
/// </summary>
public static class SchemaModels
{
    public const string ProductType = "LuceneSuiteTests.ProductPage";
    public const string ArticleType = "LuceneSuiteTests.ArticlePage";
    public const string LegacyType = "LuceneSuiteTests.LegacyPage";
    public const string ListingCardSchema = "LuceneSuiteTests.ListingCard";
    public const string PricedSchema = "LuceneSuiteTests.Priced";

    /// <summary>Every model type, as a site's assembly would hold them.</summary>
    internal static readonly Type[] Types =
        [typeof(ProductPage), typeof(ArticlePage), typeof(LegacyPage), typeof(Unmapped), typeof(IListingCard), typeof(IPriced), typeof(INoConstant), typeof(IReadonlyField), typeof(IStaticProperty)];

    /// <summary>A map over <see cref="Types"/> only.</summary>
    internal static ReusableSchemaMap Map() => new([new ReusableSchemaMapTests.TypesAssembly(Types)]);

    // The constant names below are the ones Kentico's code generator emits.
#pragma warning disable IDE1006
    public interface IListingCard
    {
        public const string REUSABLE_FIELD_SCHEMA_NAME = ListingCardSchema;
    }

    public interface IPriced
    {
        public const string REUSABLE_FIELD_SCHEMA_NAME = PricedSchema;
    }

    /// <summary>A schema interface from a generator version without the constant.</summary>
    public interface INoConstant;

    public interface IReadonlyField
    {
        public static readonly string REUSABLE_FIELD_SCHEMA_NAME = "LuceneSuiteTests.ReadonlyField";
    }

    public interface IStaticProperty
    {
        public static string REUSABLE_FIELD_SCHEMA_NAME => "LuceneSuiteTests.StaticProperty";
    }
#pragma warning restore IDE1006

    [RegisterContentTypeMapping(ProductType)]
    public sealed class ProductPage : IContentItemFieldsSource, IListingCard, IPriced
    {
        public ContentItemFields SystemFields { get; set; } = null!;
    }

    [RegisterContentTypeMapping(ArticleType)]
    public sealed class ArticlePage : IContentItemFieldsSource, IListingCard
    {
        public ContentItemFields SystemFields { get; set; } = null!;
    }

    [RegisterContentTypeMapping(LegacyType)]
    public sealed class LegacyPage : IContentItemFieldsSource, INoConstant, IReadonlyField, IStaticProperty
    {
        public ContentItemFields SystemFields { get; set; } = null!;
    }

    /// <summary>Implements a schema but is not a content type.</summary>
    public sealed class Unmapped : IListingCard;
}
