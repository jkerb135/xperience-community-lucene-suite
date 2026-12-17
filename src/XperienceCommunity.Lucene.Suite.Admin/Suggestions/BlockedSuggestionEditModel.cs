using CMS.DataEngine;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Admin.Suggestions;

/// <summary>The Block suggestion form.</summary>
public sealed class BlockedSuggestionEditModel
{
    /// <summary>The blocked text as entered.</summary>
    [RequiredValidationRule]
    [TextInputComponent(
        Label = "{$lucenesuite.admin.blocked.field.text$}",
        ExplanationText = "{$lucenesuite.admin.blocked.field.text.explanation$}",
        Order = 1)]
    public string? Text { get; set; }

    /// <summary><see cref="BlockedSuggestionInfo.MatchModeExact"/> or <see cref="BlockedSuggestionInfo.MatchModeWord"/>.</summary>
    [RadioGroupComponent(
        Label = "{$lucenesuite.admin.blocked.column.match$}",
        Options = BlockedSuggestionInfo.MatchModeExact + ";{$lucenesuite.admin.blocked.field.match.exact$}\r\n"
            + BlockedSuggestionInfo.MatchModeWord + ";{$lucenesuite.admin.blocked.field.match.word$}",
        Order = 2)]
    public string MatchMode { get; set; } = BlockedSuggestionInfo.MatchModeExact;
}

/// <summary>A validated blocklist entry.</summary>
internal sealed record BlockedSuggestionEntry(string Text, string MatchKey, string MatchMode);

/// <summary>Shared by the create page and the report's Block suggestion command.</summary>
internal static class BlockedSuggestionValidation
{
    internal static string DuplicateMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.blocked.duplicate");
    internal static string IndexMissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.blocked.indexmissing");

    /// <summary>Trims the text and checks it; exactly one of the results is set.</summary>
    public static (BlockedSuggestionEntry? Entry, string? Error) Validate(string? text, string? mode)
    {
        var (checkedText, error) = SuggestionText.Check(text, BlockedSuggestionInfo.TextMaxLength);
        if (checkedText is null)
        {
            return (null, error);
        }

        if (mode is not (BlockedSuggestionInfo.MatchModeExact or BlockedSuggestionInfo.MatchModeWord))
        {
            return (null, LuceneSuiteAdminResources.Get("lucenesuite.admin.blocked.field.match.required"));
        }

        return (new BlockedSuggestionEntry(checkedText.Text, checkedText.MatchKey, mode), null);
    }

    public static bool Exists(IInfoProvider<BlockedSuggestionInfo> provider, string indexName, string matchKey, string mode) =>
        provider.Get()
            .WhereEquals(nameof(BlockedSuggestionInfo.IndexName), indexName)
            .WhereEquals(nameof(BlockedSuggestionInfo.MatchKey), matchKey)
            .WhereEquals(nameof(BlockedSuggestionInfo.MatchMode), mode)
            .TopN(1)
            .Column(nameof(BlockedSuggestionInfo.BlockedSuggestionID))
            .Any();

    public static BlockedSuggestionInfo Add(IInfoProvider<BlockedSuggestionInfo> provider, string indexName, BlockedSuggestionEntry entry)
    {
        var info = new BlockedSuggestionInfo
        {
            IndexName = indexName,
            Text = entry.Text,
            MatchKey = entry.MatchKey,
            MatchMode = entry.MatchMode,
        };
        provider.Set(info);
        return info;
    }
}
