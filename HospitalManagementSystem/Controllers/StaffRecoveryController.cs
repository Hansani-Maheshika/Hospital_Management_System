using System.Globalization;
using System.Security.Cryptography;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class StaffRecoveryController(UserManager<ApplicationUser> users,
    ApplicationDbContext db, TimeProvider clock) : Controller
{
    [HttpGet]
    public IActionResult Index() => View(new StaffRecoveryViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(StaffRecoveryViewModel model)
    {
        if (!model.Verified)
            ModelState.AddModelError(nameof(model.Verified), "Confirm that you verified the staff member's identity.");

        if (ModelState.IsValid)
        {
            var administrator = await users.GetUserAsync(User);
            if (administrator is null || !await users.CheckPasswordAsync(administrator, model.CurrentPassword))
                ModelState.AddModelError(string.Empty, "Enter your current Administrator password.");
            else
            {
                var account = await users.FindByNameAsync(model.Username.Trim());
                if (account is null || await users.IsInRoleAsync(account, HospitalRoles.Administrator))
                    ModelState.AddModelError(string.Empty, "Choose an existing staff account.");
                else
                    return await IssueTemporaryPassword(account, administrator.Id);
            }
        }

        return View(new StaffRecoveryViewModel { Username = model.Username });
    }

    private async Task<IActionResult> IssueTemporaryPassword(ApplicationUser account, string administratorId)
    {
        var expiredAt = clock.GetUtcNow().Add(TemporaryPasswords.Lifetime);
        var password = "T!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "a1";
        await using var transaction = await db.Database.BeginTransactionAsync();
        var token = await users.GeneratePasswordResetTokenAsync(account);
        account.MustChangePassword = true;
        var reset = await users.ResetPasswordAsync(account, token, password);
        if (reset.Succeeded)
        {
            reset = await users.SetAuthenticationTokenAsync(account, TemporaryPasswords.Provider,
                TemporaryPasswords.ExpiryToken, expiredAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        }
        if (!reset.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "The temporary password could not be issued. Please try again.");
            return View("Index", new StaffRecoveryViewModel { Username = account.UserName ?? "" });
        }

        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = administratorId,
            Action = "Issue temporary password",
            EntityType = "Staff account",
            EntityId = account.Id,
            OccurredAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return View("TemporaryPassword", password);
    }
}
