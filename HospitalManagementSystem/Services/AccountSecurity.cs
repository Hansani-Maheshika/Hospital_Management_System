using System.Security.Claims;
using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace HospitalManagementSystem.Services;

public static class AccountSecurity
{
    // Check every request, so disabling/resetting/changing roles revokes old sessions immediately.
    public static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = context.Principal is null ? null : await users.GetUserAsync(context.Principal);
        var issuedStamp = context.Principal?.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType);
        if (user is null || !user.IsActive || issuedStamp != await users.GetSecurityStampAsync(user))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }

    public static async Task RequirePasswordChangeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var allowed = context.Request.Path.StartsWithSegments("/Account/ChangePassword")
                || context.Request.Path.StartsWithSegments("/Account/Logout");
            var users = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.GetUserAsync(context.User);
            if (user?.MustChangePassword == true && !allowed)
            {
                context.Response.Redirect("/Account/ChangePassword");
                return;
            }
        }
        await next(context);
    }
}
