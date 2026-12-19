using System.ComponentModel.DataAnnotations;

namespace Heartwood.Features.Burl;

/// <summary>Burl's switch and limits, bound from <c>Heartwood:Burl</c> and checked at startup.</summary>
public sealed class BurlOptions
{
    /// <summary>The configuration section the options are read from.</summary>
    public const string SectionName = "Heartwood:Burl";

    /// <summary>Whether Burl answers and its launcher is shown; it also needs a registered chat client. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Requests one client address may send in a fixed hour before Burl answers 429. Default 20.</summary>
    [Range(1, 10_000)]
    public int MessagesPerHour { get; set; } = 20;

    /// <summary>
    /// Requests all client addresses together may send in a fixed hour before Burl answers 429, which caps the model's cost however many addresses
    /// a client uses. Default 500.
    /// </summary>
    [Range(1, 100_000)]
    public int SiteMessagesPerHour { get; set; } = 500;

    /// <summary>Most characters in one visitor message. Default 500.</summary>
    [Range(1, 2_000)]
    public int MaxMessageLength { get; set; } = 500;

    /// <summary>Most visitor messages in one conversation; the next one is answered with the turn limit status. Default 10.</summary>
    [Range(1, 50)]
    public int MaxTurns { get; set; } = 10;
}
