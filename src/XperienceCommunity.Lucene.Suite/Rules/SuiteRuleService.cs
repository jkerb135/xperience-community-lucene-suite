using System.Text.Json;

using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Data.SqlClient;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Stores rules given as <see cref="SuiteRule"/>s in the shape the rule engine reads, after the checks the admin's rule editor runs too. Saving
/// through Kentico clears the cached rules, so searches use the change without a restart.
/// </summary>
/// <param name="rules">The stored rules.</param>
/// <param name="indexes">The Kentico Lucene indexes.</param>
/// <param name="registry">The registered condition and action types.</param>
internal sealed class SuiteRuleService(IInfoProvider<RuleInfo> rules, ILuceneIndexManager indexes, RuleTypeRegistry registry) : ISuiteRuleService
{
    private const string MetadataPrefix = "metadata.";

    // Written in place of an entry that already has an error, so the following entries keep their positions and paths.
    private static readonly RuleSerializer.StoredEntry Unresolved = new("unresolved", null);

    /// <summary>
    /// The save checks the admin's rule editor and this service share: the name, then everything <see cref="RuleSerializer.Parse"/> checks
    /// (index name, priority, dates, conditions and actions).
    /// </summary>
    /// <param name="name">The rule's name.</param>
    /// <param name="metadata">The stored fields outside the JSON.</param>
    /// <param name="conditionsJson">The conditions JSON.</param>
    /// <param name="actionsJson">The actions JSON.</param>
    /// <returns>The definition, or every error found; a name error is at <c>metadata.name</c>.</returns>
    internal static RuleParseResult Check(string? name, RuleMetadata metadata, string? conditionsJson, string? actionsJson)
    {
        var parsed = RuleSerializer.Parse(metadata, conditionsJson, actionsJson);
        return string.IsNullOrWhiteSpace(name) || name.Length > RuleInfo.DisplayNameMaxLength
            ? new RuleParseResult(null, [ValidationTexts.RequiredMaxLength.At(MetadataPrefix + "name", RuleInfo.DisplayNameMaxLength), .. parsed.Errors])
            : parsed;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SuiteRuleError>> ValidateAsync(SuiteRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Task.FromResult<IReadOnlyList<SuiteRuleError>>(Check(rule).Errors);
    }

    /// <inheritdoc />
    public async Task<SuiteRuleResult> CreateAsync(SuiteRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (definition, errors) = Check(rule);
        if (rule.Guid != Guid.Empty && await Find(rule.Guid, cancellationToken) is not null)
        {
            errors.Add(Map(ValidationTexts.RuleGuidTaken.At("guid")));
        }

        if (errors.Count > 0)
        {
            return new SuiteRuleResult(null, errors);
        }

        try
        {
            return await Save(new RuleInfo { RuleGuid = rule.Guid == Guid.Empty ? Guid.NewGuid() : rule.Guid }, rule, definition!, cancellationToken);
        }
        catch (Exception exception) when (IsDuplicateKey(exception))
        {
            // A concurrent create stored the GUID between the check above and this insert; the database's unique key refused the second.
            return new SuiteRuleResult(null, [Map(ValidationTexts.RuleGuidTaken.At("guid"))]);
        }
    }

    /// <inheritdoc />
    public async Task<SuiteRuleResult> UpdateAsync(SuiteRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (definition, errors) = Check(rule);
        var info = rule.Guid == Guid.Empty ? null : await Find(rule.Guid, cancellationToken);
        if (info is null)
        {
            errors.Add(Map(ValidationTexts.UnknownRule.At("guid")));
        }

        return errors.Count > 0 ? new SuiteRuleResult(null, errors) : await Save(info!, rule, definition!, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SuiteRule?> GetAsync(Guid guid, CancellationToken cancellationToken = default) =>
        await Find(guid, cancellationToken) is not { } info ? null
        : ToModel(info) ?? throw new InvalidOperationException($"The stored rule {guid} is not valid; open it in the admin to see why.");

    /// <inheritdoc />
    public async Task<IReadOnlyList<SuiteRule>> ListAsync(string indexName, CancellationToken cancellationToken = default)
    {
        var rows = await rules.Get()
            .WhereEquals(nameof(RuleInfo.IndexName), indexName)
            .OrderBy(nameof(RuleInfo.Priority), nameof(RuleInfo.RuleID))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return [.. rows.Select(ToModel).OfType<SuiteRule>()];
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid guid, CancellationToken cancellationToken = default)
    {
        if (await Find(guid, cancellationToken) is not { } info)
        {
            return false;
        }

        await rules.DeleteAsync(info, cancellationToken);
        return true;
    }

    /// <summary>Reads the stored row with a GUID.</summary>
    /// <param name="guid">The rule's GUID.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The row, or null when none has the GUID.</returns>
    private async Task<RuleInfo?> Find(Guid guid, CancellationToken cancellationToken) =>
        (await rules.Get().WhereEquals(nameof(RuleInfo.RuleGuid), guid).TopN(1).GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();

    /// <summary>Whether an exception, or one it wraps, is SQL Server refusing a row that repeats a unique key.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>True for a duplicate key (errors 2601 and 2627).</returns>
    private static bool IsDuplicateKey(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is SqlException { Number: 2601 or 2627 })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Converts the error of a shared check to one with a path into <see cref="SuiteRule"/>.</summary>
    /// <param name="error">The error; metadata paths become the rule's member names, condition and action paths are the model's already.</param>
    /// <returns>The error.</returns>
    private static SuiteRuleError Map(RuleError error) =>
        new(error.Path.StartsWith(MetadataPrefix, StringComparison.Ordinal) ? error.Path[MetadataPrefix.Length..] : error.Path, error.Code ?? string.Empty, error.Message);

    /// <summary>Writes the rule's conditions and actions as stored JSON, in the model's order so the parser's paths are the model's, and checks it all.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The definition when the shared checks pass, and every error found by them and by the type checks here.</returns>
    private (RuleDefinition? Definition, List<SuiteRuleError> Errors) Check(SuiteRule rule)
    {
        var errors = new List<SuiteRuleError>();
        if (!string.IsNullOrWhiteSpace(rule.IndexName) && indexes.GetIndex(rule.IndexName) is null)
        {
            errors.Add(Map(ValidationTexts.UnknownIndex.At("indexName")));
        }

        var conditions = new RuleSerializer.StoredConditions(rule.Match, [.. rule.Groups.Select((group, g) => new RuleSerializer.StoredGroup(group.Match,
            [.. group.Conditions.Select((condition, c) =>
                Entry(RuleTypeKind.Condition, condition.Type, condition.Identifier, condition.Properties, $"groups[{g}].conditions[{c}]", errors))]))]);
        List<RuleSerializer.StoredEntry?> actions =
            [.. rule.Actions.Select((action, a) => Entry(RuleTypeKind.Action, action.Type, action.Identifier, action.Properties, $"actions[{a}]", errors))];

        var parsed = Check(
            rule.Name,
            new RuleMetadata(0, rule.IndexName, rule.Priority, rule.Enabled, rule.ValidFromUtc, rule.ValidUntilUtc),
            JsonSerializer.Serialize(conditions, RuleSerializer.Options),
            JsonSerializer.Serialize(actions, RuleSerializer.Options));
        errors.AddRange(parsed.Errors.Select(Map));
        return (parsed.Definition, errors);
    }

    /// <summary>The stored entry of a condition or action; adds an error when its class is not registered or its settings do not read back.</summary>
    /// <param name="kind">Condition or action.</param>
    /// <param name="type">The class, or null for a stored entry whose identifier is no longer registered.</param>
    /// <param name="identifier">The stored identifier of an entry without a class.</param>
    /// <param name="properties">The settings, or the stored settings JSON of an entry without a class.</param>
    /// <param name="path">Path of the entry in the rule.</param>
    /// <param name="errors">Receives the errors.</param>
    /// <returns>The entry, or a placeholder when it has an error.</returns>
    private RuleSerializer.StoredEntry Entry(RuleTypeKind kind, Type? type, string? identifier, object? properties, string path, List<SuiteRuleError> errors)
    {
        // A loaded entry whose type is no longer registered goes back as it was stored, so updates never drop another package's entries.
        if (type is null)
        {
            return new(identifier, (JsonElement?)properties);
        }

        if (registry.Find(kind, type) is not { } registration)
        {
            errors.Add(Map(ValidationTexts.UnregisteredType.At(path, type.FullName ?? type.Name)));
            return Unresolved;
        }

        if (properties is null)
        {
            return new(registration.Identifier, null);
        }

        try
        {
            // The rule engine reads the settings back into their class at search time; settings that cannot make that trip are refused now.
            var element = JsonSerializer.SerializeToElement(properties, properties.GetType(), RuleSerializer.Options);
            _ = element.Deserialize(registration.PropertiesType ?? properties.GetType(), RuleSerializer.Options);
            return new(registration.Identifier, element);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            errors.Add(Map(ValidationTexts.WrongType.At(path + ".properties")));
            return Unresolved;
        }
    }

    /// <summary>Saves the checked rule in the grouped shape; Kentico sets LastModified and clears the cached rules.</summary>
    /// <param name="info">The new or stored row.</param>
    /// <param name="rule">The rule's values.</param>
    /// <param name="definition">The checked definition.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The rule as saved.</returns>
    private async Task<SuiteRuleResult> Save(RuleInfo info, SuiteRule rule, RuleDefinition definition, CancellationToken cancellationToken)
    {
        var (conditions, actions) = RuleSerializer.Write(definition);
        info.IndexName = indexes.GetIndex(rule.IndexName)!.IndexName;
        info.DisplayName = rule.Name.Trim();
        info.Description = string.IsNullOrWhiteSpace(rule.Description) ? null : rule.Description;
        info.Enabled = definition.Enabled;
        info.Priority = definition.Priority;
        info.ValidFromUtc = definition.ValidFromUtc;
        info.ValidUntilUtc = definition.ValidUntilUtc;
        info.Conditions = conditions;
        info.Actions = actions;
        await rules.SetAsync(info, cancellationToken);
        return new SuiteRuleResult(ToModel(info), []);
    }

    /// <summary>Reads a stored row as a <see cref="SuiteRule"/>, in the grouped shape whatever shape it was stored in.</summary>
    /// <param name="info">The row.</param>
    /// <returns>The rule, or null when the row is not valid.</returns>
    private SuiteRule? ToModel(RuleInfo info)
    {
        if (info.ToDefinition().Definition is not { } definition)
        {
            return null;
        }

        var (conditionsJson, actionsJson) = RuleSerializer.Write(definition);
        var conditions = JsonSerializer.Deserialize<RuleSerializer.StoredConditions>(conditionsJson, RuleSerializer.Options)!;
        var actions = JsonSerializer.Deserialize<List<RuleSerializer.StoredEntry>>(actionsJson, RuleSerializer.Options)!;
        return new SuiteRule
        {
            Guid = info.RuleGuid,
            IndexName = info.IndexName,
            Name = info.DisplayName,
            Description = info.Description,
            Enabled = definition.Enabled,
            Priority = definition.Priority,
            ValidFromUtc = definition.ValidFromUtc,
            ValidUntilUtc = definition.ValidUntilUtc,
            Match = conditions.Match,
            Groups =
            [
                .. conditions.Groups!.Select(group => new SuiteRuleGroup
                {
                    Match = group!.Match,
                    Conditions = [.. group.Conditions!.Select(entry => Load(RuleTypeKind.Condition, entry!, (type, id, properties) => new SuiteRuleCondition(type, id, properties)))],
                }),
            ],
            Actions = [.. actions.Select(entry => Load(RuleTypeKind.Action, entry, (type, id, properties) => new SuiteRuleAction(type, id, properties)))],
        };
    }

    /// <summary>Reads a stored entry: its registered class and settings, or, when it has none or its settings no longer fit, the entry as stored.</summary>
    /// <typeparam name="T">The condition or action entry.</typeparam>
    /// <param name="kind">Condition or action.</param>
    /// <param name="entry">The stored entry.</param>
    /// <param name="create">Creates the entry from its class, identifier and settings.</param>
    /// <returns>The entry.</returns>
    private T Load<T>(RuleTypeKind kind, RuleSerializer.StoredEntry entry, Func<Type?, string, object?, T> create)
    {
        string identifier = entry.Type!;
        if (registry.Find(kind, identifier) is { } registration)
        {
            try
            {
                object? properties = registration.PropertiesType is not { } propertiesType ? null
                    : entry.Properties?.Deserialize(propertiesType, RuleSerializer.Options) ?? Activator.CreateInstance(propertiesType);
                return create(registration.Type, registration.Identifier, properties);
            }
            catch (JsonException)
            {
                // Settings that no longer fit their class stay as stored, like an entry whose type is gone.
            }
        }

        return create(null, identifier, entry.Properties);
    }
}
