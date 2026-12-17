namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Creates, reads, updates, deletes and validates search rules from code, with typed conditions and actions. Registered by AddLuceneSuite.
/// It checks no permissions: code acting for a user checks them first.
/// </summary>
public interface ISuiteRuleService
{
    /// <summary>Checks a rule as saving would, without saving it.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Every reason the rule cannot be saved; empty when it can.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="rule"/> is null.</exception>
    Task<IReadOnlyList<SuiteRuleError>> ValidateAsync(SuiteRule rule, CancellationToken cancellationToken = default);

    /// <summary>Saves a new rule when it is valid; searches use it from then on.</summary>
    /// <param name="rule">The rule; its <see cref="SuiteRule.Guid"/> is kept when set and generated when empty.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The rule as saved, or every error when nothing was saved, including a GUID another rule already has.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="rule"/> is null.</exception>
    Task<SuiteRuleResult> CreateAsync(SuiteRule rule, CancellationToken cancellationToken = default);

    /// <summary>Replaces the stored rule with the same <see cref="SuiteRule.Guid"/> when the new values are valid; searches use them from then on.</summary>
    /// <param name="rule">The rule's new values.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The rule as saved, or every error when nothing was saved, including a GUID no rule has.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="rule"/> is null.</exception>
    Task<SuiteRuleResult> UpdateAsync(SuiteRule rule, CancellationToken cancellationToken = default);

    /// <summary>Reads a rule. Conditions and actions whose types are no longer registered are kept as stored, and an update writes them back unchanged.</summary>
    /// <param name="guid">The rule's GUID.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The rule, or null when none has the GUID.</returns>
    /// <exception cref="InvalidOperationException">When the stored rule is not valid, for example after a hand edit of the database.</exception>
    Task<SuiteRule?> GetAsync(Guid guid, CancellationToken cancellationToken = default);

    /// <summary>Reads the rules of an index, by priority; stored rules that are not valid are left out, as searches leave them out.</summary>
    /// <param name="indexName">The index name, ignoring case.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The rules; empty when the index has none.</returns>
    Task<IReadOnlyList<SuiteRule>> ListAsync(string indexName, CancellationToken cancellationToken = default);

    /// <summary>Deletes a rule; searches stop using it.</summary>
    /// <param name="guid">The rule's GUID.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <returns>True when the rule was deleted; false when none has the GUID.</returns>
    Task<bool> DeleteAsync(Guid guid, CancellationToken cancellationToken = default);
}
