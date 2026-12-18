using CMS.ContactManagement;
using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Activities;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>Checks that contact group code names name existing contact groups, for saving contact group rule conditions.</summary>
/// <param name="groups">Contact groups.</param>
/// <param name="customerDataPlatform">Whether Kentico's customer data platform is on, under which no contact group counts as existing.</param>
internal class ContactGroupNames(IInfoProvider<ContactGroupInfo> groups, CustomerDataPlatformGuard customerDataPlatform)
{
    /// <summary>The names among <paramref name="names"/> that name no contact group; recipient lists count as none, and names compare ordinally.</summary>
    /// <param name="names">Code names to check.</param>
    /// <returns>The names that do not exist; reads the database once when there are any to check.</returns>
    public virtual IReadOnlySet<string> Missing(IReadOnlyCollection<string> names)
    {
        var found = names.Count == 0 || customerDataPlatform.Enabled
            ? []
            : groups.Get()
                .WhereFalse(nameof(ContactGroupInfo.ContactGroupIsRecipientList))
                .WhereIn(nameof(ContactGroupInfo.ContactGroupName), names.ToList())
                .Column(nameof(ContactGroupInfo.ContactGroupName))
                .GetListResult<string>();

        // The database may compare ignoring case, but rules match code names exactly.
        return names.Except(found, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
    }
}
