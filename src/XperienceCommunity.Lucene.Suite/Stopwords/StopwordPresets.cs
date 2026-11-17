using Lucene.Net.Analysis.Ar;
using Lucene.Net.Analysis.Bg;
using Lucene.Net.Analysis.Br;
using Lucene.Net.Analysis.Ca;
using Lucene.Net.Analysis.Ckb;
using Lucene.Net.Analysis.Core;
using Lucene.Net.Analysis.Cz;
using Lucene.Net.Analysis.Da;
using Lucene.Net.Analysis.De;
using Lucene.Net.Analysis.El;
using Lucene.Net.Analysis.Es;
using Lucene.Net.Analysis.Eu;
using Lucene.Net.Analysis.Fa;
using Lucene.Net.Analysis.Fi;
using Lucene.Net.Analysis.Fr;
using Lucene.Net.Analysis.Ga;
using Lucene.Net.Analysis.Gl;
using Lucene.Net.Analysis.Hu;
using Lucene.Net.Analysis.Hy;
using Lucene.Net.Analysis.Id;
using Lucene.Net.Analysis.It;
using Lucene.Net.Analysis.Lv;
using Lucene.Net.Analysis.Nl;
using Lucene.Net.Analysis.No;
using Lucene.Net.Analysis.Pt;
using Lucene.Net.Analysis.Ro;
using Lucene.Net.Analysis.Ru;
using Lucene.Net.Analysis.Sv;
using Lucene.Net.Analysis.Tr;
using Lucene.Net.Analysis.Util;

using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Stopwords;

/// <summary>A built-in language stopword list a new set can be created from.</summary>
/// <param name="Code">Stable identifier: the ISO 639-1 code where one exists, <c>pt-br</c> for Brazilian Portuguese, <c>ckb</c> for Sorani.</param>
/// <param name="DisplayName">Language name shown to marketers.</param>
/// <param name="Words">The language's words, sorted ordinally.</param>
internal sealed record StopwordPreset(string Code, string DisplayName, IReadOnlyList<string> Words);

/// <summary>The default stop sets of Lucene.Net.Analysis.Common's language analyzers, offered as starting points for new stopword sets.</summary>
internal static class StopwordPresets
{
    private static readonly Lazy<IReadOnlyList<StopwordPreset>> Presets = new(Load);

    /// <summary>Every preset whose words are a valid stopword set, ordered by display name.</summary>
    public static IReadOnlyList<StopwordPreset> All => Presets.Value;

    /// <summary>Finds a preset by its code.</summary>
    /// <param name="code">Preset code (case-sensitive).</param>
    /// <returns>The preset, or null when no listed preset has that code.</returns>
    public static StopwordPreset? Find(string? code) => All.FirstOrDefault(preset => preset.Code == code);

    /// <summary>Every candidate language, before validation. CJK is excluded because its default list is English; Hindi because the match key trims its vowel signs, so its words would match unrelated query words.</summary>
    /// <returns>Code, display name and Lucene stop set of each language.</returns>
    internal static IEnumerable<(string Code, string DisplayName, CharArraySet Set)> Candidates() =>
    [
        ("ar", "Arabic", ArabicAnalyzer.DefaultStopSet),
        ("hy", "Armenian", ArmenianAnalyzer.DefaultStopSet),
        ("eu", "Basque", BasqueAnalyzer.DefaultStopSet),
        ("pt-br", "Brazilian Portuguese", BrazilianAnalyzer.DefaultStopSet),
        ("bg", "Bulgarian", BulgarianAnalyzer.DefaultStopSet),
        ("ca", "Catalan", CatalanAnalyzer.DefaultStopSet),
        ("cs", "Czech", CzechAnalyzer.DefaultStopSet),
        ("da", "Danish", DanishAnalyzer.DefaultStopSet),
        ("nl", "Dutch", DutchAnalyzer.DefaultStopSet),
        ("en", "English", StopAnalyzer.ENGLISH_STOP_WORDS_SET),
        ("fi", "Finnish", FinnishAnalyzer.DefaultStopSet),
        ("fr", "French", FrenchAnalyzer.DefaultStopSet),
        ("gl", "Galician", GalicianAnalyzer.DefaultStopSet),
        ("de", "German", GermanAnalyzer.DefaultStopSet),
        ("el", "Greek", GreekAnalyzer.DefaultStopSet),
        ("hu", "Hungarian", HungarianAnalyzer.DefaultStopSet),
        ("id", "Indonesian", IndonesianAnalyzer.DefaultStopSet),
        ("ga", "Irish", IrishAnalyzer.DefaultStopSet),
        ("it", "Italian", ItalianAnalyzer.DefaultStopSet),
        ("lv", "Latvian", LatvianAnalyzer.DefaultStopSet),
        ("no", "Norwegian", NorwegianAnalyzer.DefaultStopSet),
        ("fa", "Persian", PersianAnalyzer.DefaultStopSet),
        ("pt", "Portuguese", PortugueseAnalyzer.DefaultStopSet),
        ("ro", "Romanian", RomanianAnalyzer.DefaultStopSet),
        ("ru", "Russian", RussianAnalyzer.DefaultStopSet),
        ("ckb", "Sorani", SoraniAnalyzer.DefaultStopSet),
        ("es", "Spanish", SpanishAnalyzer.DefaultStopSet),
        ("sv", "Swedish", SwedishAnalyzer.DefaultStopSet),
        ("tr", "Turkish", TurkishAnalyzer.DefaultStopSet),
    ];

    /// <summary>The words of a Lucene stop set as strings, sorted ordinally, without the source file's comment lines, entries with no letter or digit, or words that match the same as an earlier one.</summary>
    /// <param name="set">Lucene stop set.</param>
    /// <returns>The words.</returns>
    internal static string[] WordsOf(CharArraySet set) =>
    [
        .. set.Select(word => word.ToString()!)
            // Some Lucene.Net lists keep their file's "#" comment lines and blank entries as words.
            .Where(word => !word.TrimStart().StartsWith('#') && SynonymEngine.MatchKey(word).Length > 0)
            .Order(StringComparer.Ordinal)
            // Words that differ only in edge punctuation (Hungarian "ill" and "ill.") match the same; keep the first.
            .DistinctBy(word => SynonymEngine.MatchKey(word), StringComparer.Ordinal),
    ];

    /// <summary>Builds the preset list from the candidates, dropping any whose words fail <see cref="StopwordSerializer.Parse"/>.</summary>
    /// <returns>The valid presets.</returns>
    private static IReadOnlyList<StopwordPreset> Load() =>
    [
        .. Candidates()
            .Select(candidate => new StopwordPreset(candidate.Code, candidate.DisplayName, WordsOf(candidate.Set)))
            .Where(preset => StopwordSerializer.Parse("preset", StopwordSerializer.SerializeWords(preset.Words)).Words is not null),
    ];
}
