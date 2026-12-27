using CMS.Websites.Routing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>
/// What a visitor may see of an index: the access tokens they hold, whether the index may hold secured documents, and the site's registered
/// access filters.
/// </summary>
/// <param name="Tokens">The values of the access field the visitor may see; read only when the searched index has the field.</param>
/// <param name="SecuredItemsIndexed">
/// Whether Kentico indexes secured items; an index without the access field then returns nothing, since it may hold secured documents
/// without their access.
/// </param>
/// <param name="Site">Runs the index's registered access filters for the current visitor against the index's fields.</param>
internal sealed record SuiteVisitorAccess(Lazy<IReadOnlyList<string>> Tokens, bool SecuredItemsIndexed, Func<FieldInfos, SiteAccessDecision> Site)
{
    /// <summary>
    /// What the visitor of <paramref name="request"/> may see, as Kentico's page check decides: Kentico's preview sees public documents only, since
    /// a shareable preview link opens it to anyone; an admin search sees public documents, or what the query tester's assumed member would see;
    /// any other request sees what the signed-in member may see. The index's registered access filters narrow each of them. Searches, suggestions
    /// and Did you mean all build it here.
    /// </summary>
    /// <param name="request">The search, after <c>OnSearching</c>; a suggestion or Did you mean request passes one with its index and language alone.</param>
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
            SecuredIndexed(services),
            // Only the query tester may assume values; a visitor's search never does, whatever its request holds. An admin search is not the
            // administrator's own: the filters see a visitor nothing is known about.
            fields => services.GetRequiredService<SiteAccessFilters>().Decide(request.IndexName, request.LanguageName, fields, request.IsAdminSearch ? request.AssumedAccess : null,
                request.IsAdminSearch || request.IsForAiService, leavesSite: request.IsForAiService));
    }

    /// <summary>
    /// What a visitor who is not signed in may see, failing closed as every search does: the definition of public documents for anything that
    /// leaves the site or is shown to everyone. The index's registered access filters narrow it, asked for a visitor nothing is known about, whoever's
    /// request this is.
    /// </summary>
    /// <param name="indexName">The index read.</param>
    /// <param name="services">Resolves Kentico Lucene's options and configuration.</param>
    /// <param name="shownInAdminOnly">
    /// True when what it lets through is only shown in the admin, where a value the request lacks reads as empty. Otherwise, as for anything
    /// sent to an AI service, a filter that asks for such a value, the website channel in the admin included, lets nothing through.
    /// </param>
    /// <returns>The access of a visitor who is not signed in.</returns>
    public static SuiteVisitorAccess Public(string indexName, IServiceProvider services, bool shownInAdminOnly = false) =>
        new(new Lazy<IReadOnlyList<string>>(() => SuiteAccess.VisitorTokens(false, [])), SecuredIndexed(services),
            fields => services.GetRequiredService<SiteAccessFilters>().Decide(indexName, null, fields, null, anonymous: true, leavesSite: !shownInAdminOnly));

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

    /// <summary>The documents the visitor may see: those both their membership and the registered access filters let through.</summary>
    /// <param name="fields">The searched index's fields.</param>
    /// <returns>The filter, or null for none.</returns>
    public Query? Filter(FieldInfos fields) => Decide(fields).Filter;

    /// <summary>The documents the visitor may see, as <see cref="Filter(FieldInfos)"/> gives them, with the registered access filters applied.</summary>
    /// <param name="fields">The searched index's fields.</param>
    /// <returns>The filter (null for none) and the registered filters; runs the site's code.</returns>
    public SiteAccessDecision Decide(FieldInfos fields)
    {
        var site = Site(fields);
        return (MemberFilter(fields), site.Filter) switch
        {
            (null, _) => site,
            ({ } member, null) => site with { Filter = member },
            ({ } member, { } filter) => site with { Filter = new BooleanQuery { { member, Occur.MUST }, { filter, Occur.MUST } } },
        };
    }

    /// <summary>
    /// The documents whose access field holds one of the visitor's tokens. An index without the field holds no secured document while secured
    /// items are not indexed, so it is not filtered then; otherwise nothing matches (see <see cref="MissesField"/>).
    /// </summary>
    /// <param name="fields">The searched index's fields.</param>
    /// <returns>The filter, or null for none.</returns>
    private Query? MemberFilter(FieldInfos fields)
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

    /// <summary>Whether the index lacks the access field while secured items are indexed, so a search shows nothing until it is rebuilt.</summary>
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
