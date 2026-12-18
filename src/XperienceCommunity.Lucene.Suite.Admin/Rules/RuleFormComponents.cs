using System.Globalization;

using CMS.ContactManagement;
using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;
using CMS.Membership.Internal;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>Client properties of the conditions component: the limits the client enforces on "Add".</summary>
public sealed class RuleJsonClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Most conditions per rule.</summary>
    public int MaxConditions { get; set; } = RuleLimits.Conditions;

    /// <summary>Most contact groups per condition.</summary>
    public int MaxContactGroups { get; set; } = RuleLimits.ContactGroups;

    /// <summary>Most member roles per condition.</summary>
    public int MaxMemberRoles { get; set; } = RuleLimits.MemberRoles;
}

/// <summary>Errors of a field's JSON, as returned by the edit pages' validation commands.</summary>
/// <param name="Errors">Errors with JSON paths such as <c>conditions[1].facets[0].value</c>.</param>
public sealed record RuleJsonValidationResult(IReadOnlyList<RuleError> Errors);

/// <summary>Arguments of the rule edit pages' ValidateSection command.</summary>
public sealed class RuleJsonValidationArguments
{
    /// <summary>The field's section: Conditions or Actions.</summary>
    public string? Section { get; set; }

    /// <summary>The component's current JSON.</summary>
    public string? Value { get; set; }
}

/// <summary>Editor of a rule's conditions in the grouped shape, with contact groups, member roles and the index's facet values to pick from.</summary>
[ComponentAttribute(typeof(RuleConditionsComponentAttribute))]
public sealed class RuleConditionsFormComponent(
    ILocalizationService localizationService,
    ILuceneIndexManager indexManager,
    ISuiteSearchService searchService,
    IInfoProvider<ContactGroupInfo> contactGroups,
    IAuthenticatedUserAccessor userAccessor,
    IApplicationPermissionEvaluator permissionEvaluator,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : FormComponent<FormComponentProperties, RuleJsonClientProperties, string>(localizationService)
{
    /// <summary>The facet value picker's answer to a failed read.</summary>
    internal static string FacetValuesError => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.facetvaluesfailed");

    /// <summary>The page's bound index; set by the rule edit pages on every request, never by the client.</summary>
    internal int IndexIdentifier { get; set; }

    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/RuleConditions";

    /// <summary>Contact groups offered to pick from; none unless the user may view Kentico's Contact groups application, and none under the customer data platform.</summary>
    [FormComponentCommand]
    public async Task<ICommandResponse<QueryTesterContactGroups>> ContactGroups() =>
        ResponseFrom(await ContactGroupAccess.Get(serviceProvider.GetRequiredService<CustomerDataPlatformGuard>(), userAccessor, permissionEvaluator, contactGroups));

    /// <summary>Member roles offered to pick from; none unless the user may view Kentico's Members application.</summary>
    [FormComponentCommand]
    public async Task<ICommandResponse<RuleMemberRoleChoices>> MemberRoles() =>
        ResponseFrom(await MemberRoleAccess.Get(userAccessor, permissionEvaluator, serviceProvider.GetRequiredService<IInfoProvider<MemberRoleInfo>>()));

    /// <summary>The page's index's facet dimensions and values with their own counts; an error message instead of an exception.</summary>
    [FormComponentCommand]
    public Task<ICommandResponse<RuleFacetValuesResult>> FacetValues()
    {
        string? indexName = IndexIdentifier > 0 ? indexManager.GetIndex(IndexIdentifier)?.IndexName : null;
        if (indexName is null)
        {
            return Task.FromResult(ResponseFrom(new RuleFacetValuesResult { Error = RuleActionsFormComponent.IndexMissingMessage }));
        }

        try
        {
            return Task.FromResult(ResponseFrom(new RuleFacetValuesResult { Facets = searchService.Search(FacetValuesRequest(indexName)).Facets }));
        }
        catch (Exception exception)
        {
            eventLog.LogException("LuceneSuite", "RULE_FACET_VALUES", exception);
            return Task.FromResult(ResponseFrom(new RuleFacetValuesResult { Error = FacetValuesError }));
        }
    }

    /// <summary>An empty query with rules, synonyms and analytics off, so the counts are the index's own.</summary>
    internal static SuiteSearchRequest FacetValuesRequest(string indexName) => new()
    {
        IndexName = indexName,
        Query = string.Empty,
        PageSize = 1,
        ApplyRules = false,
        ApplySynonyms = false,
        TrackAnalytics = false,
        IsAdminSearch = true,
    };
}

/// <summary>Result of the conditions component's FacetValues command.</summary>
public sealed class RuleFacetValuesResult
{
    /// <summary>Dimensions with their top values and counts; empty for a non-faceted index.</summary>
    public IReadOnlyList<SuiteFacet> Facets { get; init; } = [];

    /// <summary>Why nothing was loaded, or null.</summary>
    public string? Error { get; init; }
}

/// <summary>Result of the rule edit pages' IndexFields command.</summary>
/// <param name="Fields">The index's field names, ordinal-sorted; empty for an empty, unreadable or missing index.</param>
/// <param name="Readable">False when the index could not be read, so the editor asks for the field name instead.</param>
public sealed record RuleIndexFieldsResult(IReadOnlyList<string> Fields, bool Readable);

/// <summary>Display-only status of the edited rule, worked out on the server like the rules listing; never stored.</summary>
[ComponentAttribute(typeof(RuleStatusComponentAttribute))]
public sealed class RuleStatusFormComponent : FormComponent<RuleStatusClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/RuleStatus";

    /// <summary>Set by the rule edit page when a save was refused because someone else changed the rule.</summary>
    internal bool Conflict { get; set; }

    /// <summary>What the running test does with the rule; set by the rule edit page.</summary>
    internal IReadOnlyList<string> InTest { get; set; } = [];

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(RuleStatusClientProperties clientProperties)
    {
        clientProperties.Conflict = Conflict;
        clientProperties.InTest = InTest;
        return base.ConfigureClientProperties(clientProperties);
    }

    /// <summary>What a running test's variants do with a rule, as the rule form's callout says it.</summary>
    /// <param name="changes">Each variant's change of the rule.</param>
    /// <returns>One line per change: "Variant B of "{test}" turns this rule off for its visitors while the test runs."</returns>
    internal static IReadOnlyList<string> InTestLines(IEnumerable<TestRuleChange> changes) => [.. changes.Select(change => LuceneSuiteAdminResources.Format(
        change.TurnsOn ? "lucenesuite.admin.rules.intest.on" : "lucenesuite.admin.rules.intest.off",
        change.VariantKey.ToUpperInvariant(),
        change.TestName))];

    internal static RuleStatusResult Describe(bool enabled, DateTime? fromUtc, DateTime? untilUtc, DateTime nowUtc)
    {
        var status = RuleListing.Of(enabled, fromUtc, untilUtc, nowUtc);
        return new RuleStatusResult
        {
            Status = status.ToString(),
            Detail = status switch
            {
                RuleStatus.Active => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.status.active.detail"),
                RuleStatus.Scheduled => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.status.scheduled.detail", RuleListing.Date(fromUtc)),
                RuleStatus.Expired => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.status.expired.detail", RuleListing.Date(untilUtc)),
                _ => null,
            },
        };
    }

    /// <summary>A form date as a UTC instant.</summary>
    /// <param name="value">ISO 8601 date; without an offset it is in the server's local time, as Kentico reads it when saving.</param>
    /// <param name="serverZone">Time zone of a date without an offset; null is this machine's.</param>
    /// <returns>The instant, or null for an empty or unreadable value.</returns>
    internal static DateTime? ParseUtc(string? value, TimeZoneInfo? serverZone = null) =>
        !DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) ? null
        : date.Kind == DateTimeKind.Unspecified ? ServerTime.ToUtc(date, serverZone)
        : date.ToUniversalTime();
}

/// <summary>Arguments of the rule edit pages' RuleStatus command: the form's current values as the client holds them.</summary>
public sealed class RuleStatusArguments
{
    /// <summary>Whether the rule is enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Valid from as an ISO 8601 string; empty for none.</summary>
    public string? ValidFromUtc { get; set; }

    /// <summary>Valid until as an ISO 8601 string; empty for none.</summary>
    public string? ValidUntilUtc { get; set; }
}

/// <summary>Result of the RuleStatus command.</summary>
public sealed class RuleStatusResult
{
    /// <summary>Active, Scheduled, Expired or Disabled.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>What the status means for this rule, or null.</summary>
    public string? Detail { get; init; }
}

/// <summary>Carries a value through the form without rendering anything.</summary>
[ComponentAttribute(typeof(RuleHiddenComponentAttribute))]
public sealed class RuleHiddenFormComponent : FormComponent<RuleHiddenClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/RuleHidden";
}

/// <summary>Client properties of <see cref="RuleHiddenFormComponent"/>.</summary>
public sealed class RuleHiddenClientProperties : FormComponentClientProperties<string>;

/// <summary>Client properties of <see cref="RuleStatusFormComponent"/>.</summary>
public sealed class RuleStatusClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Whether the last save was refused because someone else changed the rule.</summary>
    public bool Conflict { get; set; }

    /// <summary>What the index's running test does with this rule, one line per variant that changes it; empty when no running test does.</summary>
    public IReadOnlyList<string> InTest { get; set; } = [];
}

/// <summary>Edits the property with <see cref="RuleConditionsFormComponent"/>.</summary>
public sealed class RuleConditionsComponentAttribute : FormComponentAttribute;

/// <summary>Carries the property with <see cref="RuleHiddenFormComponent"/>.</summary>
public sealed class RuleHiddenComponentAttribute : FormComponentAttribute;

/// <summary>Shows the property with <see cref="RuleStatusFormComponent"/>.</summary>
public sealed class RuleStatusComponentAttribute : FormComponentAttribute;

/// <summary>Client properties of the server-only rules below.</summary>
public sealed class ServerValidatedClientProperties : ValidationRuleClientProperties;

/// <summary>
/// Validates one section of the rule JSON with <see cref="RuleSerializer"/> on the server, developers' settings included with their types' form
/// rules, so a save with such an error marks the field and the editor shows the error on its condition or action.
/// </summary>
/// <param name="services">Resolves the registered rule types and Kentico's form engine.</param>
[ValidationRuleAttribute(typeof(RuleJsonValidationRuleAttribute))]
public sealed class RuleJsonValidationRule(IServiceProvider services) : ValidationRule<RuleJsonValidationRuleProperties, ServerValidatedClientProperties, string>
{
    /// <summary>A client rule that always passes: these rules are evaluated on the server only.</summary>
    internal const string ServerOnlyClientRule = "@xperience-community/lucene-suite/ServerValidatedValidationRule";

    /// <inheritdoc />
    public override string ClientRuleName => ServerOnlyClientRule;

    /// <inheritdoc />
    public override async Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider)
    {
        var errors = await RuleSectionValidator.ValidateWithSettings(Properties.Section, value, services, CancellationToken.None);
        return await (errors.Count == 0
            ? ValidationResult.SuccessResult()
            : ValidationResult.FailResult(Message(Properties.Section, errors)));
    }

    // The structured components show each error on its control and the field-level message only summarizes, except for errors of the whole
    // actions list (such as no actions), which no control shows.
    internal static string Message(RuleJsonSection section, IReadOnlyList<RuleError> errors) => section switch
    {
        RuleJsonSection.Actions when errors.All(error => error.Path == "actions") => string.Join(" ", errors.Select(LuceneSuiteAdminResources.Message)),
        _ => errors.Count == 1 ? LuceneSuiteAdminResources.Get("lucenesuite.admin.common.fixproblems.one") : LuceneSuiteAdminResources.Format("lucenesuite.admin.common.fixproblems.other", errors.Count),
    };
}

/// <summary>Properties of <see cref="RuleJsonValidationRule"/>.</summary>
public sealed class RuleJsonValidationRuleProperties : ValidationRuleProperties
{
    /// <summary>The section the field holds.</summary>
    public RuleJsonSection Section { get; set; }

    /// <inheritdoc />
    public override string GetDescriptionText(ILocalizationService localizationService) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.validation.json");
}

/// <summary>Applies <see cref="RuleJsonValidationRule"/> to a model property.</summary>
/// <param name="section">The section the property holds.</param>
public sealed class RuleJsonValidationRuleAttribute(RuleJsonSection section) : ValidationRuleAttribute
{
    /// <summary>The section the property holds.</summary>
    public RuleJsonSection Section { get; } = section;
}

/// <summary>Requires Valid until to be later than Valid from.</summary>
[ValidationRuleAttribute(typeof(RuleValidityValidationRuleAttribute))]
public sealed class RuleValidityValidationRule : ValidationRule<RuleValidityValidationRuleProperties, ServerValidatedClientProperties, DateTime?>
{
    /// <inheritdoc />
    public override string ClientRuleName => RuleJsonValidationRule.ServerOnlyClientRule;

    /// <inheritdoc />
    public override Task<ValidationResult> Validate(DateTime? value, IFormFieldValueProvider formFieldValueProvider)
    {
        bool valid = value is null
            || !formFieldValueProvider.TryGet<DateTime?>(nameof(RuleEditModel.ValidFrom), out var from)
            || from is null
            || from < value;
        return valid ? ValidationResult.SuccessResult() : ValidationResult.FailResult(LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.validation.validity"));
    }
}

/// <summary>Properties of <see cref="RuleValidityValidationRule"/>.</summary>
public sealed class RuleValidityValidationRuleProperties : ValidationRuleProperties
{
    /// <inheritdoc />
    public override string GetDescriptionText(ILocalizationService localizationService) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.validation.validity.description");
}

/// <summary>Applies <see cref="RuleValidityValidationRule"/> to a model property.</summary>
public sealed class RuleValidityValidationRuleAttribute : ValidationRuleAttribute;
