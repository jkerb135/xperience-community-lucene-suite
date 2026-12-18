using System.ComponentModel.DataAnnotations;

using Kentico.Membership;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Heartwood.Intranet.Membership;

/// <summary>Member sign-in, sign-out and the access denied page.</summary>
/// <param name="signIn">Checks the member's password and writes or removes the sign-in cookie.</param>
[Route("account")]
public sealed class AccountController(SignInManager<ApplicationUser> signIn) : Controller
{
    /// <summary>Shows the sign-in form.</summary>
    /// <param name="returnUrl">Local address to return to after signing in.</param>
    [HttpGet("sign-in")]
    public IActionResult SignIn(string? returnUrl) => View(new SignInModel { ReturnUrl = returnUrl });

    /// <summary>
    /// Signs the member in with a session cookie and redirects to the return address when it is local, otherwise to the home page. Shows the
    /// form again with one message for a wrong user name, a wrong password or a disabled member, so the answer does not tell which. The
    /// sixth post from one IP address within a minute gets 429 instead.
    /// </summary>
    /// <param name="model">The posted user name, password and return address.</param>
    [HttpPost("sign-in")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(IntranetMembership.SignInPolicy)]
    public async Task<IActionResult> SignIn(SignInModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Kentico's member store keeps no lockout data, so failed attempts lock nobody out; the rate limit above slows guessing instead.
        var result = await signIn.PasswordSignInAsync(model.UserName!, model.Password!, isPersistent: false, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "The user name or password is incorrect.");
            return View(model with { Password = null });
        }

        // Only a local address: a return URL pointing elsewhere would make the sign-in page an open redirect.
        return LocalRedirect(Url.IsLocalUrl(model.ReturnUrl) ? model.ReturnUrl! : "/");
    }

    /// <summary>Signs the member out and redirects to the home page.</summary>
    [HttpPost("sign-out")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SignOutMember()
    {
        await signIn.SignOutAsync();
        return LocalRedirect("/");
    }

    /// <summary>Tells a signed-in member that their roles do not open the page, with status 403.</summary>
    [HttpGet("denied")]
    public IActionResult Denied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }
}

/// <summary>The sign-in form.</summary>
public sealed record SignInModel
{
    /// <summary>The member's user name.</summary>
    [Required]
    [Display(Name = "User name")]
    public string? UserName { get; init; }

    /// <summary>The member's password; never sent back to the browser.</summary>
    [Required]
    [DataType(DataType.Password)]
    public string? Password { get; init; }

    /// <summary>Local address to return to after signing in.</summary>
    public string? ReturnUrl { get; init; }
}
