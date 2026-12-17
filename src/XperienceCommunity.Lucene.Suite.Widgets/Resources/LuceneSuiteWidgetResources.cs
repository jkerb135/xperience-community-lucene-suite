using CMS.Base;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Widgets.Resources;

// The widgets' admin strings in English, the fallback for every admin UI language.
[assembly: RegisterLocalizationResource(typeof(LuceneSuiteWidgetResources), LocalizationTarget.Builder, SystemContext.SYSTEM_CULTURE_NAME)]

namespace XperienceCommunity.Lucene.Suite.Widgets.Resources;

/// <summary>The widgets' admin strings (names, descriptions, property labels and explanations, editor messages), from LuceneSuiteWidgetResources.resx.</summary>
internal sealed class LuceneSuiteWidgetResources;
