using CMS.ContactManagement;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace XperienceCommunity.Lucene.Suite.Activities;

/// <summary>
/// Reports whether the host enabled Kentico's customer data platform, which does not support custom activities.
/// The switch is Kentico's preview <c>CustomerDataPlatformOptions</c>; it is set at startup and cannot be turned off.
/// </summary>
/// <param name="enabled">Whether the customer data platform is enabled.</param>
internal sealed class CustomerDataPlatformGuard(bool enabled)
{
    /// <summary>True when the customer data platform is enabled; false when the host never configured it.</summary>
    public bool Enabled { get; } = enabled;

    /// <summary>Reads Kentico's customer data platform switch once; reports off when its options are not registered.</summary>
    public static CustomerDataPlatformGuard Create(IServiceProvider services) =>
#pragma warning disable KXE0006 // Kentico's customer data platform options are a preview API.
        new(services.GetService<IOptions<CustomerDataPlatformOptions>>()?.Value.Enabled == true);
#pragma warning restore KXE0006
}
