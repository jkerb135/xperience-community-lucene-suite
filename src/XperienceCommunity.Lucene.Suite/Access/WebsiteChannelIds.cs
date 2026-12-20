using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>Finds a website channel by its code name, which is all an indexed page says about it.</summary>
/// <param name="channels">Kentico's channels.</param>
/// <param name="websiteChannels">Kentico's website channels.</param>
internal class WebsiteChannelIds(IInfoProvider<ChannelInfo> channels, IInfoProvider<WebsiteChannelInfo> websiteChannels)
{
    /// <summary>Reads the ID of a website channel from the database.</summary>
    /// <param name="channelName">The channel's code name.</param>
    /// <returns>The website channel's ID, or null when no website channel has that name.</returns>
    public virtual int? Find(string channelName) =>
        channels.Get().WhereEquals(nameof(ChannelInfo.ChannelName), channelName).TopN(1).FirstOrDefault() is { } channel
            ? websiteChannels.Get().WhereEquals(nameof(WebsiteChannelInfo.WebsiteChannelChannelID), channel.ChannelID).TopN(1).FirstOrDefault()?.WebsiteChannelID
            : null;
}
