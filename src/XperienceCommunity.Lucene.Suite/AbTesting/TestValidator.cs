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

    /// <summary>Checks a test's name and variants, and each variant's changes, reporting every error found.</summary>
    /// <param name="displayName">The test's name.</param>
    /// <param name="variants">The variants, in the order the editor shows them.</param>
    /// <param name="context">
    /// The index's rules and the registered ranking methods, to check the rules and the ranking method a variant names; null checks only the
    /// changes' shape and ranges (searches do so, and fall back to the standard ranking for an unregistered method).
    /// </param>
    /// <returns>
    /// Every error, each at its path: <c>name</c>, <c>variants</c> (count, control, sum), <c>variants[i].key</c>, <c>variants[i].name</c>,
    /// <c>variants[i].trafficPercent</c> or under <c>variants[i].changes</c>; empty when the test is valid.
    /// </returns>
    public static IReadOnlyList<RuleError> Validate(string? displayName, IReadOnlyList<TestVariantDefinition> variants, TestChangeContext? context = null)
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

            errors.AddRange(CheckChanges(variant, path + ".changes", context));
        }

        return errors;
    }

    /// <summary>Checks one variant's changes.</summary>
    /// <param name="variant">The variant.</param>
    /// <param name="path">Path of its changes.</param>
    /// <param name="context">The index's rules and the registered ranking methods, or null to check shape and ranges only.</param>
    /// <returns>Every error found.</returns>
    private static IEnumerable<RuleError> CheckChanges(TestVariantDefinition variant, string path, TestChangeContext? context)
    {
        var (changes, errors) = TestVariantChanges.Parse(variant.Changes, path);
        if (changes is null)
        {
            return errors;
        }

        // The control is the index as visitors get it today, so it is the baseline every variant is compared with.
        if (variant.Key == Control)
        {
            return changes.IsEmpty ? [] : [ValidationTexts.TestControlChanges.At(path)];
        }

        if (context is null)
        {
            return [];
        }

        var found = new List<RuleError>();
        if (changes.RankingMethod is { } method && !context.IsRankingMethod(method))
        {
            found.Add(ValidationTexts.TestRankingUnregistered.At(path + ".rankingMethod", method));
        }

        // Turning on an enabled rule would change nothing, and listing only disabled rules keeps variant-only rules away from the control.
        found.AddRange(CheckRules(changes.RulesOff, path + ".rulesOff", context, enabled: true, ValidationTexts.TestRuleNotEnabled));
        found.AddRange(CheckRules(changes.RulesOn, path + ".rulesOn", context, enabled: false, ValidationTexts.TestRuleNotDisabled));
        return found;
    }

    /// <summary>Checks that each listed rule is a rule of the index in the expected state.</summary>
    /// <param name="rules">The listed rule GUIDs.</param>
    /// <param name="path">Path of the list.</param>
    /// <param name="context">The index's rules.</param>
    /// <param name="enabled">The state each rule must be in.</param>
    /// <param name="wrongState">The error for a rule in the other state.</param>
    /// <returns>Every error found.</returns>
    private static IEnumerable<RuleError> CheckRules(IReadOnlyList<Guid> rules, string path, TestChangeContext context, bool enabled, ValidationText wrongState)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            if (!context.IndexRules.TryGetValue(rules[i], out bool state))
            {
                yield return ValidationTexts.UnknownRule.At($"{path}[{i}]");
            }
            else if (state != enabled)
            {
                yield return wrongState.At($"{path}[{i}]");
            }
        }
    }
}
