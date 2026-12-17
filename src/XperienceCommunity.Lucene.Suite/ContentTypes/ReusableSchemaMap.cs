using System.Reflection;

using CMS.ContentEngine;

namespace XperienceCommunity.Lucene.Suite.ContentTypes;

/// <summary>
/// Which content types use which reusable field schemas, read from the site's generated code: each class marked with
/// <see cref="RegisterContentTypeMappingAttribute"/> is a content type, and each interface it implements that declares a public
/// <c>const string REUSABLE_FIELD_SCHEMA_NAME</c> is a schema it uses. The assemblies are scanned once, on first use. Names compare ignoring
/// case. A content model change needs a restart, as generated code does.
/// </summary>
internal sealed class ReusableSchemaMap
{
    /// <summary>The constant Kentico's code generator puts on each reusable field schema interface.</summary>
    internal const string SchemaNameConstant = "REUSABLE_FIELD_SCHEMA_NAME";

    private readonly Lazy<(Dictionary<string, string[]> TypesBySchema, Dictionary<string, string[]> SchemasByType)> maps;

    /// <summary>Creates the map of the application: the loaded assemblies that reference Kentico's content engine, scanned on first use.</summary>
    public ReusableSchemaMap()
        : this(LoadedAssemblies())
    {
    }

    /// <summary>Creates a map over the given assemblies, scanned on first use.</summary>
    /// <param name="assemblies">The assemblies holding the generated classes.</param>
    internal ReusableSchemaMap(IEnumerable<Assembly> assemblies) =>
        maps = new(() => Scan(assemblies), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The content types that use a reusable field schema.</summary>
    /// <param name="schemaName">The schema's code name, matched ignoring case.</param>
    /// <returns>The content type code names, ordered by name; empty when no generated class uses the schema.</returns>
    public IReadOnlyList<string> ContentTypes(string schemaName) => maps.Value.TypesBySchema.GetValueOrDefault(schemaName) ?? [];

    /// <summary>The reusable field schemas a content type uses.</summary>
    /// <param name="contentTypeName">The content type's code name, matched ignoring case.</param>
    /// <returns>The schema code names, ordered by name; empty when the type has no generated class or uses no schema.</returns>
    public IReadOnlyList<string> Schemas(string contentTypeName) => maps.Value.SchemasByType.GetValueOrDefault(contentTypeName) ?? [];

    /// <summary>Why a reusable field schema has no content types, with the fix, for definition and mapping errors.</summary>
    /// <param name="schemaName">The schema's code name.</param>
    /// <returns>The sentence, starting in lowercase to follow a prefix such as <c>ForSchema(name): </c>.</returns>
    internal static string UnknownSchema(string schemaName) =>
        $"no generated content type class uses the reusable field schema {schemaName}. Generate the content type classes and reusable field schema "
        + $"interfaces with Kentico's code generator, and regenerate the schema interfaces if they have no {SchemaNameConstant} constant.";

    /// <summary>The assemblies loaded now that can hold generated classes: not dynamic, and referencing Kentico's content engine, where the mapping attribute lives.</summary>
    /// <returns>The assemblies, read when enumerated.</returns>
    private static IEnumerable<Assembly> LoadedAssemblies()
    {
        string engine = typeof(RegisterContentTypeMappingAttribute).Assembly.GetName().Name!;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!assembly.IsDynamic && assembly.GetReferencedAssemblies().Any(reference => string.Equals(reference.Name, engine, StringComparison.OrdinalIgnoreCase)))
            {
                yield return assembly;
            }
        }
    }

    /// <summary>Reads the content types and their schemas from the assemblies' types.</summary>
    /// <param name="assemblies">The assemblies.</param>
    /// <returns>Schema to content types, and content type to schemas.</returns>
    private static (Dictionary<string, string[]> TypesBySchema, Dictionary<string, string[]> SchemasByType) Scan(IEnumerable<Assembly> assemblies)
    {
        var pairs = new List<(string ContentType, string Schema)>();
        foreach (var type in assemblies.Where(assembly => !assembly.IsDynamic).SelectMany(Types))
        {
            if (type.IsClass && type.GetCustomAttribute<RegisterContentTypeMappingAttribute>(inherit: false) is { ContentTypeName: { } contentType }
                && !string.IsNullOrWhiteSpace(contentType))
            {
                pairs.AddRange(type.GetInterfaces().Select(SchemaName).OfType<string>().Select(schema => (contentType, schema)));
            }
        }

        return (Group(pairs, pair => pair.Schema, pair => pair.ContentType), Group(pairs, pair => pair.ContentType, pair => pair.Schema));
    }

    /// <summary>The types of an assembly; when some fail to load, the ones that did.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The loaded types.</returns>
    private static IEnumerable<Type> Types(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            // A type whose dependency is missing must not hide the generated classes beside it.
            return exception.Types.OfType<Type>();
        }
    }

    /// <summary>
    /// The schema an interface stands for: the value of its public static literal string <c>REUSABLE_FIELD_SCHEMA_NAME</c>. Interfaces without it
    /// (including those generated by Kentico versions that did not emit it) and other kinds of member with that name are ignored.
    /// </summary>
    /// <param name="type">The interface.</param>
    /// <returns>The schema code name, or null.</returns>
    private static string? SchemaName(Type type) =>
        type.GetField(SchemaNameConstant, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly) is { IsLiteral: true } field
        && field.FieldType == typeof(string) && field.GetRawConstantValue() is string name && !string.IsNullOrWhiteSpace(name)
            ? name
            : null;

    /// <summary>Groups pairs by one side, ignoring case, with the other side's distinct values ordered by name.</summary>
    /// <param name="pairs">The pairs.</param>
    /// <param name="key">The side to group by.</param>
    /// <param name="value">The side to list.</param>
    /// <returns>The lookup.</returns>
    private static Dictionary<string, string[]> Group(List<(string ContentType, string Schema)> pairs, Func<(string ContentType, string Schema), string> key,
        Func<(string ContentType, string Schema), string> value) =>
        pairs.GroupBy(key, StringComparer.OrdinalIgnoreCase).ToDictionary(
            group => group.Key,
            group => group.Select(value).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            StringComparer.OrdinalIgnoreCase);
}
