using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Ranking;

namespace XperienceCommunity.Lucene.Suite.Admin.IndexSettings;

/// <summary>A ranking method as the admin offers it.</summary>
/// <param name="Identifier">The identifier stored; empty for the standard ranking, which stores none.</param>
/// <param name="Name">The method's name in the editor's admin language.</param>
/// <param name="Description">What the method does, or null.</param>
public sealed record RankingMethodOption(string Identifier, string Name, string? Description)
{
    /// <summary>The registered ranking methods as the admin offers them: the standard ranking first (empty identifier), the others by name.</summary>
    /// <param name="registry">The registered ranking methods.</param>
    /// <returns>The options.</returns>
    internal static IReadOnlyList<RankingMethodOption> Of(RankingMethodRegistry registry)
    {
        // The Suite always registers its standard ranking.
        var standard = registry.Find(StandardRankingMethod.Identifier)!;
        return [
            new RankingMethodOption(string.Empty, LuceneSuiteAdminResources.Localize(standard.DisplayName), standard.Description is { } description ? LuceneSuiteAdminResources.Localize(description) : null),
            .. registry.Registrations
                .Where(method => !string.Equals(method.Identifier, StandardRankingMethod.Identifier, StringComparison.OrdinalIgnoreCase))
                .Select(method => new RankingMethodOption(
                    method.Identifier,
                    LuceneSuiteAdminResources.Localize(method.DisplayName),
                    method.Description is { } text ? LuceneSuiteAdminResources.Localize(text) : null))
                .OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
    }
}

/// <summary>Client properties of <see cref="RankingMethodFormComponent"/>.</summary>
public sealed class RankingMethodClientProperties : FormComponentClientProperties<string>
{
    /// <summary>The registered ranking methods, the standard ranking first.</summary>
    public IReadOnlyList<RankingMethodOption> Methods { get; set; } = [];

    /// <summary>Why the stored method can't be used (it is no longer registered); null when it can.</summary>
    public string? Error { get; set; }
}

/// <summary>Picks an index's ranking method from the registered ones; the value is the method's identifier, empty for the standard ranking.</summary>
[ComponentAttribute(typeof(RankingMethodComponentAttribute))]
public sealed class RankingMethodFormComponent : FormComponent<RankingMethodClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/RankingMethod";

    /// <summary>The registered methods; set by the index settings page.</summary>
    internal IReadOnlyList<RankingMethodOption> Methods { get; set; } = [];

    /// <summary>The stored method's problem, or null; set by the index settings page.</summary>
    internal string? Error { get; set; }

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(RankingMethodClientProperties clientProperties)
    {
        clientProperties.Methods = Methods;
        clientProperties.Error = Error;
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Edits the property with <see cref="RankingMethodFormComponent"/>.</summary>
public sealed class RankingMethodComponentAttribute : FormComponentAttribute;
