using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Resources;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;

/// <summary>The site's resource for the Suite's strings, registered by AddLuceneSuiteStrings.</summary>
/// <param name="Type">The site's marker type, whose resources the host's <see cref="IStringLocalizerFactory"/> finds.</param>
internal sealed record SuiteSiteResource(Type Type);

/// <summary>
/// The default <c>IStringLocalizer&lt;LuceneSuiteStrings&gt;</c>: the strings of the site's resource (AddLuceneSuiteStrings) for
/// <see cref="CultureInfo.CurrentUICulture"/> and its parent cultures, never the invariant culture; every key is not found without a site
/// resource, so <see cref="LuceneSuiteText"/> uses the shipped English. On the first use of a culture with site strings, logs once which
/// shipped keys the culture's set lacks.
/// </summary>
internal sealed class SuiteSiteStringLocalizer : IStringLocalizer<LuceneSuiteStrings>
{
    private readonly Lazy<IStringLocalizer?> site;
    private readonly ILogger<SuiteSiteStringLocalizer> logger;

    /// <summary>Each culture's own site strings, without parent cultures, by culture name.</summary>
    private readonly ConcurrentDictionary<string, FrozenDictionary<string, string>> sets = new(StringComparer.Ordinal);

    /// <summary>The cultures whose missing keys were checked, by culture name.</summary>
    private readonly ConcurrentDictionary<string, bool> checkedCultures = new(StringComparer.Ordinal);

    /// <summary>Creates the localizer; the site's resource is opened on first use.</summary>
    /// <param name="services">The root services: the site resource and the host's localizer factory.</param>
    /// <param name="logger">Receives the missing-key warning of each culture.</param>
    public SuiteSiteStringLocalizer(IServiceProvider services, ILogger<SuiteSiteStringLocalizer> logger)
    {
        this.logger = logger;
        site = new(() => services.GetService<SuiteSiteResource>() is { } resource
            ? services.GetRequiredService<IStringLocalizerFactory>().Create(resource.Type)
            : null);
    }

    /// <inheritdoc/>
    public LocalizedString this[string name]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(name);
            var culture = CultureInfo.CurrentUICulture;
            CheckMissing(culture);
            return Chain(culture).Select(step => Set(step).GetValueOrDefault(name)).FirstOrDefault(value => value is not null) is { } value
                ? new LocalizedString(name, value, resourceNotFound: false)
                : new LocalizedString(name, name, resourceNotFound: true);
        }
    }

    /// <inheritdoc/>
    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var found = this[name];
            return found.ResourceNotFound ? found : new LocalizedString(name, string.Format(CultureInfo.CurrentCulture, found.Value, arguments), resourceNotFound: false);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        var cultures = includeParentCultures ? Chain(CultureInfo.CurrentUICulture) : [CultureInfo.CurrentUICulture];
        return cultures.SelectMany(culture => Set(culture))
            .DistinctBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => new LocalizedString(entry.Key, entry.Value, resourceNotFound: false))
            .ToList();
    }

    /// <summary>A culture and its parents, without the invariant culture.</summary>
    /// <param name="culture">The culture.</param>
    /// <returns>The cultures, most specific first.</returns>
    private static List<CultureInfo> Chain(CultureInfo culture)
    {
        var chain = new List<CultureInfo>();
        for (var current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            chain.Add(current);
        }

        return chain;
    }

    /// <summary>The site's strings of exactly <paramref name="culture"/>, read once.</summary>
    /// <param name="culture">The culture.</param>
    /// <returns>The strings; empty without a site resource or a resource set for the culture.</returns>
    private FrozenDictionary<string, string> Set(CultureInfo culture) => sets.GetOrAdd(culture.Name, _ =>
    {
        if (site.Value is not { } localizer)
        {
            return FrozenDictionary<string, string>.Empty;
        }

        // The host's localizer reads the current UI culture, so the culture is set while its own strings are read.
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = culture;
        try
        {
            return localizer.GetAllStrings(includeParentCultures: false).ToFrozenDictionary(entry => entry.Name, entry => entry.Value, StringComparer.Ordinal);
        }
        catch (MissingManifestResourceException)
        {
            return FrozenDictionary<string, string>.Empty;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    });

    /// <summary>
    /// On the first use of <paramref name="culture"/>, when the site has strings for it and it is not English, logs one warning listing the
    /// shipped keys its set and parent sets lack; plural keys count for the categories the culture's language uses.
    /// </summary>
    /// <param name="culture">The culture.</param>
    private void CheckMissing(CultureInfo culture)
    {
        if (!checkedCultures.TryAdd(culture.Name, true) || LuceneSuiteText.IsEnglish(culture))
        {
            return;
        }

        var present = Chain(culture).SelectMany(step => Set(step).Keys).ToHashSet(StringComparer.Ordinal);
        if (present.Count == 0)
        {
            return;
        }

        var plurals = LuceneSuiteStringKeys.Plurals.Select(key => key + ".").ToArray();
        var required = LuceneSuiteStrings.ShippedKeys.Where(key => !plurals.Any(plural => key.StartsWith(plural, StringComparison.Ordinal)))
            .Concat(LuceneSuiteStringKeys.Plurals.SelectMany(key => SuitePluralRules.Categories(culture).Select(category => $"{key}.{category}")));
        string[] missing = [.. required.Where(key => !present.Contains(key)).Order(StringComparer.Ordinal)];
        if (missing.Length > 0)
        {
            logger.LogWarning("Lucene Suite site strings for culture {Culture} lack {Count} keys, which fall back to the site default language or the shipped English: {Keys}", culture.Name, missing.Length, string.Join(", ", missing));
        }
    }
}
