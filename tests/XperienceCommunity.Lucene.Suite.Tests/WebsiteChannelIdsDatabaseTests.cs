using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Access;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Finding the website channel of an indexed page in the test database; only reads.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WebsiteChannelIdsDatabaseTests
{
    // Bug: a page's channel is not found, so no filter by channel lets any page be embedded, or the ID is the channel's instead of the website
    // channel's, or an email channel passes for a website channel.
    [DatabaseFact]
    public void Find_GivesTheWebsiteChannelsId_AndNothingForAnyOtherName()
    {
        var channels = Ids();

        foreach (var website in KenticoServices.Value.GetRequiredService<IInfoProvider<WebsiteChannelInfo>>().Get().ToList())
        {
            Assert.Equal(website.WebsiteChannelID, channels.Find(Channels().Single(channel => channel.ChannelID == website.WebsiteChannelChannelID).ChannelName));
        }

        Assert.NotNull(channels.Find(Channels().First(channel => channel.ChannelType == ChannelType.Website).ChannelName));
        Assert.All(Channels().Where(channel => channel.ChannelType != ChannelType.Website), channel => Assert.Null(channels.Find(channel.ChannelName)));
        Assert.Null(channels.Find("LuceneSuiteNoSuchChannel"));
    }

    // Bug: a filter that reads Kentico objects is refused while documents are indexed, because Kentico's own data access asks the request for
    // something it treats as optional.
    [DatabaseFact]
    public void AFilter_CanReadKenticoObjects_WhileADocumentIsIndexed()
    {
        var accessor = KenticoServices.Value.GetRequiredService<IHttpContextAccessor>();
        string name = Channels().First(channel => channel.ChannelType == ChannelType.Website).ChannelName;
        using var services = new ServiceCollection().AddSingleton(accessor).AddSingleton(TestAccess.KenticoChannel(accessor)).AddSingleton(Ids()).BuildServiceProvider();
        (int Read, string Name) seen = default;

        AnonymousVisitor.Run(accessor, new RequestlessVisitor(name), services, () =>
            seen = (Channels().Count, services.GetRequiredService<IWebsiteChannelContext>().WebsiteChannelName));

        Assert.Equal((Channels().Count, name), seen);
    }

    private static List<ChannelInfo> Channels() => [.. KenticoServices.Value.GetRequiredService<IInfoProvider<ChannelInfo>>().Get()];

    private static WebsiteChannelIds Ids() => new(
        KenticoServices.Value.GetRequiredService<IInfoProvider<ChannelInfo>>(), KenticoServices.Value.GetRequiredService<IInfoProvider<WebsiteChannelInfo>>());
}
