using Kentico.Xperience.Admin.Base;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Grants or denies every admin permission.</summary>
/// <param name="granted">Whether every permission is granted.</param>
internal sealed class Permission(bool granted) : IUIPermissionEvaluator
{
    /// <summary>The fixed answer for any permission.</summary>
    /// <param name="permission">The permission name; ignored.</param>
    public Task<UIPermissionEvaluationResult> Evaluate(string permission) => Task.FromResult(new UIPermissionEvaluationResult(granted));
}
