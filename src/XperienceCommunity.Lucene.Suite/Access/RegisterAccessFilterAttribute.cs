namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>
/// Registers an access filter, the way Kentico registers widgets. Put it on an assembly marked <c>[assembly: AssemblyDiscoverable]</c>. Every
/// filter registered for an index must let a document through, as must Kentico's member access, so a filter can only hide documents.
/// </summary>
/// <param name="type">The filter: a concrete class implementing <see cref="ISuiteAccessFilter"/>.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RegisterAccessFilterAttribute(Type type) : Attribute
{
    /// <summary>The filter.</summary>
    public Type Type { get; } = type;

    /// <summary>Name of the index the filter applies to, compared ignoring case; null for every index. Register the filter once per index for several.</summary>
    public string? IndexName { get; set; }
}
