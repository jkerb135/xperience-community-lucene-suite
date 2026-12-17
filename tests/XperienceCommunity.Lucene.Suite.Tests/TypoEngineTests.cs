using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Store;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Typos;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TypoEngineTests
{
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly TypoSettings On = new(true, 4, 8, 0.5, 50);
    private static readonly string[] Title = ["Title"];

    [Fact]
    public void MisspelledWords_AreReplacedByIndexTerms_AndListedInQueryOrder()
    {
        using var reader = Index("shoes", "boots", "running");

        var result = TypoEngine.Correct("runnig shoees", On, Title, reader, Analyzer);

        Assert.Equal("running shoes", result.VariantText);
        Assert.Equal([("runnig", "running"), ("shoees", "shoes")], result.Corrections);
    }

    [Fact]
    public void WordFoundAsIs_IsNeverCorrected_EvenWhenACommonerNeighbourExists()
    {
        using var reader = Index("boots", "boats", "boats", "boats");

        var result = TypoEngine.Correct("boots", On, Title, reader, Analyzer);

        Assert.Null(result.VariantText);
        Assert.Empty(result.Corrections);
        Assert.Equal(0, result.TermsExamined);
    }

    [Fact]
    public void WordFoundInAnyOneSearchedField_IsNotCorrected()
    {
        using var reader = Index([("Title", "boats boats"), ("Summary", "boots")]);

        Assert.Null(TypoEngine.Correct("boots", On, ["Title", "Summary"], reader, Analyzer).VariantText);
        Assert.Equal("boats", TypoEngine.Correct("boots", On, ["Title"], reader, Analyzer).VariantText);
    }

    [Fact]
    public void ShortWords_AndWordsWithADigit_AreNeverCorrected()
    {
        using var reader = Index("shoe", "shoes", "x20");

        var result = TypoEngine.Correct("sho shoe5 x200", On, Title, reader, Analyzer);

        Assert.Null(result.VariantText);
        Assert.Equal(0, result.TermsExamined);
    }

    [Fact]
    public void SevenLetterWord_IsCorrectedWithinOneEditOnly_EightLetterWordWithinTwo()
    {
        using var reader = Index("jackets", "sweaters");

        Assert.Equal("jackets", TypoEngine.Correct("jxckets", On, Title, reader, Analyzer).VariantText);
        Assert.Null(TypoEngine.Correct("jxckxts", On, Title, reader, Analyzer).VariantText);
        Assert.Equal("sweaters", TypoEngine.Correct("swxatxrs", On, Title, reader, Analyzer).VariantText);
    }

    [Fact]
    public void TwoEditLookup_RunsOnlyForAWordWithoutAOneEditCandidate()
    {
        // "swxaterq" is two edits from the typed word and in more documents; the one-edit "sweaters" still wins.
        using var reader = Index("sweaters", "swxaterq", "swxaterq", "swxaterq");

        Assert.Equal("sweaters", TypoEngine.Correct("sweaterx", On, Title, reader, Analyzer).VariantText);
        Assert.Equal("swxaterq", TypoEngine.Correct("swxatexx", On, Title, reader, Analyzer).VariantText);
    }

    [Fact]
    public void EquallyCloseTerms_TheOneInMoreDocumentsWins_ThenOrdinalOrder()
    {
        using var commoner = Index("shoes", "shops", "shops", "shops");
        using var tied = Index("shops", "shoes");

        Assert.Equal("shops", TypoEngine.Correct("shoxs", On, Title, commoner, Analyzer).VariantText);
        Assert.Equal("shoes", TypoEngine.Correct("shoxs", On, Title, tied, Analyzer).VariantText);
    }

    [Fact]
    public void TieBreak_IsDocumentsThenEditDistanceThenOrdinal()
    {
        Assert.True(TypoEngine.IsBetter(new("zz", 2, 2), new("aa", 1, 1)));
        Assert.True(TypoEngine.IsBetter(new("zz", 1, 1), new("aa", 1, 2)));
        Assert.True(TypoEngine.IsBetter(new("aa", 1, 1), new("zz", 1, 1)));
        Assert.False(TypoEngine.IsBetter(new("aa", 1, 2), new("zz", 1, 1)));
    }

    [Theory]
    [InlineData("shoes", "shoes", 0)]
    [InlineData("shoes", "shoees", 1)]
    [InlineData("shoes", "sohes", 1)]
    [InlineData("shoes", "shose", 1)]
    [InlineData("ca", "abc", 3)]
    [InlineData("", "abc", 3)]
    [InlineData("kitten", "sitting", 3)]
    public void Distance_IsOptimalStringAlignment_WithTranspositionsAsOneEdit(string a, string b, int expected) =>
        Assert.Equal(expected, TypoEngine.Distance(a, b));

    [Fact]
    public void WordWithoutCandidate_StaysAsTyped_AndNoChangeMeansNoVariant()
    {
        using var reader = Index("shoes", "running");

        Assert.Equal("running zzzzzz", TypoEngine.Correct("runnig zzzzzz", On, Title, reader, Analyzer).VariantText);
        var none = TypoEngine.Correct("zzzzzz qqqqqq", On, Title, reader, Analyzer);
        Assert.Null(none.VariantText);
        Assert.Empty(none.Corrections);
    }

    [Fact]
    public void ComparisonUsesTheAnalyzer_SoCaseDoesNotMatter_AndPunctuationStays()
    {
        using var reader = Index("shoes", "boots");

        var upper = TypoEngine.Correct("SHOEES, BOOTS!", On, Title, reader, Analyzer);

        Assert.Equal("shoes, BOOTS!", upper.VariantText);
        Assert.Equal([("SHOEES", "shoes")], upper.Corrections);
    }

    [Fact]
    public void BlankText_DoesNoWork()
    {
        using var reader = Index("shoes");

        Assert.Same(TypoCorrection.None, TypoEngine.Correct("   ", On, Title, reader, Analyzer));
        Assert.Same(TypoCorrection.None, TypoEngine.Correct(null, On, Title, reader, Analyzer));
    }

    [Fact]
    public void WordsThatAnalyzeToNoTokenOrSeveral_StayAsTyped()
    {
        // "this" is a StandardAnalyzer stopword (no token); "e-mail" analyzes to "e" and "mail".
        using var reader = Index("thin", "email", "emails", "mail");

        var result = TypoEngine.Correct("this e-mail", On, Title, reader, Analyzer);

        Assert.Null(result.VariantText);
        Assert.Equal(0, result.TermsExamined);
    }

    [Fact]
    public void CandidatesWithADigit_AreNeverChosen()
    {
        using var reader = Index("shoe5", "shoe5", "shoe5", "shoes");
        using var onlyDigits = Index("shoe5");

        Assert.Equal("shoes", TypoEngine.Correct("shoex", On, Title, reader, Analyzer).VariantText);
        Assert.Null(TypoEngine.Correct("shoex", On, Title, onlyDigits, Analyzer).VariantText);
    }

    [Fact]
    public void WordLongerThanFortyCharacters_IsNeverCorrected()
    {
        string term = new('a', 41);
        using var reader = Index(term, term[..40]);

        var tooLong = TypoEngine.Correct(term[..40] + "b", On, Title, reader, Analyzer);
        var longest = TypoEngine.Correct(term[..39] + "b", On, Title, reader, Analyzer);

        Assert.Null(tooLong.VariantText);
        Assert.Equal(0, tooLong.TermsExamined);
        Assert.Equal(term[..40], longest.VariantText);
    }

    [Fact]
    public void AtMostTenWordsAreLookedUp_PerQuery()
    {
        string[] words = ["alpha", "bravo", "charlie", "delta", "echoes", "foxtrot", "golfer", "hotel", "india", "juliet", "kilos"];
        using var reader = Index(words);

        var result = TypoEngine.Correct(string.Join(' ', words.Select(Misspell)), On, Title, reader, Analyzer);

        Assert.Equal(words.Take(10), result.Corrections.Select(correction => correction.Correction));
        Assert.EndsWith(" " + Misspell(words[10]), result.VariantText);
    }

    [Fact]
    public void EachWordExaminesAtMostTheCapPerField()
    {
        string[] neighbours = [.. OneEditNeighbours("abcdefg").Take(30)];
        using var reader = Index([.. neighbours.Select(term => ("Title", term)), .. neighbours.Select(term => ("Summary", term))]);

        var oneField = TypoEngine.Correct("abcdefg", On with { MaxCandidatesPerWord = 5 }, Title, reader, Analyzer);
        var twoFields = TypoEngine.Correct("abcdefg", On with { MaxCandidatesPerWord = 5 }, ["Title", "Summary"], reader, Analyzer);

        Assert.Equal(5, oneField.TermsExamined);
        Assert.Equal(10, twoFields.TermsExamined);
        Assert.NotNull(oneField.VariantText);
    }

    [Fact]
    public void OneQueryExaminesAtMostTwoThousandTerms_AndLaterWordsStayAsTyped()
    {
        string[] words = ["abcdefghij", "klmnopqrst", "uvwxyzabcd", "efghijklmn", "opqrstuvwx"];
        var neighbours = words.Select(word => OneEditNeighbours(word).ToArray()).ToArray();
        Assert.All(neighbours, set => Assert.True(set.Length > 500));
        using var reader = Index([.. neighbours.Select(set => ("Title", string.Join(' ', set)))]);

        var result = TypoEngine.Correct(string.Join(' ', words), On with { MaxCandidatesPerWord = 500 }, Title, reader, Analyzer);

        Assert.Equal(2_000, result.TermsExamined);
        Assert.Equal(words.Take(4), result.Corrections.Select(correction => correction.Word));
        Assert.EndsWith(" " + words[4], result.VariantText);
    }

    /// <summary>Builds an index with one document per title.</summary>
    private static DirectoryReader Index(params string[] titles) => Index([.. titles.Select(title => ("Title", title))]);

    /// <summary>Builds an index with one document per (field, text) pair.</summary>
    private static DirectoryReader Index((string Field, string Text)[] documents)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            foreach (var (field, text) in documents)
            {
                writer.AddDocument([new TextField(field, text, Field.Store.NO)]);
            }
        }

        return DirectoryReader.Open(directory);
    }

    /// <summary>Replaces the last letter with one that is not already there.</summary>
    private static string Misspell(string word) => word[..^1] + (word[^1] == 'q' ? 'j' : 'q');

    /// <summary>Every distinct letters-only text one substitution, insertion or deletion away from <paramref name="word"/>.</summary>
    private static IEnumerable<string> OneEditNeighbours(string word)
    {
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        for (int i = 0; i <= word.Length; i++)
        {
            for (char c = 'a'; c <= 'z'; c++)
            {
                seen.Add(word.Insert(i, c.ToString()));
                if (i < word.Length && word[i] != c)
                {
                    seen.Add(word[..i] + c + word[(i + 1)..]);
                }
            }

            if (i < word.Length)
            {
                seen.Add(word.Remove(i, 1));
            }
        }

        seen.Remove(word);
        return seen;
    }
}
