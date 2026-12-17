using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;

using CMS.Base;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The admin's server strings stay whole: the registered English resource holds exactly the keys the admin's code uses, none empty, and every
/// call fills each placeholder of its key.
/// </summary>
public sealed partial class AdminLocalizationConventionTests
{
    private static readonly string Admin = Path.Combine(LocalizationConventionTests.RepositoryRoot(), "src", "XperienceCommunity.Lucene.Suite.Admin");

    [Fact]
    public void TheEnglishResource_IsRegisteredForTheServer()
    {
        // The attribute keeps its target internally, so read the constructor arguments as written.
        var registration = Assert.Single(typeof(LuceneSuiteAdminResources).Assembly.GetCustomAttributesData(), a => a.AttributeType == typeof(RegisterLocalizationResourceAttribute));

        Assert.Equal(typeof(LuceneSuiteAdminResources), registration.ConstructorArguments[0].Value);
        Assert.Equal(LocalizationTarget.Server, (LocalizationTarget)registration.ConstructorArguments[1].Value!);
        Assert.Equal([SystemContext.SYSTEM_CULTURE_NAME], ((IEnumerable<CustomAttributeTypedArgument>)registration.ConstructorArguments[2].Value!).Select(culture => (string)culture.Value!));
    }

    [Fact]
    public void EveryKeyTheAdminUses_IsInTheEnglishResource_WhichHoldsNoOtherKey_AndNoEmptyValue()
    {
        var used = Sources().SelectMany(source => KeyLiteral().Matches(source).Select(match => match.Groups[1].Value)
                .Concat(Expression().Matches(source).Select(match => match.Groups[1].Value)))
            .Concat(AdminText.Generated)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(used, AdminText.English.Keys.Order(StringComparer.Ordinal));
        Assert.All(AdminText.English, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Value), $"{entry.Key} is empty."));
    }

    [Fact]
    public void EveryCall_FillsEachPlaceholderOfItsKey()
    {
        var calls = Sources().SelectMany(source => Call().Matches(source).Select(match =>
            (Key: match.Groups[2].Value, Arguments: match.Groups[1].Value == "Get" ? 0 : CountArguments(source, match.Index + match.Length))));
        var expressions = Sources().SelectMany(source => Expression().Matches(source).Select(match => (Key: match.Groups[1].Value, Arguments: 0)));

        Assert.All(calls.Concat(expressions), call => Assert.True(
            AdminText.English.TryGetValue(call.Key, out string? value) && Placeholders(value) == call.Arguments,
            $"{call.Key} is given {call.Arguments} values."));
    }

    /// <summary>The number of placeholders a string has: one more than its highest <c>{n}</c> index.</summary>
    /// <param name="value">A resource string.</param>
    /// <returns>The count; 0 without placeholders.</returns>
    internal static int Placeholders(string value) =>
        PlaceholderIndex().Matches(value).Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();

    /// <summary>Counts the arguments after a call's key, up to the call's closing parenthesis.</summary>
    /// <param name="source">The source text.</param>
    /// <param name="start">The position right after the key's closing quote.</param>
    /// <returns>The number of arguments after the key.</returns>
    private static int CountArguments(string source, int start)
    {
        int depth = 0, count = 0;
        for (int i = start; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '"')
            {
                // Skips a regular string literal; the calls pass no verbatim or raw literals.
                for (i++; source[i] != '"'; i += source[i] == '\\' ? 2 : 1)
                {
                }
            }
            else if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                if (depth-- == 0)
                {
                    return count;
                }
            }
            else if (c == ',' && depth == 0)
            {
                count++;
            }
        }

        throw new InvalidOperationException("Unclosed call.");
    }

    /// <summary>The admin's C# sources without their comments.</summary>
    /// <returns>One text per file.</returns>
    private static IEnumerable<string> Sources() =>
        Directory.EnumerateFiles(Admin, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => Comment().Replace(File.ReadAllText(path), string.Empty));

    /// <summary>A key written as a string literal.</summary>
    [GeneratedRegex(@"""(lucenesuite\.admin\.[\w.\-]+)""")]
    private static partial Regex KeyLiteral();

    /// <summary>A Kentico localization expression of a key, as in <c>{$lucenesuite.admin.x$}</c>.</summary>
    [GeneratedRegex(@"\{\$(lucenesuite\.admin\.[\w.\-]+)\$\}")]
    private static partial Regex Expression();

    /// <summary>A call that reads a key, up to the key's closing quote.</summary>
    [GeneratedRegex(@"\b(Get|Format)\(""(lucenesuite\.admin\.[\w.\-]+)""")]
    private static partial Regex Call();

    /// <summary>A <c>{n}</c> placeholder, with or without alignment and format.</summary>
    [GeneratedRegex(@"(?<!\{)\{(\d+)[^{}]*\}")]
    private static partial Regex PlaceholderIndex();

    /// <summary>A C# line or block comment (not the <c>//</c> of a URL).</summary>
    [GeneratedRegex(@"/\*[\s\S]*?\*/|(?<!:)//[^\n]*")]
    private static partial Regex Comment();
}

/// <summary>The admin's English strings, as the tests read them without a running Kentico.</summary>
internal static partial class AdminText
{
    /// <summary>Every key and English value of the admin's resource file.</summary>
    internal static readonly IReadOnlyDictionary<string, string> English =
        new ResourceManager(typeof(LuceneSuiteAdminResources)).GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!, StringComparer.Ordinal);

    /// <summary>Keys the admin builds rather than writes out.</summary>
    internal static IEnumerable<string> Generated => [];

    /// <summary>Resolves the <c>{$key$}</c> expressions in a text to their English strings, as Kentico shows them to an English editor.</summary>
    /// <param name="text">A text with expressions, such as a page name or a field label.</param>
    /// <returns>The English text.</returns>
    internal static string Resolve(string? text) => Expression().Replace(text ?? string.Empty, match => English[match.Groups[1].Value]);

    /// <summary>A Kentico localization expression.</summary>
    [GeneratedRegex(@"\{\$([^$]+)\$\}")]
    private static partial Regex Expression();
}
