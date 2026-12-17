using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

namespace XperienceCommunity.Lucene.Suite.Admin.AbTesting;

/// <summary>Client properties of <see cref="TestStatusFormComponent"/>.</summary>
public sealed class TestStatusClientProperties : FormComponentClientProperties<string>
{
    /// <summary>The test's status: Draft, Running, Stopped or Applied; null on the create page, where the bar shows nothing.</summary>
    public string? TestStatus { get; set; }

    /// <summary>The status as editors read it, such as "Applied: B".</summary>
    public string StatusLabel { get; set; } = string.Empty;

    /// <summary>The status's dates, such as "Running since 2026-12-02 09:14 (UTC)"; null for a Draft.</summary>
    public string? Dates { get; set; }

    /// <summary>What ending did, for a stopped or applied test; null otherwise.</summary>
    public string? Ended { get; set; }

    /// <summary>Why a Draft can't start or a running test isn't splitting visitors (its stored variants aren't valid); null otherwise.</summary>
    public string? Alert { get; set; }

    /// <summary>The test's name, for the Start and Stop dialogs.</summary>
    public string TestName { get; set; } = string.Empty;

    /// <summary>The Start dialog's text: who is split, what locks.</summary>
    public string StartText { get; set; } = string.Empty;

    /// <summary>The version the page loaded, sent back with Start and Stop.</summary>
    public string? Version { get; set; }

    /// <summary>Admin-root-relative path of the test's Results page.</summary>
    public string? ResultsPath { get; set; }

    /// <summary>Whether the user may manage tests (Site search → Manage A/B tests); only enables the buttons, the commands check it again.</summary>
    public bool CanManage { get; set; }

    /// <summary>Whether the variants change index settings or the ranking method and the user lacks Manage index settings; only disables Start.</summary>
    public bool LacksIndexSettings { get; set; }

    /// <summary>Whether the variants turn rules off or on and the user lacks Manage rules; only disables Start.</summary>
    public bool LacksRules { get; set; }

    /// <summary>The Delete dialog's headline, naming the test.</summary>
    public string DeleteTitle { get; set; } = string.Empty;

    /// <summary>The Delete dialog's text: what goes with the test and what stays.</summary>
    public string DeleteText { get; set; } = string.Empty;

    /// <summary>Whether the last save was refused because someone else changed the test.</summary>
    public bool Conflict { get; set; }
}

/// <summary>Display only: the test's status and dates, Start, Stop and Open results, and their messages, above the test form; never stored.</summary>
[ComponentAttribute(typeof(TestStatusComponentAttribute))]
public sealed class TestStatusFormComponent : FormComponent<TestStatusClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/TestStatus";

    /// <summary>What the bar shows; set by the test edit pages.</summary>
    internal TestStatusClientProperties Bar { get; set; } = new();

    /// <summary>Set by the test edit pages when a save was refused because someone else changed the test.</summary>
    internal bool Conflict { get; set; }

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(TestStatusClientProperties clientProperties)
    {
        clientProperties.TestStatus = Bar.TestStatus;
        clientProperties.StatusLabel = Bar.StatusLabel;
        clientProperties.Dates = Bar.Dates;
        clientProperties.Ended = Bar.Ended;
        clientProperties.Alert = Bar.Alert;
        clientProperties.TestName = Bar.TestName;
        clientProperties.StartText = Bar.StartText;
        clientProperties.Version = Bar.Version;
        clientProperties.ResultsPath = Bar.ResultsPath;
        clientProperties.CanManage = Bar.CanManage;
        clientProperties.LacksIndexSettings = Bar.LacksIndexSettings;
        clientProperties.LacksRules = Bar.LacksRules;
        clientProperties.DeleteTitle = Bar.DeleteTitle;
        clientProperties.DeleteText = Bar.DeleteText;
        clientProperties.Conflict = Conflict;
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Shows the property with <see cref="TestStatusFormComponent"/>.</summary>
public sealed class TestStatusComponentAttribute : FormComponentAttribute;
