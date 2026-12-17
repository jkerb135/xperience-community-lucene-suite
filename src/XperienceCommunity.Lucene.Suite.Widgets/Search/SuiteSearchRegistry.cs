using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>A search declared by name with <c>AddLuceneSuiteSearch</c>, not yet built.</summary>
/// <param name="Name">The declared name.</param>
/// <param name="Create">Checks the declaration and builds the search from the application's root services; throws <see cref="InvalidOperationException"/> when it is invalid.</param>
internal sealed record SuiteSearchDeclaration(string Name, Func<IServiceProvider, SuiteSearchEndpoint> Create);

/// <summary>
/// Every search by name (ignoring case): those declared in code, each built once on first use and shared by startup validation, mapped
/// endpoints and pages, and those stored in the admin, which only pages and widgets serve. A code search wins over a stored one of the same name.
/// </summary>
internal sealed class SuiteSearchRegistry
{
    private readonly IServiceProvider services;
    private readonly Dictionary<string, Lazy<SuiteSearchEndpoint>> declared;

    /// <summary>Collects the declarations; nothing is built and no stored search is read yet.</summary>
    /// <param name="services">The application's root services, which build the searches and hold the stored ones.</param>
    /// <param name="declarations">Every declared search; names are unique, which declaring checks.</param>
    public SuiteSearchRegistry(IServiceProvider services, IEnumerable<SuiteSearchDeclaration> declarations)
    {
        this.services = services;
        declared = declarations.ToDictionary(
            declaration => declaration.Name,
            // Thread-safe and caching its exception, so every caller gets the same instance or the same failure.
            declaration => new Lazy<SuiteSearchEndpoint>(() => Build(declaration, services)),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The names declared in code.</summary>
    public IEnumerable<string> DeclaredNames => declared.Keys;

    /// <summary>The names pages and widgets can ask for: the code searches, then the stored searches that can be served.</summary>
    /// <remarks>Reads the stored searches through their cache.</remarks>
    public IReadOnlyList<string> Names => [.. declared.Keys, .. Stored.Current.Keys];

    /// <summary>Resolved lazily, so startup validation and mapped endpoints, which use code searches only, never read the stored ones.</summary>
    private SuiteStoredSearches Stored => services.GetRequiredService<SuiteStoredSearches>();

    /// <summary>The search declared in code as <paramref name="name"/>, built on first use; stored searches are not considered.</summary>
    /// <param name="name">The name, matched ignoring case.</param>
    /// <returns>The search.</returns>
    /// <exception cref="InvalidOperationException">
    /// When no search is declared in code with that name (the message says so when a stored search has it), or the declaration is invalid;
    /// the message names the search.
    /// </exception>
    public SuiteSearchEndpoint GetDeclared(string name)
    {
        if (declared.TryGetValue(name, out var search))
        {
            return search.Value;
        }

        throw new InvalidOperationException(Stored.Current.ContainsKey(name)
            ? $"Lucene Suite search '{name}' is stored in the admin; stored searches are served by pages and widgets, not by mapped endpoints."
            : NotFound(name));
    }

    /// <summary>
    /// The search <paramref name="name"/> for one request: a code search, else a servable stored search. The first call of a request resolves
    /// the name and later calls with the name in any case get the same instance, so every component of a page uses one search even when the
    /// stored searches change meanwhile.
    /// </summary>
    /// <param name="context">The request, which keeps the resolved searches.</param>
    /// <param name="name">The name, matched ignoring case.</param>
    /// <returns>The search.</returns>
    /// <exception cref="InvalidOperationException">When no code search or servable stored search has that name, or the code declaration is invalid; the message names it.</exception>
    public SuiteSearchEndpoint Get(HttpContext context, string name)
    {
        if (context.Items[typeof(SuiteSearchRegistry)] is not Dictionary<string, SuiteSearchEndpoint> resolved)
        {
            context.Items[typeof(SuiteSearchRegistry)] = resolved = new(StringComparer.OrdinalIgnoreCase);
        }

        if (!resolved.TryGetValue(name, out var search))
        {
            search = declared.TryGetValue(name, out var code) ? code.Value
                : Stored.Rent(context, name) is { } stored ? stored
                : throw new InvalidOperationException(NotFound(name));
            resolved[name] = search;
        }

        return search;
    }

    /// <summary>The message for a name no search has.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The message, naming it.</returns>
    private static string NotFound(string name) =>
        $"No Lucene Suite search has the name '{name}'; declare it with services.AddLuceneSuiteSearch(\"{name}\", …) or set it up in the admin's Searches page.";

    /// <summary>Builds one declaration, naming it in any failure.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="services">The application's root services.</param>
    /// <returns>The search.</returns>
    /// <exception cref="InvalidOperationException">When the declaration is invalid; the message names the search and the problem.</exception>
    private static SuiteSearchEndpoint Build(SuiteSearchDeclaration declaration, IServiceProvider services)
    {
        try
        {
            return declaration.Create(services);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidOperationException($"Lucene Suite search '{declaration.Name}' is invalid: {exception.Message}", exception);
        }
    }
}

/// <summary>The options type whose startup validation builds every declared search, so an invalid one stops the application even when no endpoint maps it.</summary>
internal sealed class SuiteDeclaredSearches;

/// <summary>Builds every search declared in code when the application starts (through <c>ValidateOnStart</c>) and reports each one that is invalid; stored searches are never read here.</summary>
/// <param name="registry">The declared searches.</param>
internal sealed class SuiteDeclaredSearchesValidation(SuiteSearchRegistry registry) : IValidateOptions<SuiteDeclaredSearches>
{
    /// <summary>Builds each declared search; the built searches are kept for the endpoints and pages.</summary>
    /// <param name="name">The options name; ignored.</param>
    /// <param name="options">The options; ignored.</param>
    /// <returns>Success, or a failure listing each invalid search with its problem.</returns>
    public ValidateOptionsResult Validate(string? name, SuiteDeclaredSearches options)
    {
        var errors = new List<string>();
        foreach (string search in registry.DeclaredNames)
        {
            try
            {
                _ = registry.GetDeclared(search);
            }
            catch (InvalidOperationException exception)
            {
                errors.Add(exception.Message);
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
