using System.Security.Cryptography;
using System.Text;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;
using CMS.Websites.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Whether the current visitor is a signed-in member, and the code names of that member's roles, for the member rule conditions. No member in
/// Kentico's preview.
/// </summary>
/// <param name="httpContextAccessor">The current request, whose signed-in user is the member and whose Kentico preview state hides the member.</param>
/// <param name="members">Members.</param>
/// <param name="roles">Member roles.</param>
/// <param name="memberRoles">Member role assignments.</param>
/// <param name="cache">Caches each member's roles for 5 minutes, dropped when a member, role or assignment changes.</param>
/// <param name="timeProvider">Times the failure log throttle.</param>
/// <param name="logger">Receives lookup failures, at most one a minute.</param>
internal class MemberRoleReader(
    IHttpContextAccessor httpContextAccessor,
    IInfoProvider<MemberInfo> members,
    IInfoProvider<MemberRoleInfo> roles,
    IInfoProvider<MemberRoleMemberInfo> memberRoles,
    IProgressiveCache cache,
    TimeProvider timeProvider,
    ILogger<MemberRoleReader> logger)
{
    /// <summary>Most roles read per member; a member with more is matched against the first ones by code name.</summary>
    public const int MaxRoles = 50;

    private readonly LogThrottle failures = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>Whether the current visitor is signed in as a Kentico member.</summary>
    /// <returns>
    /// True for an authenticated request outside preview whose user name is a member's; false for any other signed-in user (such as one of another
    /// authentication scheme), outside a request or preview, or when the state cannot be read, which logs a warning without the exception's
    /// message at most once a minute.
    /// </returns>
    public bool SignedIn()
    {
        try
        {
            return MemberName() is { } name && Membership(name).IsMember;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Warn(exception);
            return false;
        }
    }

    /// <summary>The current member's roles.</summary>
    /// <returns>
    /// The code names; empty when no member is signed in, in preview, or when the lookup fails, which logs a warning without the exception's
    /// message at most once a minute.
    /// </returns>
    /// <exception cref="OperationCanceledException">When the lookup is canceled.</exception>
    public IReadOnlySet<string> Roles()
    {
        try
        {
            return MemberName() is { } name ? Membership(name).Roles : Empty;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Warn(exception);
            return Empty;
        }
    }

    /// <summary>Whether a member has the user name, and that member's roles; cached for 5 minutes, dropped when a member, role or assignment changes.</summary>
    /// <param name="name">The signed-in user's name.</param>
    /// <returns>The membership; no roles for a name no member has.</returns>
    /// <exception cref="Exception">When the lookup fails.</exception>
    private (bool IsMember, IReadOnlySet<string> Roles) Membership(string name) =>
        cache.Load(
            settings =>
            {
                if (settings.Cached)
                {
                    settings.CacheDependency = CacheHelper.GetCacheDependency(
                        [$"{MemberInfo.OBJECT_TYPE}|all", $"{MemberRoleInfo.OBJECT_TYPE}|all", $"{MemberRoleMemberInfo.OBJECT_TYPE}|all"]);
                }

                return IsMember(name)
                    ? (true, (IReadOnlySet<string>)LoadRoles(name).Where(role => !string.IsNullOrWhiteSpace(role)).Take(MaxRoles).ToHashSet(StringComparer.Ordinal))
                    : (false, Empty);
            },
            // Keyed by a hash, so the user's name is not visible among the cache keys.
            new CacheSettings(5, "lucenesuite", "membership", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))));

    /// <summary>No roles.</summary>
    private static IReadOnlySet<string> Empty => new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The signed-in member's name; replaceable in tests.</summary>
    /// <returns>The name of the request's authenticated user, or null outside a request, without one, or in preview.</returns>
    /// <exception cref="Exception">When the state cannot be read.</exception>
    protected virtual string? MemberName()
    {
        var context = httpContextAccessor.HttpContext;
        // An editor previewing a page is not the visitor a rule targets.
        return context?.User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name }
            && context.RequestServices.GetService<IWebsiteChannelContext>()?.IsPreview != true
            ? name
            : null;
    }

    /// <summary>Whether a Kentico member has the user name; replaceable in tests.</summary>
    /// <param name="memberName">The signed-in user's name.</param>
    /// <returns>True when a member has it.</returns>
    protected virtual bool IsMember(string memberName) =>
        members.Get().WhereEquals(nameof(MemberInfo.MemberName), memberName).Column(nameof(MemberInfo.MemberID)).TopN(1).Any();

    /// <summary>Reads the member's role code names from the database; replaceable in tests.</summary>
    /// <param name="memberName">The member's name.</param>
    /// <returns>Up to one more than <see cref="MaxRoles"/> code names, ordered; none for a name no member has.</returns>
    protected virtual IEnumerable<string> LoadRoles(string memberName) =>
        roles.Get()
            .WhereIn(nameof(MemberRoleInfo.MemberRoleID), memberRoles.Get()
                .WhereIn(nameof(MemberRoleMemberInfo.MemberRoleMemberMemberID), members.Get()
                    .WhereEquals(nameof(MemberInfo.MemberName), memberName)
                    .Column(nameof(MemberInfo.MemberID)))
                .Column(nameof(MemberRoleMemberInfo.MemberRoleMemberMemberRoleID)))
            .Column(nameof(MemberRoleInfo.MemberRoleName))
            .OrderBy(nameof(MemberRoleInfo.MemberRoleName))
            .TopN(MaxRoles + 1)
            .GetListResult<string>();

    /// <summary>Logs a failed read without the exception's message, at most once a minute.</summary>
    /// <param name="exception">The failure.</param>
    private void Warn(Exception exception)
    {
        if (failures.ShouldLog())
        {
            logger.LogWithoutText(LogLevel.Warning, exception, "Lucene Suite could not read the signed-in member's roles; member rules do not fire for this search.");
        }
    }
}
