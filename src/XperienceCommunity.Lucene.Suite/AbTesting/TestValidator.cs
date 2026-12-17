using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>The checks a test and its variants pass before they are saved or searched: the admin's editor and code share them.</summary>
internal static class TestValidator
{
    /// <summary>Key of the variant that keeps the index as it is.</summary>
    public const string Control = "control";

    /// <summary>Fewest variants of a test, control included.</summary>
    public const int MinVariants = 2;

    /// <summary>Most variants of a test, control included.</summary>
    public const int MaxVariants = 4;

    /// <summary>The keys a variant may have, control first.</summary>
    public static readonly IReadOnlyList<string> VariantKeys = [Control, "b", "c", "d"];

    /// <summary>Checks a test's name and variants, reporting every error found.</summary>
    /// <param name="displayName">The test's name.</param>
    /// <param name="variants">The variants, in the order the editor shows them.</param>
    /// <returns>
    /// Every error, each at its path: <c>name</c>, <c>variants</c> (count, control, sum), <c>variants[i].key</c>, <c>variants[i].name</c> or
    /// <c>variants[i].trafficPercent</c>; empty when the test is valid.
    /// </returns>
    public static IReadOnlyList<RuleError> Validate(string? displayName, IReadOnlyList<TestVariantDefinition> variants)
    {
        var errors = new List<RuleError>();
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > TestInfo.DisplayNameMaxLength)
        {
            errors.Add(ValidationTexts.RequiredMaxLength.At("name", TestInfo.DisplayNameMaxLength));
        }

        if (variants.Count is < MinVariants or > MaxVariants)
        {
            errors.Add(ValidationTexts.TestVariantCount.At("variants", MinVariants, MaxVariants));
        }

        // A second "control" is reported as a taken key below, so only a missing one is reported here.
        if (!variants.Any(variant => variant.Key == Control))
        {
            errors.Add(ValidationTexts.TestControl.At("variants"));
        }

        // Summed as long, so huge percents cannot overflow.
        long sum = variants.Sum(variant => (long)variant.TrafficPercent);
        if (sum != 100)
        {
            errors.Add(ValidationTexts.TestPercentSum.At("variants", sum));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < variants.Count; i++)
        {
            var variant = variants[i];
            string path = $"variants[{i}]";
            if (!VariantKeys.Contains(variant.Key, StringComparer.Ordinal))
            {
                errors.Add(ValidationTexts.TestVariantKey.At(path + ".key", string.Join(", ", VariantKeys)));
            }
            else if (!seen.Add(variant.Key))
            {
                errors.Add(ValidationTexts.TestVariantKeyTaken.At(path + ".key", variant.Key));
            }

            if (string.IsNullOrWhiteSpace(variant.DisplayName) || variant.DisplayName.Length > TestVariantInfo.DisplayNameMaxLength)
            {
                errors.Add(ValidationTexts.RequiredMaxLength.At(path + ".name", TestVariantInfo.DisplayNameMaxLength));
            }

            if (variant.TrafficPercent is < 1 or > 100)
            {
                errors.Add(ValidationTexts.OneTo.At(path + ".trafficPercent", 100));
            }
        }

        return errors;
    }
}
