using CMS.ContactManagement;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Activities;

namespace XperienceCommunity.Lucene.Suite.Tests;

// Kentico's customer data platform options are a preview API.
#pragma warning disable KXE0006

public sealed class CustomerDataPlatformGuardTests
{
    [Fact]
    public void NothingConfigured_ReportsOff()
    {
        Assert.False(CustomerDataPlatformGuard.Create(new ServiceCollection().BuildServiceProvider()).Enabled);
        Assert.False(CustomerDataPlatformGuard.Create(new ServiceCollection().AddOptions().BuildServiceProvider()).Enabled);
    }

    [Fact]
    public void EnabledByTheHost_ReportsOn()
    {
        var services = new ServiceCollection()
            .Configure<CustomerDataPlatformOptions>(o => o.Enabled = true)
            .BuildServiceProvider();

        Assert.True(CustomerDataPlatformGuard.Create(services).Enabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddLuceneSuite_RegistersTheGuard_OnKenticosSwitch(bool enabled)
    {
        var services = new ServiceCollection()
            .Configure<CustomerDataPlatformOptions>(o => o.Enabled = enabled)
            .AddLuceneSuite()
            .BuildServiceProvider();

        Assert.Equal(enabled, services.GetRequiredService<CustomerDataPlatformGuard>().Enabled);
    }
}
