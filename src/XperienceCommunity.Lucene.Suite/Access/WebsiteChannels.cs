using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>A website channel as a visitor's request knows it.</summary>
/// <param name="Id">The website channel's ID.</param>
/// <param name="Name">The channel's code name.</param>
internal sealed record WebsiteChannel(int Id, string Name);

/// <summary>Finds a website channel by its code name, which is all an indexed page says about it.</summary>
/// <param name="channels">Kentico's channels.</param>
/// <param name="websiteChannels">Kentico's website channels.</param>
internal class WebsiteChannels(IInfoProvider<ChannelInfo> channels, IInfoProvider<WebsiteChannelInfo> websiteChannels)
{
    /// <summary>Reads a website channel from the database.</summary>
    /// <param name="channelName">The channel's code name; the database ignores its letter case.</param>
    /// <returns>The website channel with its name as Kentico stores it, which filters compare exactly, or null when there is none of that name.</returns>
    public virtual WebsiteChannel? Find(string channelName) =>
        channels.Get().WhereEquals(nameof(ChannelInfo.ChannelName), channelName).TopN(1).FirstOrDefault() is { } channel
        && websiteChannels.Get().WhereEquals(nameof(WebsiteChannelInfo.WebsiteChannelChannelID), channel.ChannelID).TopN(1).FirstOrDefault() is { } website
            ? new WebsiteChannel(website.WebsiteChannelID, channel.ChannelName)
            : null;
}
