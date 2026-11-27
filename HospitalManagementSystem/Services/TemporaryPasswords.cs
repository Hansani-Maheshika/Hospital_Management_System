using System.Globalization;
using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Identity;

namespace HospitalManagementSystem.Services;

public static class TemporaryPasswords
{
    public const string Provider = "HospitalManagement";
    public const string ExpiryToken = "TemporaryPasswordExpires";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    public static async Task<bool> IsExpiredAsync(UserManager<ApplicationUser> users, ApplicationUser user, TimeProvider clock)
    {
        if (!user.MustChangePassword) return false;
        var expiry = await users.GetAuthenticationTokenAsync(user, Provider, ExpiryToken);
        // Legacy accounts awaiting a password change predate expiration metadata.
        return expiry is not null && (!long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds <= clock.GetUtcNow().ToUnixTimeSeconds());
    }
}
