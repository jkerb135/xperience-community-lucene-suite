using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Membership;

using XperienceCommunity.Lucene.Suite.Activities;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>Checks that the contact groups and member roles rule conditions name exist, for saving those conditions.</summary>
/// <param name="groups">Contact groups.</param>
/// <param name="roles">Member roles.</param>
/// <param name="customerDataPlatform">Whether Kentico's customer data platform is on, under which no contact group counts as existing.</param>
internal class RuleNames(IInfoProvider<ContactGroupInfo> groups, IInfoProvider<MemberRoleInfo> roles, CustomerDataPlatformGuard customerDataPlatform)
{
    /// <summary>The names among <paramref name="names"/> that name no contact group; recipient lists count as none, and names compare ordinally.</summary>
    /// <param name="names">Code names to check.</param>
    /// <returns>The names that do not exist; reads the database once when there are any to check.</returns>
    public virtual IReadOnlySet<string> MissingContactGroups(IReadOnlyCollection<string> names)
    {
        var found = names.Count == 0 || customerDataPlatform.Enabled
            ? []
            : groups.Get()
                .WhereFalse(nameof(ContactGroupInfo.ContactGroupIsRecipientList))
                .WhereIn(nameof(ContactGroupInfo.ContactGroupName), names.ToList())
                .Column(nameof(ContactGroupInfo.ContactGroupName))
                .GetListResult<string>();

        return Except(names, found);
    }

    /// <summary>The names among <paramref name="names"/> that name no member role; names compare ordinally.</summary>
    /// <param name="names">Code names to check.</param>
    /// <returns>The names that do not exist; reads the database once when there are any to check.</returns>
    public virtual IReadOnlySet<string> MissingMemberRoles(IReadOnlyCollection<string> names)
    {
        var found = names.Count == 0
            ? []
            : roles.Get()
                .WhereIn(nameof(MemberRoleInfo.MemberRoleName), names.ToList())
                .Column(nameof(MemberRoleInfo.MemberRoleName))
                .GetListResult<string>();

        return Except(names, found);
    }

    /// <summary>The names not among <paramref name="found"/>.</summary>
    /// <param name="names">The checked names.</param>
    /// <param name="found">The names the database holds.</param>
    /// <returns>The missing names, compared ordinally.</returns>
    private static HashSet<string> Except(IReadOnlyCollection<string> names, IEnumerable<string> found) =>
        // The database may compare ignoring case, but rules match code names exactly.
        names.Except(found, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
}
