using CMS.Websites.Routing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>The access tokens a visitor holds, and whether the index may hold secured documents.</summary>
/// <param name="Tokens">The values of the access field the visitor may see; read only when the searched index has the field.</param>
/// <param name="SecuredItemsIndexed">
/// Whether Kentico indexes secured items; an index without the access field then returns nothing, since it may hold secured documents
/// without their access.
/// </param>
internal sealed record SuiteVisitorAccess(Lazy<IReadOnlyList<string>> Tokens, bool SecuredItemsIndexed)
{
    /// <summary>
    /// What the visitor of <paramref name="request"/> may see, as Kentico's page check decides: Kentico's preview sees public documents only, since
    /// a shareable preview link opens it to anyone; an admin search sees public documents, or what the query tester's assumed member would see;
    /// any other request sees what the signed-in member may see. Searches, suggestions and Did you mean all build it here.
    /// </summary>
    /// <param name="request">The search, after <c>OnSearching</c>; a suggestion or Did you mean request passes one with its index alone.</param>
    /// <param name="services">
    /// Resolves the member reader (only when the tokens are read; it reads the request's signed-in member, none in Kentico's preview) and Kentico
    /// Lucene's options and configuration.
    /// </param>
    /// <param name="nowUtc">The current time, for the visitor input of rules.</param>
    /// <returns>The visitor's access.</returns>
    public static SuiteVisitorAccess Of(SuiteSearchRequest request, IServiceProvider services, DateTime nowUtc)
    {
        // The same visitor rules see: no member for an admin search or a preview unless the query tester assumes one. The member is read only
        // when the searched index has the access field. Kentico's preview skips its own role checks, but a shareable preview link needs no
        // sign-in and no supported API tells an editor from anyone holding the link, so a preview is never shown more than public documents.
        var visitor = RuleInput.Of(request, nowUtc, services);
        return new SuiteVisitorAccess(
            new Lazy<IReadOnlyList<string>>(() => visitor.SignedInMember.Value
                ? SuiteAccess.VisitorTokens(true, visitor.MemberRoles.Value)
                : SuiteAccess.VisitorTokens(false, [])),
            SecuredIndexed(services));
    }

    /// <summary>
    /// What a visitor who is not signed in may see, failing closed as every search does: the definition of public documents for anything that
    /// leaves the site or is shown to everyone.
    /// </summary>
    /// <param name="services">Resolves Kentico Lucene's options and configuration.</param>
    /// <returns>The access of a visitor who is not signed in.</returns>
    public static SuiteVisitorAccess Public(IServiceProvider services) =>
        new(new Lazy<IReadOnlyList<string>>(() => SuiteAccess.VisitorTokens(false, [])), SecuredIndexed(services));

    /// <summary>The documents of <paramref name="reader"/>'s index this access may see, as <see cref="Filter(FieldInfos)"/> decides.</summary>
    /// <param name="reader">The index reader.</param>
    /// <returns>The filter, or null for none.</returns>
    public Query? Filter(IndexReader reader) => Filter(MultiFields.GetMergedFieldInfos(reader));

    /// <summary>Whether Kentico Lucene indexes secured items.</summary>
    /// <param name="services">Resolves Kentico Lucene's options and configuration.</param>
    /// <returns>True when either turns it on.</returns>
    private static bool SecuredIndexed(IServiceProvider services) =>
        // Kentico Lucene indexes secured items when the setting is on: its rebuild reads the bound options, its publish events read the app
        // setting itself, so either one turning it on counts. Off by default, as in Kentico Lucene.
        services.GetService<IOptions<LuceneSearchOptions>>()?.Value.IncludeSecuredItems == true
            || bool.TryParse(services.GetService<IConfiguration>()?["CMSLuceneSearch:IncludeSecuredItems"], out bool configured) && configured;

    /// <summary>
    /// The documents whose access field holds one of the visitor's tokens. An index without the field holds no secured document while secured
    /// items are not indexed, so it is not filtered then; otherwise nothing matches (see <see cref="MissesField"/>).
    /// </summary>
    /// <param name="fields">The searched index's fields.</param>
    /// <returns>The filter, or null for none.</returns>
    public Query? Filter(FieldInfos fields)
    {
        if (fields.FieldInfo(SuiteAccess.FieldName) is not { IsIndexed: true })
        {
            // An empty Boolean query matches no document.
            return SecuredItemsIndexed ? new BooleanQuery() : null;
        }

        var any = new BooleanQuery();
        foreach (string token in Tokens.Value)
        {
            any.Add(new TermQuery(new Term(SuiteAccess.FieldName, token)), Occur.SHOULD);
        }

        return any;
    }

    /// <summary>Whether the index lacks the access field while secured items are indexed, so <see cref="Filter(FieldInfos)"/> shows nothing until it is rebuilt.</summary>
    /// <param name="fields">The searched index's fields.</param>
    /// <returns>True when the index must be rebuilt.</returns>
    public bool MissesField(FieldInfos fields) => SecuredItemsIndexed && fields.FieldInfo(SuiteAccess.FieldName) is not { IsIndexed: true };

    /// <summary>Whether a request is in Kentico's preview, where editors see secured pages.</summary>
    /// <param name="context">The request; null outside one.</param>
    /// <returns>True only when Kentico says so; false outside a request or when the state cannot be read.</returns>
    public static bool InKenticoPreview(HttpContext? context)
    {
        try
        {
            return context?.RequestServices?.GetService<IWebsiteChannelContext>()?.IsPreview == true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }
}
