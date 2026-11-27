using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalManagementSystem.Services;

public class StaffAccountService(ApplicationDbContext db,
    UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles)
{
    public async Task<IdentityResult> CreateAsync(string userName, string password, string role)
    {
        if (!HospitalRoles.Staff.Contains(role, StringComparer.Ordinal))
            return Failure("InvalidStaffRole", "Select a valid staff role.");

        try
        {
            // Identity's EF stores use this same scoped DbContext/transaction.
            await using var transaction = await db.Database.BeginTransactionAsync();
            if (!await roles.RoleExistsAsync(role))
                return Failure("StaffRoleMissing", "The selected role is not configured. Run staff-role setup first.");

            var user = new ApplicationUser { UserName = userName.Trim() };
            var creation = await users.CreateAsync(user, password);
            if (!creation.Succeeded)
            {
                await transaction.RollbackAsync();
                db.ChangeTracker.Clear();
                return creation;
            }

            var assignment = await users.AddToRoleAsync(user, role);
            if (!assignment.Succeeded)
            {
                await transaction.RollbackAsync();
                db.ChangeTracker.Clear();
                return assignment;
            }

            await transaction.CommitAsync();
            return IdentityResult.Success;
        }
        catch (Exception error) when (error is DbUpdateException or NpgsqlException
            or InvalidOperationException or TimeoutException)
        {
            // Disposal rolls back an uncommitted transaction. Never expose provider errors.
            db.ChangeTracker.Clear();
            return Failure("StaffAccountFailed", "The account and role could not be saved. Please try again.");
        }
    }

    public async Task<IdentityResult> AssignToExistingAsync(string userName, string role)
    {
        if (!HospitalRoles.Staff.Contains(role, StringComparer.Ordinal))
            return Failure("InvalidStaffRole", "Select a valid staff role.");
        if (string.IsNullOrWhiteSpace(userName))
            return Failure("ExistingUserRequired", "Enter an existing username.");

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var user = await users.FindByNameAsync(userName.Trim());
            if (user is null)
                return Failure("ExistingUserNotFound", "No account was found with that username.");

            // Serialize assignments for this account, then re-read its memberships.
            // Parameters are passed safely; no submitted text becomes SQL code.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""SELECT 1 FROM "AspNetUsers" WHERE "Id" = {user.Id} FOR UPDATE""");
            var currentRoles = await users.GetRolesAsync(user);
            if (currentRoles.Count > 0)
                return Failure("ExistingRolePresent", "This account already has a role. Existing roles were left unchanged.");
            if (!await roles.RoleExistsAsync(role))
                return Failure("StaffRoleMissing", "The selected role is not configured. Run staff-role setup first.");

            var result = await users.AddToRoleAsync(user, role);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync();
                db.ChangeTracker.Clear();
                return result;
            }

            await transaction.CommitAsync();
            return IdentityResult.Success;
        }
        catch (Exception error) when (error is DbUpdateException or NpgsqlException
            or InvalidOperationException or TimeoutException)
        {
            db.ChangeTracker.Clear();
            return Failure("StaffAssignmentFailed", "The role could not be assigned. Please try again.");
        }
    }

    private static IdentityResult Failure(string code, string description) =>
        IdentityResult.Failed(new IdentityError { Code = code, Description = description });
}
