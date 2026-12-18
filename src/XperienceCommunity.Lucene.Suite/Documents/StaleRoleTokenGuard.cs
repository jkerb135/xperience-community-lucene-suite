using CMS.Membership;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;

using Microsoft.Extensions.DependencyInjection;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Stops a member role from taking a code name that indexed documents still carry in their access field. Documents store the role code names
/// they required when they were indexed; after a role is renamed or deleted, a role that takes its old name would otherwise open those
/// documents to its members until they are indexed again.
/// </summary>
/// <param name="indexManager">Lists the indexes whose documents are checked.</param>
/// <param name="searchService">Lends each index's searcher.</param>
internal sealed class StaleRoleTokenGuard(ILuceneIndexManager indexManager, ILuceneSearchService searchService)
{
    /// <summary>Checks every member role a site creates or renames, when <c>AddLuceneSuite</c> registered the guard.</summary>
    /// <param name="services">The application's services.</param>
    public static void Register(IServiceProvider services)
    {
        MemberRoleInfo.TYPEINFO.Events.Insert.Before += (_, e) => Check(services, (MemberRoleInfo)e.Object);
        MemberRoleInfo.TYPEINFO.Events.Update.Before += (_, e) =>
        {
            var role = (MemberRoleInfo)e.Object;
            if (role.ItemChanged(nameof(MemberRoleInfo.MemberRoleName)))
            {
                Check(services, role);
            }
        };
    }

    /// <summary>Throws when an index holds documents that a role named <paramref name="roleName"/> would open.</summary>
    /// <param name="roleName">The role's new code name.</param>
    /// <exception cref="InvalidOperationException">An index holds such documents; the message names the role and the index.</exception>
    public void ThrowIfCarried(string roleName)
    {
        var term = new Term(SuiteAccess.FieldName, SuiteAccess.Roles([roleName]).Tokens[0]);
        foreach (var index in indexManager.GetAllIndices())
        {
            if (Carries(index, term))
            {
                throw new InvalidOperationException(
                    $"Documents in the Lucene index '{index.IndexName}' still require a member role named '{roleName}' from before that name was renamed or deleted. Rebuild the index before giving a member role this code name.");
            }
        }
    }

    /// <summary>Whether any document of the index, deleted ones not yet merged away included, holds the term.</summary>
    /// <param name="index">The index.</param>
    /// <param name="term">The role's access token.</param>
    /// <returns>False also when the index cannot be read, since no search can return its documents then.</returns>
    private bool Carries(LuceneIndex index, Term term)
    {
        try
        {
            return searchService.UseSearcher(index, searcher => searcher.IndexReader.DocFreq(term) > 0);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Runs the guard for a role about to be saved.</summary>
    /// <param name="services">Resolves the guard; nothing is checked without it.</param>
    /// <param name="role">The role.</param>
    /// <exception cref="InvalidOperationException">The role's code name is still carried by indexed documents; the save is canceled.</exception>
    private static void Check(IServiceProvider services, MemberRoleInfo role) =>
        services.GetService<StaleRoleTokenGuard>()?.ThrowIfCarried(role.MemberRoleName);
}
