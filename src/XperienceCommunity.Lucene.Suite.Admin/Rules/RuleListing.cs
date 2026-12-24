using System.Globalization;
using System.Text;

using XperienceCommunity.Lucene.Suite.Admin.Publishing;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>What a bulk command of the rules listing does.</summary>
internal enum RuleBulkAction
{
    /// <summary>Publishes now every rule that is not live; a scheduled rule keeps its unpublish date.</summary>
    Publish,

    /// <summary>Unpublishes every live rule now and turns every scheduled one back into a draft.</summary>
    Unpublish,

    /// <summary>Shifts or sets the priority.</summary>
    ChangePriority,

    /// <summary>Deletes the rules.</summary>
    Delete,
}

/// <summary>The lightweight columns of a stored rule the listing works on.</summary>
internal sealed record RuleListRow(int Id, string Name, int Priority, Publication Publication, DateTime LastModified);

/// <summary>One listing page; <see cref="Counts"/> are over the searched rules before the status filter.</summary>
internal sealed record RuleListSlice(IReadOnlyList<RuleListRow> Rows, int Total, int Page, int PageSize, RuleStatusCounts Counts);

/// <summary>Shift every priority by <see cref="Value"/>, or set it to <see cref="Value"/>.</summary>
internal sealed record RulePriorityChange(bool Set, int Value);

/// <summary>A rule a bulk command changes; <see cref="After"/> is null for Delete.</summary>
internal sealed record RuleBulkChange(RuleListRow Before, RuleListRow? After);

/// <summary>What a bulk command will do. <see cref="Error"/> refuses the whole command; <see cref="Unchanged"/> rules were already in the target state.</summary>
internal sealed record RuleBulkPlan(IReadOnlyList<RuleBulkChange> Changes, int Unchanged, IReadOnlyList<RuleBulkFailure> Failed, string? Error);

/// <summary>Status, search, sort, paging and bulk planning of the rules listing (pure; the page reads and writes the rules).</summary>
internal static class RuleListing
{
    public const int MaxQueryLength = 200;
    public const int MaxItems = 1000;
    public const int DefaultPageSize = 25;
    public const int AuditPartLength = 8000;

    /// <summary>Key of the failure reason of a selected rule that is not in the index.</summary>
    public const string NotInIndex = "lucenesuite.admin.rules.bulk.reason.notinindex";

    /// <summary>Key of the failure reason of a rule changed since the listing showed it.</summary>
    public const string ChangedBySomeoneElse = "lucenesuite.admin.rules.bulk.reason.changed";

    /// <summary>Key of the failure reason of a priority change that overflows.</summary>
    public const string OutOfRange = "lucenesuite.admin.rules.bulk.reason.outofrange";

    /// <summary>Key of the failure reason of a priority change below 1.</summary>
    public const string BelowOne = "lucenesuite.admin.rules.bulk.reason.belowone";

    /// <summary>Key of the failure reason of a rule whose save failed.</summary>
    public const string NotSaved = "lucenesuite.admin.rules.bulk.reason.notsaved";

    private static readonly int[] PageSizes = [25, 50, 100];

    /// <summary>Refuses a select-all-matching command whose match count changed since the user confirmed it.</summary>
    public static string MatchingChanged => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.matchingchanged");

    /// <summary>Refuses a priority change that is neither Shift by nor Set to.</summary>
    private static string ChooseMode => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.choosemode");

    /// <summary>The publish status of a listed rule at a moment, as the search engine applies it.</summary>
    /// <param name="row">The rule.</param>
    /// <param name="nowUtc">The moment.</param>
    public static PublishStatus Of(RuleListRow row, DateTime nowUtc) => row.Publication.StatusAt(nowUtc);

    /// <summary>Null, empty or "All" is no filter (<paramref name="status"/> null); false for an unknown name.</summary>
    public static bool TryStatus(string? value, out PublishStatus? status)
    {
        status = null;
        if (string.IsNullOrEmpty(value) || string.Equals(value, "All", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Enum.TryParse also accepts numbers; only the names are part of the contract.
        if (!int.TryParse(value, out _) && Enum.TryParse<PublishStatus>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            status = parsed;
            return true;
        }

        return false;
    }

    public static string NormalizeQuery(string? query)
    {
        string text = (query ?? string.Empty).Trim();
        return text.Length > MaxQueryLength ? text[..MaxQueryLength] : text;
    }

    /// <summary>Rules whose name contains the query (case-insensitive) and that have the status (null = any).</summary>
    public static List<RuleListRow> Matching(IEnumerable<RuleListRow> rows, string? query, PublishStatus? status, DateTime nowUtc) =>
        Search(rows, query).Where(row => status is null || Of(row, nowUtc) == status).ToList();

    public static RuleListSlice Apply(
        IEnumerable<RuleListRow> rows, string? query, PublishStatus? status, string? sort, bool descending, int page, int pageSize, DateTime nowUtc)
    {
        var searched = Search(rows, query).Select(row => (Row: row, Status: Of(row, nowUtc))).ToList();
        int Count(PublishStatus s) => searched.Count(x => x.Status == s);
        var counts = new RuleStatusCounts
        {
            All = searched.Count,
            Draft = Count(PublishStatus.Draft),
            Scheduled = Count(PublishStatus.Scheduled),
            Published = Count(PublishStatus.Published),
            Unpublished = Count(PublishStatus.Unpublished),
        };

        var matching = Sort(searched.Where(x => status is null || x.Status == status).Select(x => x.Row), sort, descending).ToList();
        int size = PageSizes.Contains(pageSize) ? pageSize : DefaultPageSize;
        int last = Math.Max(1, (matching.Count + size - 1) / size);
        int current = Math.Clamp(page, 1, last);
        return new RuleListSlice(matching.Skip((current - 1) * size).Take(size).ToList(), matching.Count, current, size, counts);
    }

    /// <summary>Shift or set from the dialog's text; null with <paramref name="error"/> for an unknown mode or a value that is not an int.</summary>
    public static RulePriorityChange? ParsePriority(string? mode, string? value, out string? error)
    {
        bool set = string.Equals(mode, "set", StringComparison.OrdinalIgnoreCase);
        if (!set && !string.Equals(mode, "shift", StringComparison.OrdinalIgnoreCase))
        {
            error = ChooseMode;
            return null;
        }

        if (!int.TryParse(value?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number))
        {
            error = LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.priority.wholenumber");
            return null;
        }

        if (set && number < 1)
        {
            error = LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.priority.min");
            return null;
        }

        error = null;
        return new RulePriorityChange(set, number);
    }

    /// <summary>The new priority, or the key of the failure reason when it overflows or drops below 1 (the serializer rejects such rules).</summary>
    public static (int? Priority, string? Failure) PlanPriority(RulePriorityChange change, int current)
    {
        int next;
        try
        {
            next = change.Set ? change.Value : checked(current + change.Value);
        }
        catch (OverflowException)
        {
            return (null, OutOfRange);
        }

        return next < 1 ? (null, BelowOne) : (next, null);
    }

    /// <summary>Why the target is malformed, or null.</summary>
    public static string? ValidateTarget(RuleBulkTarget? target) => target switch
    {
        null or { Items: null, Filter: null } or { Items: not null, Filter: not null } => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.target.either"),
        { Items.Count: 0 } => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.target.none"),
        { Items.Count: > MaxItems } => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.bulk.target.toomany", MaxItems.ToString("N0", CultureInfo.InvariantCulture)),
        { Filter.ExpectedCount: < 0 } => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.target.expectedcount"),
        _ => null,
    };

    /// <summary>
    /// Resolves the target against the stored rules and plans each change. <paramref name="read"/> returns this index's rules
    /// among the ids, or all of them for null. Selected ids missing from the index or with another version fail one by one;
    /// a filter whose match count differs from ExpectedCount refuses the whole command. Failure reasons are keys; the refusal is worded.
    /// </summary>
    public static RuleBulkPlan Plan(
        RuleBulkAction action, RuleBulkTarget target, RulePriorityChange? priority, DateTime nowUtc, Func<IReadOnlyCollection<int>?, IReadOnlyList<RuleListRow>> read)
    {
        if (ValidateTarget(target) is { } invalid)
        {
            return new RuleBulkPlan([], 0, [], invalid);
        }

        if (action == RuleBulkAction.ChangePriority && priority is null)
        {
            return new RuleBulkPlan([], 0, [], ChooseMode);
        }

        var failed = new List<RuleBulkFailure>();
        List<RuleListRow> targets;
        if (target.Filter is { } filter)
        {
            if (!TryStatus(filter.Status, out var status))
            {
                return new RuleBulkPlan([], 0, [], UnknownStatus(filter.Status));
            }

            targets = Matching(read(null), filter.Query, status, nowUtc);
            if (targets.Count != filter.ExpectedCount)
            {
                return new RuleBulkPlan([], 0, [], MatchingChanged);
            }
        }
        else
        {
            var items = target.Items!.DistinctBy(item => item.Id).ToList();
            var stored = read(items.Select(item => item.Id).ToList()).ToDictionary(row => row.Id);
            targets = [];
            foreach (var item in items)
            {
                if (!stored.TryGetValue(item.Id, out var row))
                {
                    failed.Add(new RuleBulkFailure { Id = item.Id, Reason = NotInIndex });
                }
                else if (item.Version != RuleEditMapping.VersionOf(row.LastModified))
                {
                    failed.Add(new RuleBulkFailure { Id = row.Id, Name = row.Name, Reason = ChangedBySomeoneElse });
                }
                else
                {
                    targets.Add(row);
                }
            }
        }

        var changes = new List<RuleBulkChange>();
        int unchanged = 0;
        foreach (var row in targets)
        {
            RuleListRow? after;
            switch (action)
            {
                case RuleBulkAction.Delete:
                    changes.Add(new RuleBulkChange(row, null));
                    continue;
                case RuleBulkAction.ChangePriority:
                    var (next, failure) = PlanPriority(priority!, row.Priority);
                    if (failure is not null)
                    {
                        failed.Add(new RuleBulkFailure { Id = row.Id, Name = row.Name, Reason = failure });
                        continue;
                    }

                    after = row with { Priority = next!.Value };
                    break;
                default:
                    after = row with { Publication = Bulk(action, row.Publication, nowUtc) };
                    break;
            }

            if (after == row)
            {
                unchanged++;
            }
            else
            {
                changes.Add(new RuleBulkChange(row, after));
            }
        }

        return new RuleBulkPlan(changes, unchanged, failed, null);
    }

    /// <summary>The publication a bulk Publish or Unpublish leaves; unchanged when the rule is already in the requested state.</summary>
    /// <param name="action">Publish or Unpublish.</param>
    /// <param name="current">The rule's publication.</param>
    /// <param name="nowUtc">The moment of the change.</param>
    internal static Publication Bulk(RuleBulkAction action, Publication current, DateTime nowUtc)
    {
        var status = current.StatusAt(nowUtc);
        var single = action == RuleBulkAction.Publish ? PublishAction.Publish
            : status == PublishStatus.Scheduled ? PublishAction.CancelSchedule
            : PublishAction.Unpublish;
        return PublishCommand.Apply(current, single, null, null, nowUtc).Next ?? current;
    }

    /// <summary>Refuses a status filter that is not one of the statuses.</summary>
    /// <param name="status">The status as sent.</param>
    /// <returns>The message.</returns>
    public static string UnknownStatus(string? status) => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.unknownstatus", status);

    /// <summary>The toast after a bulk command changed rules.</summary>
    /// <param name="action">The command.</param>
    /// <param name="count">Rules now in the requested state.</param>
    /// <returns>The message, with the count written as 1,234.</returns>
    public static string SuccessMessage(RuleBulkAction action, int count)
    {
        string number = count.ToString("N0", CultureInfo.InvariantCulture);
        return (action, count == 1) switch
        {
            (RuleBulkAction.Publish, true) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.published.one"),
            (RuleBulkAction.Publish, false) => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.bulk.published.other", number),
            (RuleBulkAction.Unpublish, true) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.unpublished.one"),
            (RuleBulkAction.Unpublish, false) => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.bulk.unpublished.other", number),
            (RuleBulkAction.Delete, true) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.deleted.one"),
            (RuleBulkAction.Delete, false) => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.bulk.deleted.other", number),
            (_, true) => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.bulk.priority.one"),
            _ => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.bulk.priority.other", number),
        };
    }

    /// <summary>
    /// Event log descriptions of one bulk command: the index, then per changed rule its id, name and before → after values
    /// (Delete: every value it had), then the failed ids with reasons. Split into "part i of n" entries of at most
    /// <paramref name="maxLength"/> characters.
    /// </summary>
    public static IReadOnlyList<string> AuditParts(
        RuleBulkAction action, string indexName, IReadOnlyList<RuleBulkChange> changes, IReadOnlyList<RuleBulkFailure> failed, int maxLength = AuditPartLength)
    {
        string header = $"Index: {indexName}. {action}: {changes.Count} changed, {failed.Count} failed.";
        var lines = changes.Select(Describe).ToList();
        if (failed.Count > 0)
        {
            lines.Add("Failed:");
            // The event log stays English whatever the editor's language.
            lines.AddRange(failed.Select(f => $"{f.Id} · {f.Name} · {LuceneSuiteAdminResources.English(f.Reason)}"));
        }

        // Room for the " (part i of n)" suffix of the header.
        int budget = maxLength - header.Length - 32;
        var parts = new List<StringBuilder> { new() };
        foreach (string line in lines)
        {
            if (parts[^1].Length > 0 && parts[^1].Length + line.Length + 1 > budget)
            {
                parts.Add(new StringBuilder());
            }

            parts[^1].Append('\n').Append(line);
        }

        return parts.Count == 1
            ? [header + parts[0]]
            : parts.Select((part, i) => $"{header} (part {i + 1} of {parts.Count}){part}").ToList();
    }

    private static string Describe(RuleBulkChange change)
    {
        var (before, after) = change;
        return after is null
            ? $"{before.Id} · {before.Name} · deleted (priority {before.Priority}, {SuiteChangeLog.Describe(before.Publication)})"
            : $"{before.Id} · {before.Name} · {SuiteChangeLog.Describe(before.Publication)} → {SuiteChangeLog.Describe(after.Publication)}, priority {before.Priority} → {after.Priority}";
    }

    /// <summary>A UTC instant as "yyyy-MM-dd HH:mm"; empty for none.</summary>
    public static string Date(DateTime? value) =>
        value is { } date ? date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : string.Empty;

    private static IEnumerable<RuleListRow> Search(IEnumerable<RuleListRow> rows, string? query)
    {
        string text = NormalizeQuery(query);
        return text.Length == 0 ? rows : rows.Where(row => row.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private static IOrderedEnumerable<RuleListRow> Sort(IEnumerable<RuleListRow> rows, string? sort, bool descending) => sort switch
    {
        "name" => By(rows, row => row.Name, StringComparer.OrdinalIgnoreCase, descending),
        "publishedFrom" => By(rows, row => row.Publication.FromUtc, null, descending),
        "publishedUntil" => By(rows, row => row.Publication.UntilUtc, null, descending),
        _ => By(rows, row => row.Priority, null, descending),
    };

    private static IOrderedEnumerable<RuleListRow> By<T>(IEnumerable<RuleListRow> rows, Func<RuleListRow, T> key, IComparer<T>? comparer, bool descending) =>
        (descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer)).ThenBy(row => row.Id);
}
