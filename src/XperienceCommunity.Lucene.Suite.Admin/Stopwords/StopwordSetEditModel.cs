using System.Globalization;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Admin.Stopwords;

/// <summary>
/// The stopword set form. A new set starts from an empty list or from a language preset; an existing set (which carries
/// <see cref="LoadedVersion"/>) shows only its name, words and Enabled.
/// </summary>
public sealed class StopwordSetEditModel
{
    /// <summary>The <see cref="StartFrom"/> value of a set that starts with no words.</summary>
    public const string FromEmpty = "empty";

    /// <summary>The <see cref="StartFrom"/> value of a set that starts with a language preset's words.</summary>
    public const string FromPreset = "preset";

    /// <summary>The stored row's LastModified when the form was loaded; empty for a new set. A mismatch at save means someone else changed the set.</summary>
    [RuleHiddenComponent(Order = 0)]
    public string? LoadedVersion { get; set; }

    /// <summary>
    /// The stored words text when it is not a JSON array of strings (clipped), so the form can explain that saving replaces it;
    /// null when the stored words were readable. Display only: never written back to the set.
    /// </summary>
    [RuleHiddenComponent(Order = 1)]
    public string? UnreadableWords { get; set; }

    /// <summary>What a new set starts from: <see cref="FromEmpty"/> or <see cref="FromPreset"/>. Shown only for a new set.</summary>
    [VisibleIfEmpty(nameof(LoadedVersion))]
    [RadioGroupComponent(Label = "{$lucenesuite.admin.stopwords.field.startfrom$}", Options = FromEmpty + ";{$lucenesuite.admin.stopwords.field.startfrom.empty$}\r\n" + FromPreset + ";{$lucenesuite.admin.stopwords.field.startfrom.preset$}", Inline = true, Order = 2)]
    public string StartFrom { get; set; } = FromEmpty;

    /// <summary>Code of the chosen preset (see <see cref="StopwordPresetOptionsProvider"/>); shown only when starting from a preset.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.stopwords.field.language.required$}")]
    [StopwordPresetValidationRule]
    [VisibleIfEqualTo(nameof(StartFrom), FromPreset)]
    [DropDownComponent(Label = "{$lucenesuite.admin.stopwords.field.language$}", DataProviderType = typeof(StopwordPresetOptionsProvider), Placeholder = "{$lucenesuite.admin.stopwords.field.language.placeholder$}", Order = 3)]
    public string? Language { get; set; }

    /// <summary>Name shown to marketers; required unless the set starts from a preset (see <see cref="PresetName"/>).</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.stopwords.field.name.required$}")]
    [MaxLengthValidationRule(StopwordSetInfo.NameMaxLength)]
    [VisibleIfNotEqualTo(nameof(StartFrom), FromPreset)]
    [TextInputComponent(Label = "{$lucenesuite.admin.stopwords.field.name$}", Order = 4)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Name of a set that starts from a preset; empty names it "{Language} stopwords" at save.</summary>
    [MaxLengthValidationRule(StopwordSetInfo.NameMaxLength)]
    [VisibleIfEqualTo(nameof(StartFrom), FromPreset)]
    [TextInputComponent(Label = "{$lucenesuite.admin.stopwords.field.name$}", ExplanationText = "{$lucenesuite.admin.stopwords.field.presetname.explanation$}", Order = 5)]
    public string? PresetName { get; set; }

    /// <summary>Words JSON (array of strings); empty when there are no words, so Kentico's required check (skipped until save) reports it. Not shown when starting from a preset.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.stopwords.field.words.required$}")]
    [StopwordWordsValidationRule]
    [VisibleIfNotEqualTo(nameof(StartFrom), FromPreset)]
    [StopwordWordsComponent(Label = "{$lucenesuite.admin.stopwords.column.words$}", ExplanationText = "{$lucenesuite.admin.stopwords.field.words.explanation$}", Order = 6)]
    public string Words { get; set; } = string.Empty;

    /// <summary>Whether searches use the set.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.common.enabled$}", Order = 7)]
    public bool Enabled { get; set; } = true;
}

/// <summary>The stored fields of a stopword set, decoupled from <see cref="StopwordSetInfo"/> (which needs a running Kentico instance).</summary>
/// <param name="StopwordSetId">Primary key; 0 for an unsaved set.</param>
/// <param name="Name">Name shown to marketers.</param>
/// <param name="Words">Stored words JSON, as written.</param>
/// <param name="Enabled">Whether searches use the set.</param>
/// <param name="LastModified">Last change, the concurrency token.</param>
internal sealed record StoredStopwordSet(int StopwordSetId, string Name, string Words, bool Enabled, DateTime LastModified)
{
    /// <summary>An unsaved set.</summary>
    public static StoredStopwordSet New { get; } = new(0, string.Empty, "[]", true, default);

    /// <summary>Reads the stored fields of a row.</summary>
    /// <param name="set">The row.</param>
    /// <returns>Its stored fields.</returns>
    public static StoredStopwordSet From(StopwordSetInfo set) => new(set.StopwordSetID, set.Name, set.Words, set.Enabled, set.LastModified);

    /// <summary>Writes these fields to a row (in memory; the caller saves it).</summary>
    /// <param name="set">The row to update.</param>
    public void CopyTo(StopwordSetInfo set)
    {
        set.Name = Name;
        set.Words = Words;
        set.Enabled = Enabled;
    }
}

/// <summary>Either the validated name and normalized words of an edited set (no errors) or every error found.</summary>
/// <param name="Name">The trimmed name; null when invalid.</param>
/// <param name="Words">The normalized words; null when invalid.</param>
/// <param name="Errors">All errors; empty when valid. Paths: <c>name</c>, <c>words</c>, <c>words[2]</c>.</param>
internal sealed record StopwordSetEditResult(string? Name, IReadOnlyList<string>? Words, IReadOnlyList<RuleError> Errors);

/// <summary>Maps between <see cref="StoredStopwordSet"/> and <see cref="StopwordSetEditModel"/>.</summary>
internal static class StopwordSetEditMapping
{
    /// <summary>Most characters of unreadable stored words shown in the form.</summary>
    public const int UnreadableClipLength = 1_000;

    /// <summary>Version token compared at save (round-trip format of LastModified).</summary>
    /// <param name="set">Stored set.</param>
    /// <returns>The token.</returns>
    public static string VersionOf(StoredStopwordSet set) => set.LastModified.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>True when the row changed after the form loaded it (or the form carries no version).</summary>
    /// <param name="loadedVersion">Token the form loaded with.</param>
    /// <param name="stored">The row as it is now.</param>
    /// <returns>Whether saving would overwrite someone else's change.</returns>
    public static bool IsStale(string? loadedVersion, StoredStopwordSet stored) => loadedVersion != VersionOf(stored);

    /// <summary>
    /// The form values of a stored set. Words are shown as stored, invalid entries included, so the validation rules flag them;
    /// words that are not a JSON array of strings load as no chips plus <see cref="StopwordSetEditModel.UnreadableWords"/>, never silently dropped.
    /// </summary>
    /// <param name="set">Stored set.</param>
    /// <returns>The form model.</returns>
    public static StopwordSetEditModel FromSet(StoredStopwordSet set)
    {
        bool readable = StopwordSerializer.ReadWords(set.Words) is not null;
        return new()
        {
            Name = set.Name,
            Words = !readable || string.IsNullOrWhiteSpace(set.Words) || set.Words.Trim() == "[]" ? string.Empty : set.Words,
            Enabled = set.Enabled,
            LoadedVersion = VersionOf(set),
            UnreadableWords = readable ? null : Clip(set.Words),
        };
    }

    /// <summary>
    /// The name and words JSON to validate and store. A new set started from a preset takes the preset's words (copied, so a later
    /// library upgrade never changes a stored set; posted words are ignored) and, when its name is empty, "{Language} stopwords".
    /// An existing set never starts from a preset, whatever was posted.
    /// </summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="isNew">Whether the set is being created.</param>
    /// <returns>The name and words; <see langword="null"/> when the chosen preset is not a listed one.</returns>
    public static (string? Name, string? Words)? ValuesToStore(StopwordSetEditModel model, bool isNew)
    {
        if (!isNew || model.StartFrom != StopwordSetEditModel.FromPreset)
        {
            return (model.Name, model.Words);
        }

        return StopwordPresets.Find(model.Language) is { } preset
            ? (string.IsNullOrWhiteSpace(model.PresetName) ? $"{preset.DisplayName} stopwords" : model.PresetName, StopwordSerializer.SerializeWords(preset.Words))
            : null;
    }

    /// <summary>Validates an edited set as the search will read it, plus its name.</summary>
    /// <param name="name">Edited name.</param>
    /// <param name="words">Edited words JSON.</param>
    /// <param name="indexName">Index the set belongs to.</param>
    /// <returns>The trimmed name and normalized words, or every error found.</returns>
    public static StopwordSetEditResult Validate(string? name, string? words, string indexName)
    {
        var errors = new List<RuleError>(NameErrors(name));
        var parsed = StopwordSerializer.Parse(indexName, words);
        errors.AddRange(parsed.Errors);

        // A set must hold at least one word; the serializer alone accepts an empty array.
        if (parsed.Words is { Count: 0 })
        {
            errors.Add(new RuleError("words", LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.field.words.required")));
        }

        return errors.Count > 0 ? new StopwordSetEditResult(null, null, errors) : new StopwordSetEditResult(name!.Trim(), parsed.Words, []);
    }

    /// <summary>The errors of a set name: required, at most <see cref="StopwordSetInfo.NameMaxLength"/> characters.</summary>
    /// <param name="name">Edited name.</param>
    /// <returns>Errors at path <c>name</c>; empty when valid.</returns>
    public static IReadOnlyList<RuleError> NameErrors(string? name) =>
        string.IsNullOrWhiteSpace(name) ? [new RuleError("name", LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.field.name.required"))]
        : name.Trim().Length > StopwordSetInfo.NameMaxLength ? [new RuleError("name", LuceneSuiteAdminResources.Format("lucenesuite.admin.stopwords.field.name.toolong", StopwordSetInfo.NameMaxLength))]
        : [];

    /// <summary>The row's new values: validated name, normalized words and the Enabled flag.</summary>
    /// <param name="result">A valid <see cref="Validate"/> result.</param>
    /// <param name="enabled">Whether searches use the set.</param>
    /// <param name="stored">The row before the change.</param>
    /// <returns>The new stored fields.</returns>
    /// <exception cref="ArgumentException"><paramref name="result"/> is invalid.</exception>
    public static StoredStopwordSet Apply(StopwordSetEditResult result, bool enabled, StoredStopwordSet stored) =>
        result is { Name: { } name, Words: { } words }
            ? stored with { Name = name, Words = StopwordSerializer.SerializeWords(words), Enabled = enabled }
            : throw new ArgumentException("Only a valid result can be applied.", nameof(result));

    /// <summary>Clips stored text for display.</summary>
    /// <param name="text">Stored text.</param>
    /// <returns>At most <see cref="UnreadableClipLength"/> characters, with an ellipsis when clipped.</returns>
    private static string Clip(string? text) =>
        text is null ? string.Empty : text.Length <= UnreadableClipLength ? text : string.Concat(text.AsSpan(0, UnreadableClipLength), "…");
}
