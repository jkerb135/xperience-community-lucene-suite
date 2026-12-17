using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using XperienceCommunity.Lucene.Suite.Widgets.Localization;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The visitor string contract stays whole: the shipped resource, the key constants, the package's use of them and the documented key table
/// list the same keys, the scripts' English table and types match the resource, and no view, component or other script writes a shipped
/// English text itself.
/// </summary>
public sealed partial class LocalizationConventionTests
{
    private static readonly string Root = RepositoryRoot();

    private static readonly string Package = Path.Combine(Root, "src", "XperienceCommunity.Lucene.Suite.Widgets");

    /// <summary>The source of the scripts' strings module, which holds their English table and string types.</summary>
    private static readonly string TextModule = Path.Combine(Package, "Client", "src", "lucene-suite-text.ts");

    /// <summary>Name and value of every key constant.</summary>
    private static readonly (string Name, string Key)[] Constants = [.. typeof(LuceneSuiteStringKeys)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral)
        .Select(field => (field.Name, (string)field.GetRawConstantValue()!))];

    [Fact]
    public void ShippedResourceKeys_AreTheKeyConstants_WithEveryPluralAsOneAndOther()
    {
        var expected = Constants.SelectMany(constant => LuceneSuiteStringKeys.Plurals.Contains(constant.Key)
            ? new[] { constant.Key + ".One", constant.Key + ".Other" }
            : [constant.Key]);

        Assert.Equal(expected.Order(StringComparer.Ordinal), LuceneSuiteStrings.ShippedKeys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryKeyConstant_IsUsedByThePackage()
    {
        string code = string.Join('\n', Directory.EnumerateFiles(Package, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".cshtml", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => Path.GetFileName(path) != "LuceneSuiteStringKeys.cs")
            .Select(path => Comment().Replace(File.ReadAllText(path), string.Empty)));

        Assert.All(Constants, constant => Assert.True(code.Contains($"LuceneSuiteStringKeys.{constant.Name}", StringComparison.Ordinal), $"{constant.Name} is not used."));
    }

    [Fact]
    public void EveryShippedKey_IsInTheDocumentedKeyTable()
    {
        string docs = File.ReadAllText(Path.Combine(Root, "docs", "localization.md"));

        Assert.All(LuceneSuiteStrings.ShippedKeys, key => Assert.True(docs.Contains($"| `{key}` |", StringComparison.Ordinal), $"{key} is not in docs/localization.md."));
    }

    [Fact]
    public void ViewsAndComponents_WriteNoShippedEnglishText()
    {
        // The words of every shipped string between its placeholders, long enough not to match unrelated identifiers.
        var fragments = LuceneSuiteStrings.ShippedKeys
            .SelectMany(key => Placeholder().Split(LuceneSuiteStrings.ShippedString(key)!))
            .Select(fragment => fragment.Trim(' ', '.', ',', ':', '?', '(', ')', '“', '”'))
            .Where(fragment => fragment.Length >= 4)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var files = Directory.EnumerateFiles(Path.Combine(Package, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Package, "Components"), "*.cs"))
            .Concat(Directory.EnumerateFiles(Path.Combine(Package, "PageBuilder"), "*.cs"))
            .Append(Path.Combine(Package, "Assets", "LuceneSuiteHtmlHelper.cs"));

        var found = files
            .SelectMany(path => Texts(path).SelectMany(text => fragments
                // Whole words only: not part of an identifier, a member access, a path, a CSS class or a resource key.
                .Where(fragment => Regex.IsMatch(text, $@"(?<![\w.\-/$]){Regex.Escape(fragment)}(?![\w.\-/$])"))
                .Select(fragment => $"{Path.GetRelativePath(Package, path)}: \"{fragment}\"")))
            .ToArray();

        Assert.True(found.Length == 0, "Shipped English written directly: " + string.Join(", ", found));
    }

    [Fact]
    public void ScriptEnglishTable_HoldsTheScriptKeys_WithTheirShippedEnglish()
    {
        var table = JsonNode.Parse(EnglishTable().Match(File.ReadAllText(TextModule)).Groups[1].Value)!;
        var expected = new JsonObject(LuceneSuiteText.ScriptKeys.Select(key => KeyValuePair.Create(key, LuceneSuiteStringKeys.Plurals.Contains(key)
            ? new JsonObject(LuceneSuiteStrings.ShippedKeys
                .Where(full => full.StartsWith(key + ".", StringComparison.Ordinal))
                .Select(full => KeyValuePair.Create(full[(key.Length + 1)..].ToLowerInvariant(), (JsonNode?)JsonValue.Create(LuceneSuiteStrings.ShippedString(full)))))
            : (JsonNode?)JsonValue.Create(LuceneSuiteStrings.ShippedString(key)))));

        Assert.True(JsonNode.DeepEquals(expected, table), $"lucene-suite-text.ts English table {table.ToJsonString()} is not the resource's {expected.ToJsonString()}.");
    }

    [Fact]
    public void ScriptStringTypes_ListTheScriptKeys_AndThePluralOnes()
    {
        string module = File.ReadAllText(TextModule);

        var typed = QuotedKey().Matches(ValuesType().Match(module).Groups[1].Value).Select(match => match.Groups[1].Value);
        var plural = QuotedKey().Matches(PluralType().Match(module).Groups[1].Value).Select(match => match.Groups[1].Value);

        Assert.Equal(LuceneSuiteText.ScriptKeys.Order(StringComparer.Ordinal), typed.Order(StringComparer.Ordinal));
        Assert.Equal(LuceneSuiteText.ScriptKeys.Intersect(LuceneSuiteStringKeys.Plurals).Order(StringComparer.Ordinal), plural.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ShippedScripts_OtherThanTheStringsModule_WriteNoEnglishTextOfTheScriptStrings()
    {
        var fragments = LuceneSuiteStrings.ShippedKeys
            .Where(full => LuceneSuiteText.ScriptKeys.Any(key => full == key || full.StartsWith(key + ".", StringComparison.Ordinal)))
            .SelectMany(full => Placeholder().Split(LuceneSuiteStrings.ShippedString(full)!))
            .Select(fragment => fragment.Trim(' ', '.', ',', ':', '?'))
            .Where(fragment => fragment.Length >= 4)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var scripts = Directory.EnumerateFiles(Path.Combine(Package, "wwwroot"), "*.js").Where(path => Path.GetFileName(path) != "lucene-suite-text.js").ToArray();

        var found = scripts
            .SelectMany(path => ScriptLiteral().Matches(ScriptComment().Replace(File.ReadAllText(path), string.Empty))
                .SelectMany(literal => fragments
                    .Where(fragment => Regex.IsMatch(literal.Value, $@"(?<![\w.\-/$]){Regex.Escape(fragment)}(?![\w.\-/$])"))
                    .Select(fragment => $"{Path.GetFileName(path)}: \"{fragment}\"")))
            .ToArray();

        Assert.NotEmpty(scripts);
        Assert.True(found.Length == 0, "Script strings written directly: " + string.Join(", ", found));
    }

    /// <summary>
    /// The texts a file shows: in a view, the markup text between tags and the attribute values, without Razor code; in C#, the string literals
    /// outside comments and log calls, whose text stays English.
    /// </summary>
    private static IEnumerable<string> Texts(string path)
    {
        string content = Comment().Replace(File.ReadAllText(path), string.Empty);
        return path.EndsWith(".cshtml", StringComparison.Ordinal)
            ? MarkupText().Matches(RazorCode().Replace(content, " ")).Select(match => match.Groups[1].Value).Where(text => text.IndexOfAny(['(', ')', '{', '}', ';']) < 0)
            : StringLiteral().Matches(LogCall().Replace(content, " ")).Select(match => match.Groups[1].Value);
    }

    /// <summary>The repository root: the nearest folder above the test output that holds the solution. Release builds hide the source path.</summary>
    /// <exception cref="DirectoryNotFoundException">No folder above the test output holds the solution.</exception>
    internal static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "XperienceCommunity.Lucene.Suite.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException($"No solution file above {AppContext.BaseDirectory}.");
    }

    /// <summary>A placeholder such as <c>{count}</c>.</summary>
    [GeneratedRegex(@"\{[a-z]+\}")]
    private static partial Regex Placeholder();

    /// <summary>A C# line comment (not the <c>//</c> of a URL) or a Razor comment.</summary>
    [GeneratedRegex(@"(?<!:)//[^\n]*|@\*[\s\S]*?\*@")]
    private static partial Regex Comment();

    /// <summary>A Razor expression or statement start such as <c>@Model.Search.Link(1)</c> or <c>@if (x)</c>.</summary>
    [GeneratedRegex(@"@\w+(?:\.\w+|\([^()]*\)|\[[^\]]*\])*")]
    private static partial Regex RazorCode();

    /// <summary>A logger call up to the end of its statement.</summary>
    [GeneratedRegex(@"\.Log\w+\([^;]*;")]
    private static partial Regex LogCall();

    /// <summary>Text between two tags, or a quoted attribute value.</summary>
    [GeneratedRegex(@"(?:>|="")([^<""]+)")]
    private static partial Regex MarkupText();

    /// <summary>The English table of the scripts' strings module, a JSON object.</summary>
    [GeneratedRegex(@"const ENGLISH = Object\.freeze\((\{[\s\S]*?\n\})\);")]
    private static partial Regex EnglishTable();

    /// <summary>The body of the <c>SuiteStringValues</c> type.</summary>
    [GeneratedRegex(@"export type SuiteStringValues = \{([\s\S]*?)\n\};")]
    private static partial Regex ValuesType();

    /// <summary>The definition of the <c>PluralKey</c> type.</summary>
    [GeneratedRegex(@"export type PluralKey = ([^;]*);")]
    private static partial Regex PluralType();

    /// <summary>A double-quoted key such as <c>"Autocomplete.Recent"</c>.</summary>
    [GeneratedRegex(@"""([\w.]+)""")]
    private static partial Regex QuotedKey();

    /// <summary>A JavaScript block comment, or a line comment that is not the <c>//</c> of a URL.</summary>
    [GeneratedRegex(@"/\*[\s\S]*?\*/|(?<![:""'\\])//[^\n]*")]
    private static partial Regex ScriptComment();

    /// <summary>A JavaScript string or template literal.</summary>
    [GeneratedRegex(@"""((?:[^""\\\n]|\\.)*)""|'((?:[^'\\\n]|\\.)*)'|`((?:[^`\\]|\\.)*)`")]
    private static partial Regex ScriptLiteral();

    /// <summary>A C# string literal.</summary>
    [GeneratedRegex(@"""((?:[^""\\\n]|\\.)*)""")]
    private static partial Regex StringLiteral();
}
