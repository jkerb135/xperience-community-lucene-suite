using CMS.DataEngine;
using CMS.Membership;
using CMS.Membership.Internal;

using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Admin.Base.UIPages;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>Member roles offered to pick from in member role rule conditions, gated by Kentico's Members → View.</summary>
internal static class MemberRoleAccess
{
    /// <summary>Most roles offered.</summary>
    internal const int MaxRoles = 500;

    /// <summary>The roles; nothing with Allowed false when the current user may not view Kentico's Members application.</summary>
    /// <param name="userAccessor">Reads the current user.</param>
    /// <param name="permissionEvaluator">Evaluates the user's permissions.</param>
    /// <param name="roles">Member roles; read only when allowed.</param>
    /// <returns>At most <see cref="MaxRoles"/> roles ordered by display name, with Truncated true when there are more.</returns>
    public static async Task<RuleMemberRoleChoices> Get(IAuthenticatedUserAccessor userAccessor, IApplicationPermissionEvaluator permissionEvaluator, IInfoProvider<MemberRoleInfo> roles)
    {
        if (!await ContactGroupAccess.CanView(MembersApplication.IDENTIFIER, userAccessor, permissionEvaluator))
        {
            return new RuleMemberRoleChoices(false, false, []);
        }

        var fetched = roles.Get()
            .Columns(nameof(MemberRoleInfo.MemberRoleName), nameof(MemberRoleInfo.MemberRoleDisplayName))
            .OrderBy(nameof(MemberRoleInfo.MemberRoleDisplayName))
            .TopN(MaxRoles + 1)
            .Select(role => new RuleMemberRole(role.MemberRoleName, role.MemberRoleDisplayName))
            .ToList();
        return new RuleMemberRoleChoices(true, fetched.Count > MaxRoles, [.. fetched.Take(MaxRoles)]);
    }
}

/// <summary>Result of the conditions component's MemberRoles command.</summary>
/// <param name="Allowed">False when the user may not view Kentico's Members application.</param>
/// <param name="Truncated">True when more roles exist than were returned.</param>
/// <param name="Roles">Roles ordered by display name.</param>
public sealed record RuleMemberRoleChoices(bool Allowed, bool Truncated, IReadOnlyList<RuleMemberRole> Roles);

/// <summary>A member role as the picker shows it.</summary>
/// <param name="Name">Code name, stored in the condition.</param>
/// <param name="DisplayName">Name shown to marketers.</param>
public sealed record RuleMemberRole(string Name, string DisplayName);
