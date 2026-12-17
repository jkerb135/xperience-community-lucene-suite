using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// The writes the A/B tests admin makes: save, start, stop, apply and delete a test. Each is checked, versioned by the test's
/// <see cref="TestInfo.Version"/> and atomic; it checks no permissions, so the admin checks them first. Each write that is made leaves one
/// event-log entry (source <c>LuceneSuite</c>) naming the test's ID, name and index: <c>TEST_SAVE</c>, <c>TEST_START</c>, <c>TEST_STOP</c>,
/// <c>TEST_APPLY</c> or <c>TEST_DELETE</c>.
/// </summary>
internal interface ISuiteTestAdmin
{
    /// <summary>
    /// Creates a Draft test, or saves an existing test's name, description and variants. A Draft's variants are checked with its index's rules
    /// and the registered ranking methods. A started test's variants and traffic split are fixed; while it runs its variants' names may change.
    /// </summary>
    /// <param name="test">The test's values; <see cref="TestEdit.TestId"/> null creates one.</param>
    /// <param name="version">The <see cref="TestInfo.Version"/> the editor loaded; ignored when creating.</param>
    /// <returns>
    /// <see cref="TestAdminOutcome.Done"/> with the saved test; <see cref="TestAdminOutcome.Invalid"/> with every error at its path;
    /// <see cref="TestAdminOutcome.NotFound"/> for no such test on the index; <see cref="TestAdminOutcome.Stale"/> when someone else saved
    /// first; <see cref="TestAdminOutcome.WrongStatus"/> when the variants of a started test would change. Nothing is written unless Done.
    /// </returns>
    TestAdminResult Save(TestEdit test, string? version);

    /// <summary>Starts a Draft test after checking it again with its index's current rules and the registered ranking methods.</summary>
    /// <param name="testId">The test.</param>
    /// <param name="version">The <see cref="TestInfo.Version"/> the page loaded.</param>
    /// <returns>
    /// Done with the running test; Invalid with the errors of the saved test; <see cref="TestAdminOutcome.AnotherRunning"/> with the index's
    /// running test when the database refuses a second one; NotFound, Stale or WrongStatus (not a Draft). Nothing is written unless Done.
    /// </returns>
    TestAdminResult Start(int testId, string? version);

    /// <summary>Stops a running test without applying a variant, recording when it stopped.</summary>
    /// <param name="testId">The test.</param>
    /// <param name="version">The <see cref="TestInfo.Version"/> the page loaded.</param>
    /// <returns>Done with the stopped test; NotFound, Stale or WrongStatus (not running). Nothing is written unless Done.</returns>
    TestAdminResult Stop(int testId, string? version);

    /// <summary>
    /// Ends a running or stopped test by applying one variant's changes to its index in one transaction: each changed setting and the ranking
    /// method into the index's stored settings, each listed rule's enabled state, and the test marked Applied. Rules deleted since are skipped.
    /// Writes one <c>TEST_APPLY</c> event-log entry listing the values before and after.
    /// </summary>
    /// <param name="testId">The test.</param>
    /// <param name="variantKey">The applied variant; never the control.</param>
    /// <param name="version">The <see cref="TestInfo.Version"/> the page loaded.</param>
    /// <returns>
    /// Done with the applied test and the skipped rules; Invalid when the changes or the resulting index settings are not valid (such as a
    /// ranking method no longer registered); NotFound (no such test or variant), Stale or WrongStatus (not running or stopped).
    /// </returns>
    /// <exception cref="Exception">A database failure propagates after the transaction is rolled back, so nothing has changed.</exception>
    TestAdminResult Apply(int testId, string variantKey, string? version);

    /// <summary>Deletes a test that is not running, with its variants and daily counts.</summary>
    /// <param name="testId">The test.</param>
    /// <param name="version">
    /// The <see cref="TestInfo.Version"/> the page loaded; null (the tests listing, which has no version) deletes only a Draft.
    /// </param>
    /// <returns>Done; NotFound; Stale when someone else changed the test; or WrongStatus while it runs, or when it is no longer a Draft and no version was given.</returns>
    TestAdminResult Delete(int testId, string? version);
}

/// <summary>The values of a test the editor saves.</summary>
/// <param name="TestId">The test, or null to create one.</param>
/// <param name="IndexName">The test's index; a new test is created on it, and an existing test must be on it.</param>
/// <param name="DisplayName">The test's name.</param>
/// <param name="Description">Optional notes; blank stores none.</param>
/// <param name="Variants">The variants in the editor's order, control included.</param>
internal sealed record TestEdit(int? TestId, string IndexName, string DisplayName, string? Description, IReadOnlyList<TestVariantDefinition> Variants);

/// <summary>How a test write ended.</summary>
internal enum TestAdminOutcome
{
    /// <summary>The write was made.</summary>
    Done,

    /// <summary>The test or its changes failed validation; see <see cref="TestAdminResult.Errors"/>.</summary>
    Invalid,

    /// <summary>No such test (or variant) exists.</summary>
    NotFound,

    /// <summary>Someone else changed the test since the given version.</summary>
    Stale,

    /// <summary>The test's status does not allow the write.</summary>
    WrongStatus,

    /// <summary>Another test already runs on the index; see <see cref="TestAdminResult.RunningTest"/>.</summary>
    AnotherRunning,
}

/// <summary>The outcome of a test write and what the admin shows with it.</summary>
/// <param name="Outcome">How the write ended.</param>
internal sealed record TestAdminResult(TestAdminOutcome Outcome)
{
    /// <summary>The test as written (Done) or as stored (Stale, WrongStatus); null otherwise.</summary>
    public TestInfo? Test { get; init; }

    /// <summary>Every validation error at its path (Invalid).</summary>
    public IReadOnlyList<RuleError> Errors { get; init; } = [];

    /// <summary>The test already running on the index (AnotherRunning); null when it ended before it could be read.</summary>
    public TestInfo? RunningTest { get; init; }

    /// <summary>Rules the applied variant listed that no longer exist, so Apply skipped them.</summary>
    public IReadOnlyList<Guid> SkippedRules { get; init; } = [];
}
