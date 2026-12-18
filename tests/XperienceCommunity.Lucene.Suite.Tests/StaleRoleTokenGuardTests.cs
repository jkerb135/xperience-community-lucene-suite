using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Documents;

using static XperienceCommunity.Lucene.Suite.Tests.MemberAccessSearchTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>A member role cannot take a code name that indexed documents still require, so their stale access opens nothing.</summary>
public sealed class StaleRoleTokenGuardTests
{
    private static readonly StaleRoleTokenGuard Guard = new(
        new NamedIndexes(("intranet", typeof(DefaultLuceneIndexingStrategy)), ("unbuilt", typeof(DefaultLuceneIndexingStrategy))),
        new PerIndexSearch(new Dictionary<string, IndexSearcher>
        {
            // "unbuilt" has no searcher, as an index whose files cannot be opened.
            ["intranet"] = Build([
                new("public", SuiteAccess.Public, "annual report"),
                new("members", SuiteAccess.Members, "staff handbook"),
                new("hr", SuiteAccess.Roles(["HR"]), "salary review"),
            ]).Searcher,
        }));

    // Bug: after the role "HR" was renamed or deleted, a new role named "HR" opens the documents indexed for the old one.
    [Fact]
    public void ARoleNameIndexedDocumentsRequire_IsRefused_NamingTheIndex()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Guard.ThrowIfCarried("HR"));

        Assert.Contains("'intranet'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'HR'", error.Message, StringComparison.Ordinal);
    }

    // Bug: a name no document requires (or one equal to the public and members tokens, or differing only in case) is refused, or an index
    // that cannot be read blocks every new role.
    [Theory]
    [InlineData("Finance")]
    [InlineData("hr")]
    [InlineData("public")]
    [InlineData("members")]
    public void ARoleNameNoIndexedDocumentRequires_IsAllowed(string roleName) => Guard.ThrowIfCarried(roleName);
}
