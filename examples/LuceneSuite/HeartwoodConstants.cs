namespace LuceneSuiteExample;

/// <summary>Names shared by the sample's content model, routing and search registration.</summary>
public static class HeartwoodConstants
{
    /// <summary>Code name of the website channel the storefront runs on.</summary>
    public const string ChannelName = "Heartwood";

    /// <summary>Content language of every page and item.</summary>
    public const string LanguageName = "en";

    /// <summary>Page types edited with Page Builder (home and search landing pages).</summary>
    public static readonly string[] PageBuilderContentTypes = ["Heartwood.LandingPage"];
}
