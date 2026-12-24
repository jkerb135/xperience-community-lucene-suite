using System.Globalization;

using CMS.Base;
using CMS.Core;
using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite;

/// <summary>Writes one event-log entry per create, update and delete of a rule, synonym, blocked suggestion, curated suggestion, stopword set, index settings row or stored search; Kentico 31.9.1 writes none for these types.</summary>
internal static class SuiteChangeLog
{
    public const string Source = "LuceneSuite";
    public const int DescriptionMaxLength = 1000;

    public static void Register(IServiceProvider services)
    {
        Hook<RuleInfo>(services, RuleInfo.TYPEINFO, "RULE", rule => $"Rule {rule.RuleID} '{rule.DisplayName}' on index '{rule.IndexName}'.");
        Hook<SynonymInfo>(services, SynonymInfo.TYPEINFO, "SYNONYM", synonym => string.IsNullOrEmpty(synonym.Input)
            ? $"Synonym {synonym.SynonymID} ({synonym.Kind}) on index '{synonym.IndexName}': {synonym.Terms}"
            : $"Synonym {synonym.SynonymID} ({synonym.Kind}) on index '{synonym.IndexName}': {synonym.Input} -> {synonym.Terms}");
        Hook<BlockedSuggestionInfo>(services, BlockedSuggestionInfo.TYPEINFO, "BLOCKED_SUGGESTION", block => $"Blocked suggestion {block.BlockedSuggestionID} '{block.Text}' ({block.MatchMode}) on index '{block.IndexName}'.");
        Hook<CuratedSuggestionInfo>(services, CuratedSuggestionInfo.TYPEINFO, "CURATED_SUGGESTION", DescribeCuratedSuggestion);
        Hook<StopwordSetInfo>(services, StopwordSetInfo.TYPEINFO, "STOPWORD_SET", DescribeStopwordSet);
        Hook<IndexSettingsInfo>(services, IndexSettingsInfo.TYPEINFO, "INDEX_SETTINGS", DescribeIndexSettings);
        Hook<SearchDefinitionInfo>(services, SearchDefinitionInfo.TYPEINFO, "SEARCH_DEFINITION", DescribeSearchDefinition);
    }

    /// <summary>Describes a curated suggestion with its language, state and place, so a change to what visitors are offered can be traced.</summary>
    /// <param name="suggestion">The created, updated or deleted suggestion.</param>
    /// <returns>The entry text; a suggestion without a language reads "every language".</returns>
    internal static string DescribeCuratedSuggestion(CuratedSuggestionInfo suggestion) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Curated suggestion {suggestion.CuratedSuggestionID} '{suggestion.Text}' ({suggestion.LanguageName ?? "every language"}, {Describe(suggestion.Publication())}, order {suggestion.SortOrder}) on index '{suggestion.IndexName}'.");

    /// <summary>Describes when an item is live, for the event log; dates in UTC.</summary>
    /// <param name="publication">The item's publication.</param>
    /// <returns>"draft", "published from {date}" or "published from {date} until {date}".</returns>
    internal static string Describe(Publication publication) =>
        publication switch
        {
            { FromUtc: null } => "draft",
            { FromUtc: { } from, UntilUtc: null } => string.Create(CultureInfo.InvariantCulture, $"published from {from:u}"),
            { FromUtc: { } from, UntilUtc: { } until } => string.Create(CultureInfo.InvariantCulture, $"published from {from:u} until {until:u}"),
        };

    /// <summary>Describes a stopword set with its words, so a change that hid a term from search can be traced.</summary>
    /// <param name="set">The created, updated or deleted set.</param>
    /// <returns>The entry text; the word count reads "invalid" when the stored words are not a JSON array of strings.</returns>
    internal static string DescribeStopwordSet(StopwordSetInfo set)
    {
        var words = StopwordSerializer.ReadWords(set.Words);
        return words is null
            ? $"Stopword set {set.StopwordSetID} '{set.Name}' on index '{set.IndexName}' (invalid words): {set.Words}"
            : $"Stopword set {set.StopwordSetID} '{set.Name}' on index '{set.IndexName}' ({words.Count} words): {string.Join(", ", words)}";
    }

    /// <summary>Describes an index settings row with every saved value, so a ranking or limit change can be traced.</summary>
    /// <param name="settings">The created, updated or deleted row.</param>
    /// <returns>The entry text; settings left at the appsettings default (null) are omitted, and "all defaults" is written when none is saved. Field weights are the stored text as is.</returns>
    internal static string DescribeIndexSettings(IndexSettingsInfo settings)
    {
        var saved = new List<string>();
        void Add(string name, object? value)
        {
            if (value is not null)
            {
                saved.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {value}"));
            }
        }

        Add("field weights", string.IsNullOrEmpty(settings.FieldWeights) ? null : settings.FieldWeights);
        Add("synonym weight", settings.SynonymWeight);
        Add("synonym max expansions", settings.SynonymMaxExpansions);
        Add("rule max boost factor", settings.RuleMaxBoostFactor);
        Add("facet values per dimension", settings.FacetValuesPerDimension);
        Add("suggestion max results", settings.SuggestionMaxResults);
        Add("suggestion min input length", settings.SuggestionMinInputLength);
        Add("did you mean below", settings.SuggestionDidYouMeanBelow);
        Add("typo tolerance", settings.TypoEnabled is { } enabled ? (enabled ? "on" : "off") : null);
        Add("typo min word length", settings.TypoMinWordLength);
        Add("typo two-edit min length", settings.TypoTwoEditMinLength);
        Add("typo weight", settings.TypoWeight);
        Add("ranking method", settings.RankingMethod);
        Add("natural-language filters", settings.NaturalLanguageFilters is { } naturalLanguage ? (naturalLanguage ? "on" : "off") : null);
        Add("AI review", settings.AiReview is { } aiReview ? (aiReview ? "on" : "off") : null);
        return $"Index settings {settings.IndexSettingsID} on index '{settings.IndexName}': {(saved.Count == 0 ? "all defaults" : string.Join("; ", saved))}";
    }

    /// <summary>Describes a stored search with its show-only restriction before the rest, so clipping to the entry length cuts the JSON first.</summary>
    /// <param name="search">The created, updated or deleted search.</param>
    /// <returns>The entry text: name, index, the restriction ("all documents" without one, "unreadable" when the JSON cannot be read), then the stored JSON as is.</returns>
    internal static string DescribeSearchDefinition(SearchDefinitionInfo search)
    {
        var model = StoredSearch.Read(search.Definition).Model;
        string showOnly = model is null ? "unreadable"
            : model.ShowOnly is not { Count: > 0 } all ? "all documents"
            : string.Join("; ", all.Select(row => row is null ? "(empty row)" : $"{row.Field} is any of {string.Join(", ", row.Values ?? [])}"));
        return $"Search {search.SearchDefinitionID} '{search.SearchName}' on index '{search.IndexName}', show only: {showOnly}; definition: {search.Definition}";
    }

    /// <summary>One line, at most <see cref="DescriptionMaxLength"/> characters.</summary>
    public static string Clip(string description)
    {
        string line = description.ReplaceLineEndings(" ");
        return line.Length <= DescriptionMaxLength ? line : string.Concat(line.AsSpan(0, DescriptionMaxLength - 1), "…");
    }

    private static void Hook<TInfo>(IServiceProvider services, ObjectTypeInfo type, string prefix, Func<TInfo, string> describe)
        where TInfo : BaseInfo
    {
        type.Events.Insert.After += (_, e) => Log(services, $"{prefix}_CREATE", e.Object, describe);
        type.Events.Update.After += (_, e) => Log(services, $"{prefix}_UPDATE", e.Object, describe);
        type.Events.Delete.After += (_, e) => Log(services, $"{prefix}_DELETE", e.Object, describe);
    }

    // The event log stamps the request's user itself; without one (API, background) the entry is written without it.
    private static void Log<TInfo>(IServiceProvider services, string code, BaseInfo info, Func<TInfo, string> describe)
        where TInfo : BaseInfo
    {
        if (!CMSActionContext.CurrentLogEvents)
        {
            return;
        }

        var eventLog = services.GetService<IEventLogService>();
        try
        {
            eventLog?.LogInformation(Source, code, Clip(describe((TInfo)info)));
        }
        catch (Exception exception)
        {
            // The change is already saved; a logging failure must not fail it.
            eventLog?.LogException(Source, "CHANGE_LOG", exception);
        }
    }
}
