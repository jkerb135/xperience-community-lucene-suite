using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Registers a rule condition under an identifier, the way Kentico registers automation conditions. Put it on an assembly marked
/// <c>[assembly: AssemblyDiscoverable]</c>.
/// </summary>
/// <typeparam name="TCondition">The condition: a concrete <see cref="RuleCondition"/> or <see cref="RuleCondition{TProperties}"/>.</typeparam>
/// <param name="identifier">Unique, stable identifier stored in rules, for example <c>Acme.CartValue</c>; never change it once rules use it.</param>
/// <param name="displayName">Name shown to editors.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RegisterRuleConditionAttribute<TCondition>(string identifier, string displayName) : Attribute, IRuleTypeAttribute
    where TCondition : RuleConditionBase
{
    /// <summary>Unique identifier of the condition.</summary>
    public string Identifier { get; } = identifier;

    /// <summary>Name shown to editors.</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>Text that explains the condition to editors.</summary>
    public string? Description { get; set; }

    /// <summary>Name of the admin icon shown for the condition, for example a <c>Kentico.Xperience.Admin.Base.Icons</c> constant.</summary>
    public string? IconName { get; set; }

    /// <inheritdoc />
    RuleTypeKind IRuleTypeAttribute.Kind => RuleTypeKind.Condition;

    /// <inheritdoc />
    Type IRuleTypeAttribute.Type => typeof(TCondition);
}

/// <summary>
/// Registers a rule action under an identifier, the way Kentico registers automation actions. Put it on an assembly marked
/// <c>[assembly: AssemblyDiscoverable]</c>.
/// </summary>
/// <typeparam name="TAction">The action: a concrete <see cref="RuleAction"/> or <see cref="RuleAction{TProperties}"/>.</typeparam>
/// <param name="identifier">Unique, stable identifier stored in rules, for example <c>Acme.PromoteBrand</c>; never change it once rules use it.</param>
/// <param name="displayName">Name shown to editors.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RegisterRuleActionAttribute<TAction>(string identifier, string displayName) : Attribute, IRuleTypeAttribute
    where TAction : RuleActionBase
{
    /// <summary>Unique identifier of the action.</summary>
    public string Identifier { get; } = identifier;

    /// <summary>Name shown to editors.</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>Text that explains the action to editors.</summary>
    public string? Description { get; set; }

    /// <summary>Name of the admin icon shown for the action, for example a <c>Kentico.Xperience.Admin.Base.Icons</c> constant.</summary>
    public string? IconName { get; set; }

    /// <inheritdoc />
    RuleTypeKind IRuleTypeAttribute.Kind => RuleTypeKind.Action;

    /// <inheritdoc />
    Type IRuleTypeAttribute.Type => typeof(TAction);
}

/// <summary>What the registry reads from both registration attributes.</summary>
internal interface IRuleTypeAttribute
{
    /// <summary>Whether the attribute registers a condition or an action.</summary>
    RuleTypeKind Kind { get; }

    /// <summary>The registered class.</summary>
    Type Type { get; }

    /// <summary>The identifier stored in rules.</summary>
    string Identifier { get; }

    /// <summary>Name shown to editors.</summary>
    string DisplayName { get; }

    /// <summary>Text shown to editors, or null.</summary>
    string? Description { get; }

    /// <summary>Admin icon name, or null.</summary>
    string? IconName { get; }
}

/// <summary>Whether a registered rule type is a condition or an action.</summary>
internal enum RuleTypeKind
{
    /// <summary>A <see cref="RuleConditionBase"/>.</summary>
    Condition,

    /// <summary>A <see cref="RuleActionBase"/>.</summary>
    Action,
}

/// <summary>One registered rule condition or action.</summary>
/// <param name="Kind">Condition or action.</param>
/// <param name="Identifier">The identifier stored in rules.</param>
/// <param name="DisplayName">Name shown to editors.</param>
/// <param name="Description">Text shown to editors, or null.</param>
/// <param name="IconName">Admin icon name, or null.</param>
/// <param name="Type">The registered class.</param>
/// <param name="PropertiesType">Its settings class, or null for a condition or action without one.</param>
internal sealed record RuleTypeRegistration(
    RuleTypeKind Kind,
    string Identifier,
    string DisplayName,
    string? Description,
    string? IconName,
    Type Type,
    Type? PropertiesType)
{
    /// <summary>Whether the type is one of the built-in ones the rule engine evaluates itself, rather than a site developer's.</summary>
    public bool IsPreset => Type.Assembly == typeof(RuleTypeRegistry).Assembly;

    /// <summary>Creates an instance of the registered class, injecting its constructor dependencies.</summary>
    /// <param name="services">The services of the current search.</param>
    /// <returns>A new <see cref="RuleConditionBase"/> or <see cref="RuleActionBase"/>.</returns>
    /// <exception cref="InvalidOperationException">When a constructor dependency is not registered.</exception>
    public object Create(IServiceProvider services) => ActivatorUtilities.CreateInstance(services, Type);
}

/// <summary>
/// Registered rule conditions and actions, read once from the discoverable assemblies' <see cref="RegisterRuleConditionAttribute{TCondition}"/>
/// and <see cref="RegisterRuleActionAttribute{TAction}"/>s. Conditions and actions have separate identifiers.
/// </summary>
internal sealed class RuleTypeRegistry
{
    private readonly Dictionary<string, RuleTypeRegistration> conditions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RuleTypeRegistration> actions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the registrations of <paramref name="assemblies"/>.</summary>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <exception cref="InvalidOperationException">
    /// When an identifier is empty or repeats ignoring case, a class is registered twice or a registered class is abstract; lists every problem.
    /// </exception>
    public RuleTypeRegistry(IEnumerable<Assembly> assemblies)
    {
        var errors = new List<string>();
        var types = new HashSet<(RuleTypeKind, Type)>();
        foreach (var attribute in assemblies.Distinct().SelectMany(assembly => assembly.GetCustomAttributes().OfType<IRuleTypeAttribute>()))
        {
            string kind = attribute.Kind == RuleTypeKind.Condition ? "Condition" : "Action";
            if (attribute.Type.IsAbstract)
            {
                errors.Add($"{kind} {attribute.Identifier}: {attribute.Type.FullName} is abstract.");
            }
            else if (string.IsNullOrWhiteSpace(attribute.Identifier))
            {
                errors.Add($"{kind} {attribute.Type.FullName}: the identifier is empty.");
            }
            else if (Of(attribute.Kind).TryGetValue(attribute.Identifier, out var other))
            {
                errors.Add($"{kind} {attribute.Identifier}: registered for both {other.Type.FullName} and {attribute.Type.FullName}.");
            }
            else if (!types.Add((attribute.Kind, attribute.Type)))
            {
                errors.Add($"{kind} {attribute.Type.FullName}: registered twice.");
            }
            else
            {
                Of(attribute.Kind)[attribute.Identifier] = new RuleTypeRegistration(attribute.Kind, attribute.Identifier, attribute.DisplayName,
                    attribute.Description, attribute.IconName, attribute.Type, PropertiesType(attribute.Type));
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Rule condition and action registrations are not valid:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        }
    }

    /// <summary>The registered conditions and actions.</summary>
    public IReadOnlyCollection<RuleTypeRegistration> Registrations => [.. conditions.Values, .. actions.Values];

    /// <summary>Finds a registration by its identifier, ignoring case.</summary>
    /// <param name="kind">Whether to look among conditions or actions.</param>
    /// <param name="identifier">The identifier stored in a rule.</param>
    /// <returns>The registration, or null when none has the identifier.</returns>
    public RuleTypeRegistration? Find(RuleTypeKind kind, string identifier) => Of(kind).GetValueOrDefault(identifier);

    /// <summary>Finds the registration of a condition or action class.</summary>
    /// <param name="kind">Whether to look among conditions or actions.</param>
    /// <param name="type">The registered class.</param>
    /// <returns>The registration, or null when the class is not registered.</returns>
    public RuleTypeRegistration? Find(RuleTypeKind kind, Type type) => Of(kind).Values.FirstOrDefault(registration => registration.Type == type);

    /// <summary>Returns the registrations of one kind, keyed by identifier ignoring case.</summary>
    /// <param name="kind">Conditions or actions.</param>
    /// <returns>The kind's dictionary.</returns>
    private Dictionary<string, RuleTypeRegistration> Of(RuleTypeKind kind) => kind == RuleTypeKind.Condition ? conditions : actions;

    /// <summary>Returns the settings class of a condition or action class.</summary>
    /// <param name="type">A class derived from <see cref="RuleCondition{TProperties}"/>, <see cref="RuleAction{TProperties}"/> or a base without settings.</param>
    /// <returns>The settings class, or null when the class has none.</returns>
    private static Type? PropertiesType(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() is var definition
                && (definition == typeof(RuleCondition<>) || definition == typeof(RuleAction<>)))
            {
                return current.GetGenericArguments()[0];
            }
        }

        return null;
    }
}
