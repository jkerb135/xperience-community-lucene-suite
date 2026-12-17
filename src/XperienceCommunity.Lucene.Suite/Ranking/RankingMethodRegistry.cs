using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

namespace XperienceCommunity.Lucene.Suite.Ranking;

/// <summary>One registered ranking method.</summary>
/// <param name="Identifier">The identifier stored in variants.</param>
/// <param name="DisplayName">Name shown to editors.</param>
/// <param name="Description">Text shown to editors, or null.</param>
/// <param name="IconName">Admin icon name, or null.</param>
/// <param name="Type">The registered class.</param>
internal sealed record RankingMethodRegistration(string Identifier, string DisplayName, string? Description, string? IconName, Type Type)
{
    /// <summary>Creates an instance of the registered class, injecting its constructor dependencies.</summary>
    /// <param name="services">The services of the current search.</param>
    /// <returns>A new ranking method.</returns>
    /// <exception cref="InvalidOperationException">When a constructor dependency is not registered.</exception>
    public RankingMethod Create(IServiceProvider services) => (RankingMethod)ActivatorUtilities.CreateInstance(services, Type);
}

/// <summary>Registered ranking methods, read once from the discoverable assemblies' <see cref="RegisterRankingMethodAttribute{TMethod}"/>s.</summary>
internal sealed class RankingMethodRegistry
{
    private readonly Dictionary<string, RankingMethodRegistration> methods = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the registrations of <paramref name="assemblies"/>.</summary>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <exception cref="InvalidOperationException">
    /// When an identifier is empty or repeats ignoring case, a class is registered twice or a registered class is abstract; lists every problem.
    /// </exception>
    public RankingMethodRegistry(IEnumerable<Assembly> assemblies)
    {
        var errors = new List<string>();
        var types = new HashSet<Type>();
        foreach (var attribute in assemblies.Distinct().SelectMany(assembly => assembly.GetCustomAttributes().OfType<IRankingMethodAttribute>()))
        {
            if (attribute.Type.IsAbstract)
            {
                errors.Add($"Ranking method {attribute.Identifier}: {attribute.Type.FullName} is abstract.");
            }
            else if (string.IsNullOrWhiteSpace(attribute.Identifier))
            {
                errors.Add($"Ranking method {attribute.Type.FullName}: the identifier is empty.");
            }
            else if (methods.TryGetValue(attribute.Identifier, out var other))
            {
                errors.Add($"Ranking method {attribute.Identifier}: registered for both {other.Type.FullName} and {attribute.Type.FullName}.");
            }
            else if (!types.Add(attribute.Type))
            {
                errors.Add($"Ranking method {attribute.Type.FullName}: registered twice.");
            }
            else
            {
                methods[attribute.Identifier] = new RankingMethodRegistration(attribute.Identifier, attribute.DisplayName, attribute.Description, attribute.IconName, attribute.Type);
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Ranking method registrations are not valid:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        }
    }

    /// <summary>The registered ranking methods, the standard one included.</summary>
    public IReadOnlyCollection<RankingMethodRegistration> Registrations => methods.Values;

    /// <summary>Finds a registration by its identifier, ignoring case.</summary>
    /// <param name="identifier">The identifier stored in a variant.</param>
    /// <returns>The registration, or null when none has the identifier.</returns>
    public RankingMethodRegistration? Find(string identifier) => methods.GetValueOrDefault(identifier);
}
