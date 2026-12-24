using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

namespace XperienceCommunity.Lucene.Suite.Admin.Publishing;

/// <summary>
/// Display only, at the top of the edit form of a rule, synonym, stopword set or curated suggestion: its publish status badge with its dates.
/// The publish actions are in the page's toolbar (<see cref="PublishEditTemplateAction"/>). Never stored.
/// </summary>
[ComponentAttribute(typeof(PublishStatusComponentAttribute))]
public sealed class PublishStatusFormComponent : FormComponent<PublishStatusClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/PublishStatus";

    /// <summary>What the bar shows; set by the edit page through <see cref="Configure"/>.</summary>
    internal PublishStatusClientProperties Bar { get; set; } = new();

    /// <summary>Set by the rule edit page when a save was refused because someone else changed the rule.</summary>
    internal bool Conflict { get; set; }

    /// <summary>What the index's running A/B test does with the rule, one line per variant; set by the rule edit page.</summary>
    internal IReadOnlyList<string> Notices { get; set; } = [];

    /// <summary>Gives the form's status line the edited item.</summary>
    /// <param name="items">The form's items.</param>
    /// <param name="item">The stored item; null on the create page.</param>
    /// <param name="nowUtc">The moment the status is worked out for.</param>
    internal static void Configure(IEnumerable<IFormItem> items, IPublishable? item, DateTime nowUtc)
    {
        foreach (var status in items.OfType<PublishStatusFormComponent>())
        {
            var publication = item?.Publication() ?? Publication.Draft;
            status.Bar = new PublishStatusClientProperties
            {
                Status = publication.StatusAt(nowUtc).ToString(),
                FromUtc = Iso(publication.FromUtc),
                UntilUtc = Iso(publication.UntilUtc),
                IsNew = item is null,
            };
        }
    }

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(PublishStatusClientProperties clientProperties)
    {
        clientProperties.Status = Bar.Status;
        clientProperties.FromUtc = Bar.FromUtc;
        clientProperties.UntilUtc = Bar.UntilUtc;
        clientProperties.IsNew = Bar.IsNew;
        clientProperties.Conflict = Conflict;
        clientProperties.Notices = Notices;
        return base.ConfigureClientProperties(clientProperties);
    }

    /// <summary>A UTC instant in the round-trip format, which the browser reads as UTC.</summary>
    /// <param name="utc">The instant; null stays null.</param>
    internal static string? Iso(DateTime? utc) => utc is { } date ? DateTime.SpecifyKind(date, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture) : null;
}

/// <summary>Client properties of <see cref="PublishStatusFormComponent"/>.</summary>
public sealed class PublishStatusClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Draft, Scheduled, Published or Unpublished, now.</summary>
    public string Status { get; set; } = nameof(PublishStatus.Draft);

    /// <summary>When the item went or goes live, as a UTC ISO 8601 instant; null for a draft.</summary>
    public string? FromUtc { get; set; }

    /// <summary>When the item stopped or stops being live, as a UTC ISO 8601 instant; null while it stays live.</summary>
    public string? UntilUtc { get; set; }

    /// <summary>Whether the page creates the item, which can be published once saved.</summary>
    public bool IsNew { get; set; }

    /// <summary>Whether the last save was refused because someone else changed the item.</summary>
    public bool Conflict { get; set; }

    /// <summary>Lines shown in a tip above the bar, such as what a running A/B test does with a rule.</summary>
    public IReadOnlyList<string> Notices { get; set; } = [];
}

/// <summary>Shows the property with <see cref="PublishStatusFormComponent"/>.</summary>
public sealed class PublishStatusComponentAttribute : FormComponentAttribute;
