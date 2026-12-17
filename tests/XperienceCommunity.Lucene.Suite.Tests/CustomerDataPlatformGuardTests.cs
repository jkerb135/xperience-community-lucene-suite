using CMS.ContactManagement;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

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

    [Fact]
    public void ContactGroupContexts_UnderTheCustomerDataPlatform_AreEmpty_WithoutReadingTheContactOrTheGroups()
    {
        var on = new CountingGroups(cdpEnabled: true);
        Assert.Empty(on.Get());
        Assert.Equal(0, on.Reads);

        // Off: the same lookup runs and returns the group, so the empty result above came from the guard.
        var off = new CountingGroups(cdpEnabled: false);
        Assert.Equal(["vip"], off.Get());
        Assert.Equal(2, off.Reads);
    }

    /// <summary>Contact-group contexts for contact 1 in group "vip", counting reads of the contact and the groups.</summary>
    private sealed class CountingGroups(bool cdpEnabled)
        : SuiteContactGroupContexts(null!, null!, null!, new PassThroughCache(), new CustomerDataPlatformGuard(cdpEnabled), TimeProvider.System, NullLogger<SuiteContactGroupContexts>.Instance)
    {
        /// <summary>Reads of the contact and of its groups.</summary>
        public int Reads { get; private set; }

        protected override int? CurrentContactId()
        {
            Reads++;
            return 1;
        }

        protected override IEnumerable<string> LoadGroups(int contactId)
        {
            Reads++;
            return ["vip"];
        }
    }
}
