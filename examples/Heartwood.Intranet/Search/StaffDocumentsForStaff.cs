using Heartwood.Intranet.Search;

using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Access;

[assembly: RegisterAccessFilter(typeof(StaffDocumentsForStaff), IndexName = DocumentsIndexingStrategy.IndexName)]

namespace Heartwood.Intranet.Search;

/// <summary>
/// Shows staff documents to signed-in members only, whatever their membership settings: a document published without "Requires sign-in" by
/// mistake is neither found by other visitors nor sent for embedding. Members still see only the documents their roles open.
/// </summary>
/// <param name="httpContextAccessor">Gives the visitor; nobody is signed in for admin searches and while documents are indexed.</param>
public sealed class StaffDocumentsForStaff(IHttpContextAccessor httpContextAccessor) : ISuiteAccessFilter
{
    /// <inheritdoc/>
    public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
    {
        if (httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true)
        {
            access.Everything();
            return;
        }

        access.Field(nameof(StaffFileDocument.Audience), StaffFileDocument.Everyone);
    }
}
