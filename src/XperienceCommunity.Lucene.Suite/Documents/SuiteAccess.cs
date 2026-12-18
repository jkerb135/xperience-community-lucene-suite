using CMS.ContentEngine;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Who may see an indexed document: everyone, any signed-in member, members of at least one of some member roles, or nobody.
/// <see cref="SuiteDocumentWriter{T}"/> writes it to every document as the <see cref="FieldName"/> keyword field (one value per
/// <see cref="Tokens"/> entry, not stored). Instances are immutable.
/// </summary>
public sealed class SuiteAccess
{
    /// <summary>The name of the multi-valued keyword field holding <see cref="Tokens"/> on every Suite document.</summary>
    public const string FieldName = "LuceneSuiteAccess";

    /// <summary>The token prefix of a member role code name.</summary>
    private const string RolePrefix = "role:";

    /// <summary>The allowed role code names, or null when access is not restricted to roles.</summary>
    private readonly string[]? roles;

    /// <summary>Creates an access value.</summary>
    /// <param name="token">The single token of a value that is not restricted to roles.</param>
    /// <param name="roles">The allowed role code names (not empty), or null.</param>
    private SuiteAccess(string token, string[]? roles)
    {
        this.roles = roles;
        Tokens = roles is null ? [token] : [.. roles.Select(role => RolePrefix + role)];
    }

    /// <summary>Everyone may see the document (token <c>public</c>).</summary>
    public static SuiteAccess Public { get; } = new("public", null);

    /// <summary>Any signed-in member may see the document (token <c>members</c>).</summary>
    public static SuiteAccess Members { get; } = new("members", null);

    /// <summary>Nobody may see the document (token <c>none</c>).</summary>
    public static SuiteAccess Nobody { get; } = new("none", null);

    /// <summary>
    /// The values of the <see cref="FieldName"/> field: <c>public</c>, <c>members</c>, <c>none</c>, or one <c>role:&lt;code name&gt;</c>
    /// per allowed member role, with the code name exactly as Kentico stores it.
    /// </summary>
    public IReadOnlyList<string> Tokens { get; }

    /// <summary>Signed-in members who hold at least one of <paramref name="roleNames"/> may see the document.</summary>
    /// <param name="roleNames">Member role code names, compared ordinally; blank names and repeats are skipped.</param>
    /// <returns>The role-restricted access, or <see cref="Nobody"/> when no role name is left.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="roleNames"/> is null.</exception>
    public static SuiteAccess Roles(IEnumerable<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        string[] names = [.. roleNames.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal)];
        return names.Length == 0 ? Nobody : new SuiteAccess(string.Empty, names);
    }

    /// <summary>The access of an item with Kentico's membership access settings.</summary>
    /// <param name="isSecured">Whether the item requires a signed-in member.</param>
    /// <param name="roleNames">The member role code names the item requires; null or empty when any signed-in member may see it.</param>
    /// <returns><see cref="Public"/> when not secured, else the roles' access, else <see cref="Members"/>.</returns>
    public static SuiteAccess Of(bool isSecured, IEnumerable<string>? roleNames)
    {
        if (!isSecured)
        {
            return Public;
        }

        var restricted = Roles(roleNames ?? []);
        return restricted == Nobody ? Members : restricted;
    }

    /// <summary>The access of a retrieved page or content item, from its <c>ContentItemIsSecured</c> and <c>ContentItemRequiredMemberRoleNames</c> system fields.</summary>
    /// <param name="item">The item; it must have been retrieved with secured items included for its secured state to be known.</param>
    /// <returns>The item's access, as <see cref="Of(bool, IEnumerable{string})"/>.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="item"/> or its system fields are null.</exception>
    public static SuiteAccess Of(IContentItemFieldsSource item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.SystemFields, nameof(item));

        return Of(item.SystemFields.ContentItemIsSecured, item.SystemFields.ContentItemRequiredMemberRoleNames);
    }

    /// <summary>
    /// The strictest of <paramref name="accesses"/>, for a document that shows text of several items: any member or role requirement makes it
    /// non-public, role sets intersect, and an empty intersection or any <see cref="Nobody"/> gives <see cref="Nobody"/>.
    /// </summary>
    /// <param name="accesses">The access of each item whose text the document includes.</param>
    /// <returns>The combined access; <see cref="Public"/> when there are none.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="accesses"/> or one of its entries is null.</exception>
    public static SuiteAccess Combine(params SuiteAccess[] accesses)
    {
        ArgumentNullException.ThrowIfNull(accesses);

        var result = Public;
        IEnumerable<string>? roles = null;
        foreach (var access in accesses)
        {
            ArgumentNullException.ThrowIfNull(access, nameof(accesses));
            if (access == Nobody)
            {
                return Nobody;
            }

            if (access.roles is { } allowed)
            {
                roles = roles is null ? allowed : [.. roles.Where(allowed.Contains)];
            }
            else if (access == Members)
            {
                result = Members;
            }
        }

        return roles is null ? result : Roles(roles);
    }
}
