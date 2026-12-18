using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Websites.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Code names of the current contact's contact groups (recipient lists excluded), for contact group rule conditions. None in Kentico's
/// preview and none under the customer data platform, which replaces contact groups with segments.
/// </summary>
/// <param name="currentContact">Finds the current contact; never creates one.</param>
/// <param name="httpContextAccessor">The current request, whose Kentico preview state turns the groups off.</param>
/// <param name="groups">Contact groups.</param>
/// <param name="members">Contact group memberships.</param>
/// <param name="cache">Caches each contact's groups for 5 minutes, dropped when a group or membership changes.</param>
/// <param name="customerDataPlatform">Whether Kentico's customer data platform is on.</param>
/// <param name="timeProvider">Times the failure log throttle.</param>
/// <param name="logger">Receives lookup failures, at most one a minute.</param>
internal class ContactGroupReader(
    ICurrentContactProvider currentContact,
    IHttpContextAccessor httpContextAccessor,
    IInfoProvider<ContactGroupInfo> groups,
    IInfoProvider<ContactGroupMemberInfo> members,
    IProgressiveCache cache,
    CustomerDataPlatformGuard customerDataPlatform,
    TimeProvider timeProvider,
    ILogger<ContactGroupReader> logger)
{
    /// <summary>Most groups read per contact; a contact in more is matched against the first ones by code name.</summary>
    public const int MaxGroups = 50;

    private readonly LogThrottle failures = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>The current contact's contact groups.</summary>
    /// <returns>
    /// The code names, ordered; empty when there is no contact, in preview, under the customer data platform (then nothing is queried), or when the
    /// lookup fails, which logs a warning without the exception's message at most once a minute.
    /// </returns>
    /// <exception cref="OperationCanceledException">When the lookup is canceled.</exception>
    public IReadOnlySet<string> Get()
    {
        if (customerDataPlatform.Enabled)
        {
            return Empty;
        }

        try
        {
            // An editor previewing a page is not the visitor a rule targets.
            if (IsPreview() || CurrentContactId() is not { } contactId)
            {
                return Empty;
            }

            return cache.Load(
                settings =>
                {
                    if (settings.Cached)
                    {
                        settings.CacheDependency = CacheHelper.GetCacheDependency([$"{ContactGroupMemberInfo.OBJECT_TYPE_CONTACT}|all", $"{ContactGroupInfo.OBJECT_TYPE}|all"]);
                    }

                    return (IReadOnlySet<string>)LoadGroups(contactId)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Take(MaxGroups)
                        .ToHashSet(StringComparer.Ordinal);
                },
                new CacheSettings(5, "lucenesuite", "contactgroups", contactId));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (failures.ShouldLog())
            {
                logger.LogWithoutText(LogLevel.Warning, exception, "Lucene Suite could not read the current contact's contact groups; contact group rules do not fire for this search.");
            }

            return Empty;
        }
    }

    /// <summary>No groups.</summary>
    private static IReadOnlySet<string> Empty => new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether the current request is a Kentico preview; replaceable in tests.</summary>
    /// <returns>True in preview; false outside a request or a website channel.</returns>
    /// <exception cref="Exception">When the state cannot be read; the caller then reads no groups.</exception>
    protected virtual bool IsPreview() =>
        httpContextAccessor.HttpContext?.RequestServices.GetService<IWebsiteChannelContext>()?.IsPreview == true;

    /// <summary>The current contact's id; replaceable in tests.</summary>
    /// <returns>The id, or null when the visitor has no contact.</returns>
    protected virtual int? CurrentContactId() => currentContact.GetExistingContact()?.ContactID;

    /// <summary>Reads the contact's groups from the database, recipient lists excluded; replaceable in tests.</summary>
    /// <param name="contactId">The contact.</param>
    /// <returns>Up to one more than <see cref="MaxGroups"/> code names, ordered.</returns>
    protected virtual IEnumerable<string> LoadGroups(int contactId) =>
        groups.Get()
            .WhereFalse(nameof(ContactGroupInfo.ContactGroupIsRecipientList))
            .WhereIn(nameof(ContactGroupInfo.ContactGroupID), members.Get()
                .WhereEquals(nameof(ContactGroupMemberInfo.ContactGroupMemberRelatedID), contactId)
                .WhereEquals(nameof(ContactGroupMemberInfo.ContactGroupMemberType), (int)ContactGroupMemberTypeEnum.Contact)
                .Column(nameof(ContactGroupMemberInfo.ContactGroupMemberContactGroupID)))
            .Column(nameof(ContactGroupInfo.ContactGroupName))
            .OrderBy(nameof(ContactGroupInfo.ContactGroupName))
            .TopN(MaxGroups + 1)
            .GetListResult<string>();
}
