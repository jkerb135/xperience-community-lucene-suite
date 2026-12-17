using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The admin client's strings stay whole: the client resource holds exactly the keys the React screens use, none empty, every
/// counted text has its one and other forms, and every call passes exactly the placeholders and links its text has.
/// </summary>
public sealed partial class AdminClientLocalizationConventionTests
{
    private static readonly string Client = Path.Combine(LocalizationConventionTests.RepositoryRoot(), "src", "XperienceCommunity.Lucene.Suite.Admin", "Client", "src");

    /// <summary>The plural endings i18next appends to a counted text's key in English.</summary>
    private static readonly string[] PluralEndings = ["_one", "_other"];

    // Bug: a key is used but missing, so an editor reads the raw key; or a key is left behind, so translators translate dead text.
    [Fact]
    public void EveryKeyTheClientUses_IsInTheClientResource_WhichHoldsNoOtherKey_AndNoEmptyValue()
    {
        var used = Sources().SelectMany(file => KeyLiteral().Matches(file.Text).Select(match => match.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(used, ClientText.English.Keys.Select(BaseKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.All(ClientText.English, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Value), $"{entry.Key} is empty."));
    }

    // Bug: a counted text has only one form, so "1 results" or "2 result" shows; or it also exists uncounted and the count is ignored.
    [Fact]
    public void EveryCountedText_HasItsOneAndOtherForm_AndNoUncountedOne()
    {
        var counted = ClientText.English.Keys.Where(IsPlural).Select(BaseKey).Distinct(StringComparer.Ordinal);

        Assert.All(counted, key =>
        {
            Assert.All(PluralEndings, ending => Assert.True(ClientText.English.ContainsKey(key + ending), $"{key}{ending} is missing."));
            Assert.False(ClientText.English.ContainsKey(key), $"{key} also exists without a count.");
        });
    }

    // Bug: a call passes a value under another name than its text's placeholder, so "{{name}}" shows; or a link's tag has no element, so the link text vanishes.
    [Fact]
    public void EveryCall_PassesExactlyThePlaceholdersAndLinksOfItsText()
    {
        var problems = Sources().SelectMany(file => Calls(file.Text).Select(call => (file.Name, call)))
            .Select(entry => Problem(entry.call) is { } problem ? $"{entry.Name}: {entry.call.Key}: {problem}" : null)
            .OfType<string>();

        Assert.Empty(problems);
    }

    /// <summary>Why a call does not fit its key's text, or null when it does.</summary>
    /// <param name="call">A call of the text helper or a Trans element.</param>
    /// <returns>The mismatch, worded for the failure message; null when names, count and links match.</returns>
    private static string? Problem(KeyCall call)
    {
        string[] forms = ClientText.English.TryGetValue(call.Key, out string? single)
            ? [single]
            : [.. PluralEndings.Select(ending => ClientText.English.GetValueOrDefault(call.Key + ending)).OfType<string>()];
        if (forms.Length == 0)
        {
            return "no text";
        }

        bool plural = single is null;
        var placeholders = forms.SelectMany(form => Placeholder().Matches(form).Select(match => match.Groups[1].Value)).Append(plural ? "count" : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var tags = forms.SelectMany(form => Tag().Matches(form).Select(match => match.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);

        return call.Values is null ? "values are not an object literal"
            : !placeholders.SetEquals(call.Values) ? $"passes [{string.Join(", ", call.Values.Order())}], the text has [{string.Join(", ", placeholders.Order())}]"
            : !tags.SetEquals(call.Components) ? $"passes components [{string.Join(", ", call.Components.Order())}], the text has [{string.Join(", ", tags.Order())}]"
            : null;
    }

    /// <summary>
    /// The key uses of a source: each <c>text("key", { … })</c> call with the names its values object passes, each Trans element with
    /// its values and components, and each key written anywhere else (a key a table or a variable hands to the helper), which passes nothing.
    /// </summary>
    /// <param name="source">A source text without comments.</param>
    /// <returns>One use per key literal.</returns>
    private static IEnumerable<KeyCall> Calls(string source)
    {
        foreach (Match match in KeyLiteral().Matches(source))
        {
            string key = match.Groups[1].Value;
            string before = source[..match.Index].TrimEnd();
            if (before.EndsWith("text(", StringComparison.Ordinal))
            {
                string rest = source[(match.Index + match.Length)..].TrimStart();
                yield return new KeyCall(key, rest.StartsWith(')') ? [] : rest.StartsWith(',') && rest[1..].TrimStart().StartsWith('{') ? Names(rest[(rest.IndexOf('{') + 1)..]) : null, []);
            }
            else if (before.EndsWith("i18nKey=", StringComparison.Ordinal))
            {
                int start = source.LastIndexOf("<Trans", match.Index, StringComparison.Ordinal);
                string element = source[start..ElementEnd(source, start)];
                yield return new KeyCall(key, Attribute(element, "values") ?? [], Attribute(element, "components") ?? []);
            }
            else
            {
                yield return new KeyCall(key, [], []);
            }
        }
    }

    /// <summary>Where a self-closing JSX element ends: its <c>/&gt;</c> outside the braces of its attributes.</summary>
    /// <param name="source">The source text.</param>
    /// <param name="start">The position of the element's <c>&lt;</c>.</param>
    /// <returns>The position of the element's closing <c>/&gt;</c>.</returns>
    private static int ElementEnd(string source, int start)
    {
        int depth = 0;
        for (int i = start; i < source.Length - 1; i++)
        {
            char c = source[i];
            if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
            }
            else if (depth == 0 && c == '/' && source[i + 1] == '>')
            {
                return i;
            }
        }

        throw new InvalidOperationException("Unclosed element.");
    }

    /// <summary>The property names of a JSX attribute's object literal, as in <c>values={{ a, b: c }}</c>.</summary>
    /// <param name="element">The element's source.</param>
    /// <param name="name">The attribute name.</param>
    /// <returns>The names; null without the attribute.</returns>
    private static IReadOnlyList<string>? Attribute(string element, string name)
    {
        int at = element.IndexOf(name + "={{", StringComparison.Ordinal);
        return at < 0 ? null : Names(element[(at + name.Length + 3)..]);
    }

    /// <summary>The property names of an object literal whose opening brace was just passed: a shorthand name or the name before a colon.</summary>
    /// <param name="source">The source right after the opening brace.</param>
    /// <returns>The names in order; a spread is returned as <c>...</c>, which matches no placeholder.</returns>
    private static IReadOnlyList<string> Names(string source)
    {
        List<string> names = [];
        int depth = 0, start = 0;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c is '"' or '\'' or '`')
            {
                // Skips a string literal; a template literal's holes hold no commas the names depend on.
                for (i++; source[i] != c; i += source[i] == '\\' ? 2 : 1)
                {
                }
            }
            else if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ',' or ')' or ']' or '}' && depth == 0)
            {
                string part = source[start..i].Trim();
                if (part.Length > 0)
                {
                    names.Add(part.StartsWith("...", StringComparison.Ordinal) ? "..." : PropertyName().Match(part).Groups[1].Value);
                }

                if (c != ',')
                {
                    return names;
                }

                start = i + 1;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
            }
        }

        throw new InvalidOperationException("Unclosed object literal.");
    }

    /// <summary>Whether a resource key is a plural form of a counted text.</summary>
    /// <param name="key">A resource key.</param>
    /// <returns>True when it ends with a plural ending.</returns>
    private static bool IsPlural(string key) => PluralEndings.Any(ending => key.EndsWith(ending, StringComparison.Ordinal));

    /// <summary>The key a call uses for a resource key: without its plural ending.</summary>
    /// <param name="key">A resource key.</param>
    /// <returns>The key the code writes.</returns>
    private static string BaseKey(string key) => PluralEndings.FirstOrDefault(key.EndsWith) is { } ending ? key[..^ending.Length] : key;

    /// <summary>The client's shipped TypeScript sources without their comments: every .ts and .tsx file except tests and the test setup.</summary>
    /// <returns>The file name and text of each file.</returns>
    internal static IEnumerable<(string Name, string Text)> Sources() =>
        Directory.EnumerateFiles(Client, "*.ts*", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith(".test.ts", StringComparison.Ordinal) && !path.EndsWith(".d.ts", StringComparison.Ordinal) && Path.GetFileName(path) != "test-english.ts")
            .Select(path => (Path.GetFileName(path), Comment().Replace(File.ReadAllText(path), string.Empty)));

    /// <summary>A key use and the names it passes.</summary>
    /// <param name="Key">The key as written, without a plural ending.</param>
    /// <param name="Values">The names of the values passed; null when they are not an object literal the check can read.</param>
    /// <param name="Components">The names of the elements a Trans passes for the text's tags.</param>
    private sealed record KeyCall(string Key, IReadOnlyList<string>? Values, IReadOnlyList<string> Components);

    /// <summary>A key written as a string literal.</summary>
    [GeneratedRegex(@"""(lucenesuite\.client\.[\w.\-]*[\w\-])""")]
    private static partial Regex KeyLiteral();

    /// <summary>An i18next placeholder, as in <c>{{name}}</c>.</summary>
    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex Placeholder();

    /// <summary>A Trans tag a text wraps around a link or a styled part, as in <c>&lt;settings&gt;</c>, or places one at, as in <c>&lt;source/&gt;</c>.</summary>
    [GeneratedRegex(@"<(\w+)\s*/?>")]
    private static partial Regex Tag();

    /// <summary>The name of an object literal property: shorthand, or before the colon.</summary>
    [GeneratedRegex(@"^([\w$]+)")]
    private static partial Regex PropertyName();

    /// <summary>A line or block comment (not the <c>//</c> of a URL or inside a string, which the sources do not hold).</summary>
    [GeneratedRegex(@"/\*[\s\S]*?\*/|(?<![:""'])//[^\n]*")]
    private static partial Regex Comment();
}

/// <summary>The admin client's English strings, as the tests read them without a running Kentico.</summary>
internal static class ClientText
{
    /// <summary>Every key and English value of the client resource file.</summary>
    internal static readonly IReadOnlyDictionary<string, string> English =
        new ResourceManager(typeof(LuceneSuiteAdminClientResources)).GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!, StringComparer.Ordinal);
}
