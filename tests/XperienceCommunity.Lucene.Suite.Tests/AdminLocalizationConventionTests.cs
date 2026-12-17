using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;

using CMS.Base;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The admin's server strings stay whole: the registered English resource holds exactly the keys the admin's code uses, none empty, and every
/// call fills each placeholder of its key.
/// </summary>
public sealed partial class AdminLocalizationConventionTests
{
    private static readonly string Admin = Path.Combine(LocalizationConventionTests.RepositoryRoot(), "src", "XperienceCommunity.Lucene.Suite.Admin");

    // Bug: a resource is registered for the wrong side or language, so the admin shows its keys instead of English.
    [Theory]
    [InlineData(typeof(LuceneSuiteAdminResources), LocalizationTarget.Server)]
    [InlineData(typeof(LuceneSuiteAdminClientResources), LocalizationTarget.Client)]
    public void EachEnglishResource_IsRegisteredForItsSide(Type resource, LocalizationTarget target)
    {
        // The attribute keeps its target internally, so read the constructor arguments as written.
        var registration = Assert.Single(resource.Assembly.GetCustomAttributesData(), a => a.AttributeType == typeof(RegisterLocalizationResourceAttribute)
            && Equals(a.ConstructorArguments[0].Value, resource));

        Assert.Equal(target, (LocalizationTarget)registration.ConstructorArguments[1].Value!);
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

    // Bug: an English editor reads a validator's reason worded differently in the admin than developers read it, or one reason hides another.
    [Fact]
    public void EveryValidatorReason_HasAUniqueCode_AndTheAdminWordsItInEnglishAsTheValidatorDoes()
    {
        Assert.Equal(AdminText.Reasons.Count(), AdminText.Reasons.Select(reason => reason.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(AdminText.Reasons, reason => Assert.Equal(reason.English, AdminText.English[LuceneSuiteAdminResources.ValidationPrefix + reason.Code]));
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

    // Bug: a label, column, action, dialog or message is written in C#, so an editor with another admin language still reads English.
    [Fact]
    public void NoVisibleText_IsWrittenInTheAdminsCode_ExceptTheListedEnglishOnes()
    {
        var english = SourceFiles().SelectMany(file => Literal().Matches(file.Text)
                .Where(match => LooksLikeText(match.Groups[1].Length > 0 ? Hole().Replace(match.Groups[2].Value, string.Empty) : match.Groups[2].Value))
                .Select(match => $"{file.Name}: {match.Value}"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(StaysEnglish.Keys.Order(StringComparer.Ordinal), english);
    }

    /// <summary>The literals in the admin's code that read as English text but are not shown to editors, each with the reason.</summary>
    private static readonly Dictionary<string, string> StaysEnglish = new(StringComparer.Ordinal)
    {
        ["IndexSettingsEditModel.cs: \"Only valid field weights can be stored.\""] = "Developer exception: the caller passed an unchecked model.",
        ["StopwordSetEditModel.cs: \"Only a valid result can be applied.\""] = "Developer exception: the caller passed an unchecked result.",
        ["QueryTesterPage.cs: $\"PageSize must be between 1 and {MaxPageSize}.\""] = "Developer exception: the page offers only valid page sizes.",
        ["QueryTesterPage.cs: $\"Lucene index {IndexIdentifier} does not exist.\""] = "Developer exception: the page validated the index before.",
        ["SearchReportsPage.cs: $\"Lucene index {IndexIdentifier} does not exist.\""] = "Developer exception: the page validated the index before.",
        ["SiteSearchIndexListingPage.cs: \"Lucene index statistics are unavailable.\""] = "Log entry for developers.",
        ["RuleListing.cs: $\"Index: {indexName}. {action}: {changes.Count} changed, {failed.Count} failed.\""] = "Event log entry.",
        ["RuleListing.cs: \"Failed:\""] = "Event log entry.",
        ["RuleListing.cs: $\"{header} (part {i + 1} of {parts.Count}){part}\""] = "Event log entry.",
        ["RuleListing.cs: $\"{before.Id} · {before.Name} · deleted (priority {before.Priority}, enabled {before.Enabled}, valid from {Date(before.ValidFromUtc)}, valid until {Date(before.ValidUntilUtc)})\""] = "Event log entry.",
        ["RuleListing.cs: \"yyyy-MM-dd HH:mm\""] = "Date format of the event log entry.",
        ["RuleListing.cs: \"All\""] = "Status filter value the client sends, not shown.",
        ["RuleSectionValidator.cs: \"actions.\""] = "JSON path prefix.",
        ["SearchEditModel.cs: \"hits.\""] = "JSON path prefix.",
        ["SearchListingPage.cs: \"Status\""] = "Column name; its caption comes from the resource.",
        ["RulePropertiesSample.cs: \"Phrase\""] = "Sample stand-in for a site developer's properties class, whose labels are the developer's own.",
        ["RulePropertiesSample.cs: \"Text the query must contain.\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"Minimum results\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"Match whole words\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"Channel\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"Device\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"any;Any device\\r\\ndesktop;Desktop\\r\\nmobile;Mobile\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"Notes\""] = "Sample stand-in for a site developer's properties class.",
        ["RulePropertiesSample.cs: \"Website\""] = "Sample stand-in for a site developer's options provider.",
        ["RulePropertiesSample.cs: \"Mobile app\""] = "Sample stand-in for a site developer's options provider.",
    };

    /// <summary>Whether a literal's text, interpolation holes removed, reads as words: two words, a sentence end, or one capitalized word.</summary>
    /// <param name="text">The literal's text.</param>
    /// <returns>True for text an editor could read.</returns>
    private static bool LooksLikeText(string text) => !text.StartsWith("lucenesuite.", StringComparison.Ordinal) && Words().IsMatch(text);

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
    private static IEnumerable<string> Sources() => SourceFiles().Select(file => file.Text);

    /// <summary>The admin's C# files by name, without their comments and raw string literals (JSON examples).</summary>
    /// <returns>The file name and text of each file.</returns>
    private static IEnumerable<(string Name, string Text)> SourceFiles() =>
        Directory.EnumerateFiles(Admin, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => (Path.GetFileName(path), RawLiteral().Replace(Comment().Replace(File.ReadAllText(path), string.Empty), string.Empty)));

    /// <summary>A regular or interpolated string literal: group 1 holds the <c>$</c>, group 2 the text.</summary>
    [GeneratedRegex(@"(\$?)""((?:[^""\\\n]|\\.)*)""")]
    private static partial Regex Literal();

    /// <summary>A raw string literal.</summary>
    [GeneratedRegex(@"""""""[\s\S]*?""""""")]
    private static partial Regex RawLiteral();

    /// <summary>An interpolation hole.</summary>
    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Hole();

    /// <summary>Two words, a word ending a sentence, or one capitalized word alone.</summary>
    [GeneratedRegex(@"[A-Za-z]\s+[A-Za-z]|[A-Za-z][.!?:]$|^[A-Z][a-z]+$")]
    private static partial Regex Words();

    /// <summary>A key written as a string literal; a prefix, which ends with a dot, is not a key.</summary>
    [GeneratedRegex(@"""(lucenesuite\.admin\.[\w.\-]*[\w\-])""")]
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

    /// <summary>Keys the admin builds rather than writes out: one per failure reason of the validators.</summary>
    internal static IEnumerable<string> Generated => Reasons.Select(reason => LuceneSuiteAdminResources.ValidationPrefix + reason.Code);

    /// <summary>Every failure reason the validators report.</summary>
    internal static IEnumerable<ValidationText> Reasons =>
        typeof(ValidationTexts).GetFields(BindingFlags.Public | BindingFlags.Static).Select(member => (ValidationText)member.GetValue(null)!);

    /// <summary>Resolves the <c>{$key$}</c> expressions in a text to their English strings, as Kentico shows them to an English editor.</summary>
    /// <param name="text">A text with expressions, such as a page name or a field label.</param>
    /// <returns>The English text.</returns>
    internal static string Resolve(string? text) => Expression().Replace(text ?? string.Empty, match => English[match.Groups[1].Value]);

    /// <summary>A Kentico localization expression.</summary>
    [GeneratedRegex(@"\{\$([^$]+)\$\}")]
    private static partial Regex Expression();
}
