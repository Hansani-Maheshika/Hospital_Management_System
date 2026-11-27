using Microsoft.AspNetCore.Identity;

namespace HospitalManagementSystem.Services;

// Adds missing definitions only; never replaces roles, users or memberships.
public class IdentityRoleSetup(RoleManager<IdentityRole> roles)
{
    public Task<bool> EnsureAsync() => EnsureRolesAsync(HospitalRoles.All);
    public Task<bool> EnsureStaffRolesAsync() => EnsureRolesAsync(HospitalRoles.Staff);

    private async Task<bool> EnsureRolesAsync(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (await roles.RoleExistsAsync(name)) continue;
            var result = await roles.CreateAsync(new IdentityRole(name));
            // Another setup process may have created the same role meanwhile.
            if (!result.Succeeded && !await roles.RoleExistsAsync(name)) return false;
        }
        return true;
    }
}
