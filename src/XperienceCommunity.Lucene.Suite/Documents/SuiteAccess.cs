using CMS.ContentEngine;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Who may see an indexed document, as Kentico's page permission check decides: everyone, any signed-in member, members of at least one of
/// some member roles, or nobody.
/// <see cref="SuiteDocumentWriter{T}"/> writes it to every document as the <see cref="FieldName"/> keyword field (one value per
/// <see cref="Tokens"/> entry, not stored). Instances are immutable.
/// </summary>
public sealed class SuiteAccess
{
    /// <summary>The name of the multi-valued keyword field holding <see cref="Tokens"/> on every Suite document.</summary>
    public const string FieldName = "LuceneSuiteAccess";

    /// <summary>The token prefix of a member role code name.</summary>
    private const string RolePrefix = "role:";

    /// <summary>Creates an access value.</summary>
    /// <param name="tokens">Its field values.</param>
    private SuiteAccess(string[] tokens) => Tokens = tokens;

    /// <summary>Everyone may see the document (token <c>public</c>).</summary>
    public static SuiteAccess Public { get; } = new(["public"]);

    /// <summary>Any signed-in member may see the document (token <c>members</c>).</summary>
    public static SuiteAccess Members { get; } = new(["members"]);

    /// <summary>Nobody may see the document (token <c>none</c>).</summary>
    public static SuiteAccess Nobody { get; } = new(["none"]);

    /// <summary>
    /// The values of the <see cref="FieldName"/> field: <c>public</c>, <c>members</c>, <c>none</c>, or one <c>role:&lt;code name&gt;</c>
    /// per allowed member role, with the code name exactly as Kentico stores it.
    /// </summary>
    public IReadOnlyList<string> Tokens { get; }

    /// <summary>The field values a visitor may see: <c>public</c>, plus <c>members</c> and their roles' tokens for a signed-in member.</summary>
    /// <param name="signedIn">Whether the visitor is a signed-in member.</param>
    /// <param name="roleNames">The member's role code names; ignored when not signed in.</param>
    /// <returns>The tokens, never <c>none</c>.</returns>
    internal static IReadOnlyList<string> VisitorTokens(bool signedIn, IEnumerable<string> roleNames)
    {
        if (!signedIn)
        {
            return Public.Tokens;
        }

        var roles = Roles(roleNames);
        return [.. Public.Tokens, .. Members.Tokens, .. roles == Nobody ? [] : roles.Tokens];
    }

    /// <summary>Signed-in members who hold at least one of <paramref name="roleNames"/> may see the document; other signed-in members may not.</summary>
    /// <param name="roleNames">Member role code names, compared ordinally; blank names and repeats are skipped.</param>
    /// <returns>The role-restricted access, or <see cref="Nobody"/> when no role name is left.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="roleNames"/> is null.</exception>
    public static SuiteAccess Roles(IEnumerable<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        string[] names = [.. roleNames.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal)];
        return names.Length == 0 ? Nobody : new SuiteAccess([.. names.Select(name => RolePrefix + name)]);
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
    /// Whether a linked item's text must be left out of the document of the page that links it. Kentico checks a secured linked item
    /// separately from its page, so a visitor who may see the page but not the item sees the page without it; a page document holds only the
    /// page's own <see cref="SuiteDocument.Access"/>, so it must not hold the text of a secured linked item either.
    /// </summary>
    /// <param name="item">The linked item; it must have been retrieved with secured items included for its secured state to be known.</param>
    /// <returns>True when the item requires sign-in, or when its system fields were not loaded and its access is unknown.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="item"/> is null.</exception>
    public static bool IsSecured(IContentItemFieldsSource item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return item.SystemFields?.ContentItemIsSecured ?? true;
    }
}
