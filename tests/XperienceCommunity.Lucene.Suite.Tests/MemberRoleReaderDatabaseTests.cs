using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Membership;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Rules;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The member role queries of <see cref="MemberRoleReader"/> and <see cref="RuleNames"/> on the disposable database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MemberRoleReaderDatabaseTests
{
    private const string Prefix = "LuceneSuiteMrr";

    // Bug: a member role rule matches a member through another member's role, or misses a role the member has.
    [DatabaseFact]
    public void LoadRoles_ReturnsTheMembersRoles_NotOtherMembers()
    {
        var services = KenticoServices.Value;
        var members = services.GetRequiredService<IInfoProvider<MemberInfo>>();
        var roles = services.GetRequiredService<IInfoProvider<MemberRoleInfo>>();
        var assignments = services.GetRequiredService<IInfoProvider<MemberRoleMemberInfo>>();
        Cleanup();
        try
        {
            var member = Member("Jane");
            var other = Member("Other");
            members.Set(member);
            members.Set(other);
            var gold = Role("Gold");
            var silver = Role("Silver");
            var staff = Role("Staff");
            foreach (var role in new[] { gold, silver, staff })
            {
                roles.Set(role);
            }

            assignments.Set(Assignment(silver, member));
            assignments.Set(Assignment(gold, member));
            assignments.Set(Assignment(staff, other));

            var probe = new Probe(members, roles, assignments);

            Assert.Equal([$"{Prefix}Gold", $"{Prefix}Silver"], probe.Load(member.MemberName));
            Assert.Empty(probe.Load($"{Prefix}Nobody"));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a signed-in user of another authentication scheme (an employee login, an API token) counts as a Signed-in member, so member rules and
    // segments fire for people who are not members.
    [DatabaseFact]
    public void SignedIn_IsTrueOnlyForAUserNameAMemberHas()
    {
        var services = KenticoServices.Value;
        var members = services.GetRequiredService<IInfoProvider<MemberInfo>>();
        Cleanup();
        try
        {
            members.Set(Member("Jane"));
            var roles = services.GetRequiredService<IInfoProvider<MemberRoleInfo>>();
            var assignments = services.GetRequiredService<IInfoProvider<MemberRoleMemberInfo>>();

            Assert.True(new Probe(members, roles, assignments, $"{Prefix}Jane").SignedIn());
            Assert.False(new Probe(members, roles, assignments, $"{Prefix}Employee").SignedIn());
            Assert.Empty(new Probe(members, roles, assignments, $"{Prefix}Employee").Roles());
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a rule saves with a member role that does not exist or differs only in case, so it never fires; or an existing role is refused.
    [DatabaseFact]
    public void MissingMemberRoles_ReturnsTheNamesOfNoRole()
    {
        var services = KenticoServices.Value;
        var roles = services.GetRequiredService<IInfoProvider<MemberRoleInfo>>();
        Cleanup();
        try
        {
            roles.Set(Role("Gold"));
            var names = new RuleNames(services.GetRequiredService<IInfoProvider<ContactGroupInfo>>(), roles, new CustomerDataPlatformGuard(false));

            var missing = names.MissingMemberRoles([$"{Prefix}Gold", $"{Prefix}gold", $"{Prefix}Gone"]);

            Assert.Equal([$"{Prefix}Gone", $"{Prefix}gold"], missing.Order(StringComparer.Ordinal));
            Assert.Empty(names.MissingMemberRoles([]));
        }
        finally
        {
            Cleanup();
        }
    }

    private static MemberInfo Member(string name) => new()
    {
        MemberName = Prefix + name,
        MemberEmail = $"{Prefix}{name}@example.com".ToLowerInvariant(),
        MemberEnabled = true,
        MemberGuid = Guid.NewGuid(),
        MemberCreated = DateTime.UtcNow,
    };

    private static MemberRoleInfo Role(string name) => new()
    {
        MemberRoleName = Prefix + name,
        MemberRoleDisplayName = name,
        MemberRoleGUID = Guid.NewGuid(),
    };

    private static MemberRoleMemberInfo Assignment(MemberRoleInfo role, MemberInfo member) => new()
    {
        MemberRoleMemberMemberRoleID = role.MemberRoleID,
        MemberRoleMemberMemberID = member.MemberID,
    };

    private static void Cleanup()
    {
        Execute($"DELETE a FROM CMS_MemberRoleMember a JOIN CMS_MemberRole r ON r.MemberRoleID = a.MemberRoleMemberMemberRoleID WHERE r.MemberRoleName LIKE '{Prefix}%'");
        Execute($"DELETE FROM CMS_MemberRole WHERE MemberRoleName LIKE '{Prefix}%'");
        Execute($"DELETE FROM CMS_Member WHERE MemberName LIKE '{Prefix}%'");
    }

    /// <summary>Exposes the real queries, as a request signed in with <paramref name="userName"/> (none by default); nothing is cached.</summary>
    private sealed class Probe(IInfoProvider<MemberInfo> members, IInfoProvider<MemberRoleInfo> roles, IInfoProvider<MemberRoleMemberInfo> assignments, string? userName = null)
        : MemberRoleReader(null!, members, roles, assignments, new PassThroughCache(), TimeProvider.System, NullLogger<MemberRoleReader>.Instance)
    {
        public List<string> Load(string memberName) => [.. LoadRoles(memberName)];

        protected override string? MemberName() => userName;
    }
}
