using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Rules;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The contact group queries of <see cref="ContactGroupReader"/> and <see cref="RuleNames"/> on the disposable database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ContactGroupReaderDatabaseTests
{
    private const string Prefix = "LuceneSuiteCgc";

    // Bug: a contact group rule matches a contact through a recipient list or another contact's group.
    [DatabaseFact]
    public void LoadGroups_ReturnsTheContactsGroups_NotRecipientListsOrOtherContacts()
    {
        var services = KenticoServices.Value;
        var contacts = services.GetRequiredService<IInfoProvider<ContactInfo>>();
        var groups = services.GetRequiredService<IInfoProvider<ContactGroupInfo>>();
        var members = services.GetRequiredService<IInfoProvider<ContactGroupMemberInfo>>();
        Cleanup();
        try
        {
            var contact = new ContactInfo { ContactFirstName = "Search", ContactLastName = Prefix };
            var other = new ContactInfo { ContactFirstName = "Other", ContactLastName = Prefix };
            contacts.Set(contact);
            contacts.Set(other);
            var buyers = Group("Buyers", recipientList: false);
            var newsletter = Group("News", recipientList: true);
            var others = Group("Others", recipientList: false);
            foreach (var group in new[] { buyers, newsletter, others })
            {
                groups.Set(group);
            }

            members.Set(Member(buyers, contact));
            members.Set(Member(newsletter, contact));
            members.Set(Member(others, other));

            var loaded = new Probe(groups, members).Load(contact.ContactID);

            Assert.Equal([$"{Prefix}Buyers"], loaded);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a rule saves with a contact group that does not exist, a recipient list, or a name differing only in case, so it never fires; or
    // an existing group is refused.
    [DatabaseFact]
    public void MissingContactGroups_ReturnsTheNamesOfNoContactGroup()
    {
        var groups = KenticoServices.Value.GetRequiredService<IInfoProvider<ContactGroupInfo>>();
        Cleanup();
        try
        {
            groups.Set(Group("Buyers", recipientList: false));
            groups.Set(Group("News", recipientList: true));
            var names = new RuleNames(groups, KenticoServices.Value.GetRequiredService<IInfoProvider<MemberRoleInfo>>(), new CustomerDataPlatformGuard(false));

            var missing = names.MissingContactGroups([$"{Prefix}Buyers", $"{Prefix}News", $"{Prefix}buyers", $"{Prefix}Gone"]);

            Assert.Equal([$"{Prefix}Gone", $"{Prefix}News", $"{Prefix}buyers"], missing.Order(StringComparer.Ordinal));
            Assert.Empty(names.MissingContactGroups([]));
        }
        finally
        {
            Cleanup();
        }
    }

    private static ContactGroupInfo Group(string name, bool recipientList) => new()
    {
        ContactGroupName = Prefix + name,
        ContactGroupDisplayName = name,
        ContactGroupIsRecipientList = recipientList,
        ContactGroupEnabled = true,
    };

    private static ContactGroupMemberInfo Member(ContactGroupInfo group, ContactInfo contact) => new()
    {
        ContactGroupMemberContactGroupID = group.ContactGroupID,
        ContactGroupMemberRelatedID = contact.ContactID,
        ContactGroupMemberType = ContactGroupMemberTypeEnum.Contact,
        ContactGroupMemberFromManual = true,
    };

    private static void Cleanup()
    {
        Execute($"DELETE m FROM OM_ContactGroupMember m JOIN OM_ContactGroup g ON g.ContactGroupID = m.ContactGroupMemberContactGroupID WHERE g.ContactGroupName LIKE '{Prefix}%'");
        Execute($"DELETE FROM OM_ContactGroup WHERE ContactGroupName LIKE '{Prefix}%'");
        Execute($"DELETE FROM OM_Contact WHERE ContactLastName = '{Prefix}'");
    }

    /// <summary>Exposes the real query; the contact and cache are not used by it.</summary>
    private sealed class Probe(IInfoProvider<ContactGroupInfo> groups, IInfoProvider<ContactGroupMemberInfo> members)
        : ContactGroupReader(null!, null!, groups, members, null!, new CustomerDataPlatformGuard(false), TimeProvider.System, NullLogger<ContactGroupReader>.Instance)
    {
        public List<string> Load(int contactId) => [.. LoadGroups(contactId)];
    }
}
