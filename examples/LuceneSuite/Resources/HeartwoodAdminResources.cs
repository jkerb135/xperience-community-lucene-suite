using CMS.Base;
using CMS.Localization;

using Heartwood.Resources;

// English admin strings of Heartwood's rule condition and action and its ranking method, resolved in their {$heartwood.*$} expressions.
[assembly: RegisterLocalizationResource(typeof(HeartwoodAdminResources), LocalizationTarget.Server, SystemContext.SYSTEM_CULTURE_NAME)]

namespace Heartwood.Resources;

/// <summary>Names the store's admin resource file, <c>HeartwoodAdminResources.resx</c>, for Kentico's localization.</summary>
public sealed class HeartwoodAdminResources;
