using CMS.Base;

using Microsoft.Extensions.DependencyInjection;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>
/// Reports whether Kentico runs in read-only mode, where every database write is refused (zero-downtime SaaS deployments,
/// private-cloud read-only instances). Asked on every use, since Kentico can switch the mode while the application runs.
/// </summary>
/// <param name="isReadOnly">Answers whether the application is read-only right now.</param>
internal sealed class ReadOnlyModeGuard(Func<bool> isReadOnly)
{
    /// <summary>True while the application runs in read-only mode.</summary>
    public bool IsReadOnly => isReadOnly();

    /// <summary>Reads Kentico's <see cref="IReadOnlyModeProvider"/>.</summary>
    /// <exception cref="InvalidOperationException">When Kentico's services are not registered.</exception>
    public static ReadOnlyModeGuard Create(IServiceProvider services)
    {
        var provider = services.GetRequiredService<IReadOnlyModeProvider>();
        return new(() => provider.IsReadOnly);
    }
}
