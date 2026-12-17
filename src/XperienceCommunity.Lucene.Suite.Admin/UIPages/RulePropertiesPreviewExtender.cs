using System.Text.Json;

using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

[assembly: PageExtender(typeof(RulePropertiesPreviewExtender))]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>
/// The commands of the properties preview on the rule create and edit pages: <see cref="RulePropertiesSample"/> rendered and validated
/// through <see cref="RulePropertiesForm"/>. The conditions field shows the preview only in a browser that opted in; nothing is stored.
/// </summary>
internal sealed class RulePropertiesPreviewExtender(IFormItemCollectionProvider formItems, IFormDataBinder binder) : PageExtender<RuleEditPageBase>
{
    /// <summary>The sample's form items holding the given stored values, or its defaults; display only, so read-only viewers get it too.</summary>
    /// <param name="arguments">The stored values, if any.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The form items as Kentico's form change returns them.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<FormChangeResult>> PropertiesPreviewForm(RulePropertiesArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(new FormChangeResult { Items = await new RulePropertiesForm(formItems, binder).Items(typeof(RulePropertiesSample), arguments.Stored, cancellationToken) });

    /// <summary>Validates the posted field values and returns them as stored JSON, or each failing field's error; changes nothing.</summary>
    /// <param name="arguments">The field values by field name.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The stored JSON or the errors.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RULES)]
    public async Task<ICommandResponse<RulePropertiesBinding>> PropertiesPreviewValidate(RulePropertiesArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await new RulePropertiesForm(formItems, binder).Bind(typeof(RulePropertiesSample), arguments.Values ?? [], cancellationToken));
}

/// <summary>Arguments of the properties preview's commands.</summary>
internal sealed class RulePropertiesArguments
{
    /// <summary>Stored values to load into the form items; null for the defaults.</summary>
    public JsonElement? Stored { get; set; }

    /// <summary>Field values to validate, by field name.</summary>
    public Dictionary<string, JsonElement>? Values { get; set; }
}
