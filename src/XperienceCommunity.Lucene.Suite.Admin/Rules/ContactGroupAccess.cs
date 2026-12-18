using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Membership;
using CMS.Membership.Internal;

using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Admin.DigitalMarketing.UIPages;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>Contact groups offered to pick from (query tester, contact group rule conditions), gated by Kentico's Contact groups → View and off under the customer data platform.</summary>
internal static class ContactGroupAccess
{
    internal const int MaxGroups = 500;

    /// <summary>
    /// The groups; nothing with Allowed false when the current user may not view Kentico's Contact groups application, or with
    /// CustomerDataPlatform true (checked first, without reading the user or any group) when the customer data platform replaced contact groups with segments.
    /// </summary>
    public static async Task<QueryTesterContactGroups> Get(
        CustomerDataPlatformGuard customerDataPlatform,
        IAuthenticatedUserAccessor userAccessor,
        IApplicationPermissionEvaluator permissionEvaluator,
        IInfoProvider<ContactGroupInfo> contactGroups)
    {
        if (customerDataPlatform.Enabled)
        {
            return Result(allowed: false, []) with { CustomerDataPlatform = true };
        }

        return await CanView(ContactGroupsApplication.IDENTIFIER, userAccessor, permissionEvaluator) ? Result(allowed: true, Load(contactGroups)) : Result(allowed: false, []);
    }

    /// <summary>Whether the current user is an administrator or may view the admin application.</summary>
    /// <param name="application">The application's identifier.</param>
    /// <param name="userAccessor">Reads the current user.</param>
    /// <param name="permissionEvaluator">Evaluates the user's permissions.</param>
    /// <returns>False without a signed-in user.</returns>
    public static async Task<bool> CanView(string application, IAuthenticatedUserAccessor userAccessor, IApplicationPermissionEvaluator permissionEvaluator)
    {
        var user = await userAccessor.Get();
        return user is not null && (user.IsAdministrator() || permissionEvaluator.Evaluate(new ApplicationPermissionEvaluationContext
        {
            ApplicationName = application,
            PermissionName = SystemPermissions.VIEW,
            User = user,
        }));
    }

    /// <summary>Contact groups that are not recipient lists, by display name, one more than shown so truncation is detectable.</summary>
    public static List<QueryTesterContactGroup> Load(IInfoProvider<ContactGroupInfo> contactGroups) =>
        contactGroups.Get()
            .WhereFalse(nameof(ContactGroupInfo.ContactGroupIsRecipientList))
            .Columns(nameof(ContactGroupInfo.ContactGroupName), nameof(ContactGroupInfo.ContactGroupDisplayName))
            .OrderBy(nameof(ContactGroupInfo.ContactGroupDisplayName))
            .TopN(MaxGroups + 1)
            .Select(group => new QueryTesterContactGroup(group.ContactGroupName, group.ContactGroupDisplayName))
            .ToList();

    /// <summary>At most <see cref="MaxGroups"/> groups; <paramref name="fetched"/> holds one more when there are more.</summary>
    public static QueryTesterContactGroups Result(bool allowed, IReadOnlyList<QueryTesterContactGroup> fetched) =>
        new(allowed, fetched.Count > MaxGroups, [.. fetched.Take(MaxGroups)]);
}
