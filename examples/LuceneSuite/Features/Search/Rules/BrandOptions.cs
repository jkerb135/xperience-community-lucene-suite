using Kentico.Xperience.Admin.Base.FormAnnotations;

namespace Heartwood.Features.Search.Rules;

/// <summary>The options of <see cref="FeatureBrandProperties.Brand"/>: Heartwood's five brands, as the catalog's products name them.</summary>
public sealed class BrandOptions : IDropDownOptionsProvider
{
    /// <summary>The brands, alphabetically.</summary>
    private static readonly string[] Brands = ["Burlwood Works", "Copperleaf Finishing", "Heartwood House", "Ironbark Tool Co.", "Stillwater Lathe"];

    /// <summary>One option per brand, with the brand name as both value and text.</summary>
    /// <returns>The five options.</returns>
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult(Brands.Select(brand => new DropDownOptionItem { Value = brand, Text = brand }));
}
