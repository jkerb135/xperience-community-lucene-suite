using System.Globalization;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Admin.Publishing;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Admin.Synonyms;

/// <summary>The synonym editor form.</summary>
public sealed class SynonymEditModel
{
    /// <summary>Display only: the publish status and its actions above the form. Never mapped to or from the stored synonym.</summary>
    [PublishStatusComponent(Label = "{$lucenesuite.admin.publish.field.status$}", Order = 0)]
    public string? Status { get; set; }

    /// <summary>Stored kind: <see cref="SynonymSerializer.TwoWay"/> or <see cref="SynonymSerializer.OneWay"/>.</summary>
    [SynonymKindValidationRule]
    [RadioGroupComponent(
        Label = "{$lucenesuite.admin.synonyms.column.kind$}",
        Options = SynonymSerializer.TwoWay + ";{$lucenesuite.admin.synonyms.field.kind.twoway$}\r\n" + SynonymSerializer.OneWay + ";{$lucenesuite.admin.synonyms.field.kind.oneway$}",
        Inline = true,
        Order = 1)]
    public string Kind { get; set; } = SynonymSerializer.TwoWay;

    /// <summary>The term a one-way synonym expands; Kentico validates it only while visible (one-way).</summary>
    [RequiredValidationRule]
    [SynonymInputValidationRule]
    [VisibleIfEqualTo(nameof(Kind), SynonymSerializer.OneWay)]
    [TextInputComponent(Label = "{$lucenesuite.admin.synonyms.column.input$}", ExplanationText = "{$lucenesuite.admin.synonyms.field.input.explanation$}", Order = 2)]
    public string? Input { get; set; }

    /// <summary>Terms JSON (array of strings); empty when there are no terms, so Kentico's required check (skipped until save) reports it.</summary>
    [RequiredValidationRule]
    [SynonymTermsValidationRule]
    [SynonymTermsComponent(Label = "{$lucenesuite.admin.synonyms.column.terms$}", ExplanationText = "{$lucenesuite.admin.synonyms.field.terms.explanation$}", Order = 3)]
    public string Terms { get; set; } = string.Empty;

    /// <summary>The stored row's LastModified when the form was loaded; a mismatch at save means someone else changed the synonym.</summary>
    [RuleHiddenComponent(Order = 5)]
    public string? LoadedVersion { get; set; }
}

/// <summary>
/// The stored fields of a synonym a save writes, decoupled from <see cref="SynonymInfo"/> (which needs a running Kentico instance); its
/// publication is changed only by the publish commands.
/// </summary>
internal sealed record StoredSynonym(int SynonymId, string Kind, string Input, string Terms, DateTime LastModified)
{
    /// <summary>An unsaved synonym.</summary>
    public static StoredSynonym New { get; } = new(0, SynonymSerializer.TwoWay, string.Empty, "[]", default);

    public static StoredSynonym From(SynonymInfo synonym) =>
        new(synonym.SynonymID, synonym.Kind, synonym.Input, synonym.Terms, synonym.LastModified);

    public void CopyTo(SynonymInfo synonym)
    {
        synonym.Kind = Kind;
        synonym.Input = Input;
        synonym.Terms = Terms;
    }
}

/// <summary>Maps between <see cref="StoredSynonym"/> and <see cref="SynonymEditModel"/>.</summary>
internal static class SynonymEditMapping
{
    /// <summary>Version token compared at save (round-trip format of LastModified).</summary>
    public static string VersionOf(StoredSynonym synonym) => synonym.LastModified.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>True when the row changed after the form loaded it (or the form carries no version).</summary>
    public static bool IsStale(string? loadedVersion, StoredSynonym stored) => loadedVersion != VersionOf(stored);

    public static SynonymEditModel FromSynonym(StoredSynonym synonym) => new()
    {
        Kind = synonym.Kind,
        Input = string.IsNullOrEmpty(synonym.Input) ? null : synonym.Input,
        Terms = synonym.Terms is null or "" or "[]" ? string.Empty : synonym.Terms,
        LoadedVersion = VersionOf(synonym),
    };

    /// <summary>Validates the edited synonym as the search will read it; Input is ignored for two-way groups.</summary>
    public static SynonymParseResult Validate(string? kind, string? input, string? terms, int id, string indexName) =>
        SynonymSerializer.Parse(id, indexName, kind, kind == SynonymSerializer.OneWay ? input : null, terms);

    /// <summary>The row's new values: normalized terms, and Input only for one-way synonyms.</summary>
    public static StoredSynonym Apply(SynonymDefinition definition, StoredSynonym stored) => stored with
    {
        Kind = definition.Kind == SynonymKind.OneWay ? SynonymSerializer.OneWay : SynonymSerializer.TwoWay,
        Input = definition.Input ?? string.Empty,
        Terms = SynonymSerializer.SerializeTerms(definition.Terms),
    };
}
