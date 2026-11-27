using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HospitalManagementSystem.Controllers;

public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;

    public AccountController(
        SignInManager<ApplicationUser> signInManager)
    {
        _signInManager = signInManager;
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login()
    {
        return View(new LoginViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, [FromServices] TimeProvider clock)
    {
        if (!ModelState.IsValid)
        {
            ClearPassword(model);
            return View(model);
        }

        var user = await _signInManager.UserManager.FindByNameAsync(model.UserName);
        if (user is not null && !await TemporaryPasswords.IsExpiredAsync(_signInManager.UserManager, user, clock))
        {
            var result = await _signInManager.PasswordSignInAsync(user, model.Password,
                isPersistent: false, lockoutOnFailure: true);
            if (result.Succeeded)
                return user.MustChangePassword ? RedirectToAction(nameof(ChangePassword)) : RedirectToAction("Index", "Dashboard");
        }
        ClearPassword(model);

        ModelState.AddModelError(
            string.Empty,
            "Unable to log in. Check your details and try again.");

        return View(model);
    }
[Authorize]
[HttpPost]
[ValidateAntiForgeryToken]
public async Task<IActionResult> Logout()
{
    await _signInManager.SignOutAsync();

    return RedirectToAction("Index", "Home");
}
    [Authorize, HttpGet]
    public async Task<IActionResult> ChangePassword([FromServices] UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["RequiresPasswordChange"] = user.MustChangePassword;
        return View(new ChangePasswordViewModel());
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, [FromServices] TimeProvider clock,
        [FromServices] UserManager<ApplicationUser> userManager,
        [FromServices] HospitalManagementSystem.Data.ApplicationDbContext db)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!user.MustChangePassword) return RedirectToAction(nameof(ChangePassword));
        if (await TemporaryPasswords.IsExpiredAsync(userManager, user, clock))
        {
            await _signInManager.SignOutAsync();
            TempData["Feedback"] = "Your temporary password has expired. Contact your Administrator.";
            return RedirectToAction(nameof(Login));
        }
        ViewData["RequiresPasswordChange"] = user.MustChangePassword;
        if (user.MustChangePassword && model.CurrentPassword == model.NewPassword)
            ModelState.AddModelError(nameof(model.NewPassword), "Choose a password different from the temporary one.");
        if (ModelState.IsValid)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var changed = await userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
            if (changed.Succeeded)
            {
                user.MustChangePassword = false;
                var saved = await userManager.RemoveAuthenticationTokenAsync(user, TemporaryPasswords.Provider, TemporaryPasswords.ExpiryToken);
                if (saved.Succeeded)
                {
                    await transaction.CommitAsync();
                    await _signInManager.RefreshSignInAsync(user);
                    TempData["Feedback"] = "Password changed.";
                    return RedirectToAction("Index", "Dashboard");
                }
                changed = saved;
            }
            foreach (var error in changed.Errors) ModelState.AddModelError(string.Empty, error.Description);
        }
        return View(new ChangePasswordViewModel());
    }

    private const string RecoveryProvider = "HospitalManagement";
    private const string RecoveryToken = "PasswordRecoveryHash";

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> CreateRecoveryCode(string currentPassword,
        [FromServices] UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (string.IsNullOrEmpty(currentPassword) || !await userManager.CheckPasswordAsync(user, currentPassword))
        {
            TempData["Feedback"] = "Enter your current password to create a recovery code.";
            return RedirectToAction(nameof(ChangePassword));
        }

        var code = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        var saved = await userManager.SetAuthenticationTokenAsync(user, RecoveryProvider, RecoveryToken, RecoveryHash(code));
        if (!saved.Succeeded)
        {
            TempData["Feedback"] = "The recovery code could not be saved. Please try again.";
            return RedirectToAction(nameof(ChangePassword));
        }
        return View("RecoveryCode", code);
    }

    [AllowAnonymous, HttpGet]
    public IActionResult ForgotPassword() => View(new RecoverPasswordViewModel());

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(RecoverPasswordViewModel model,
        [FromServices] UserManager<ApplicationUser> userManager,
        [FromServices] HospitalManagementSystem.Data.ApplicationDbContext db)
    {
        if (!ModelState.IsValid) return View(new RecoverPasswordViewModel { Username = model.Username });

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await userManager.FindByNameAsync(model.Username.Trim());
        var stored = user is null ? null : await userManager.GetAuthenticationTokenAsync(user, RecoveryProvider, RecoveryToken);
        if (user is not null && stored is not null &&
            System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(stored),
                System.Text.Encoding.ASCII.GetBytes(RecoveryHash(model.NormalizedRecoveryCode))))
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            user.MustChangePassword = false;
            var result = await userManager.ResetPasswordAsync(user, token, model.NewPassword);
            if (result.Succeeded)
            {
                var removed = await userManager.RemoveAuthenticationTokenAsync(user, RecoveryProvider, RecoveryToken);
                if (removed.Succeeded)
                {
                    await transaction.CommitAsync();
                    TempData["Feedback"] = "Password reset. Sign in with your new password.";
                    return RedirectToAction(nameof(Login));
                }
            }
            else
            {
                foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
                return View(new RecoverPasswordViewModel { Username = model.Username });
            }
        }

        ModelState.AddModelError(string.Empty, "The password could not be reset. Check your username and recovery code.");
        return View(new RecoverPasswordViewModel { Username = model.Username });
    }

    [AllowAnonymous, HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult ResetPassword(string? userId, string? code) =>
        View(new ResetLinkViewModel { UserId = userId ?? "", Code = code ?? "" });

    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("password-recovery")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ResetPassword(ResetLinkViewModel model,
        [FromServices] UserManager<ApplicationUser> userManager,
        [FromServices] HospitalManagementSystem.Data.ApplicationDbContext db)
    {
        var form = new ResetLinkViewModel { UserId = model.UserId, Code = model.Code };
        if (!ModelState.IsValid) return View(form);
        var user = await userManager.FindByIdAsync(model.UserId);
        string? token = null;
        try { token = System.Text.Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(model.Code)); }
        catch (FormatException) { }

        if (user is not null && token is not null)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            user.MustChangePassword = false;
            var reset = await userManager.ResetPasswordAsync(user, token, model.NewPassword);
            if (reset.Succeeded && (await userManager.RemoveAuthenticationTokenAsync(user, RecoveryProvider, RecoveryToken)).Succeeded)
            {
                await transaction.CommitAsync();
                TempData["Feedback"] = "Password reset. Sign in with your new password.";
                return RedirectToAction(nameof(Login));
            }
            foreach (var error in reset.Errors.Where(error => error.Code.StartsWith("Password", StringComparison.Ordinal)))
                ModelState.AddModelError(string.Empty, error.Description);
        }

        if (ModelState.IsValid)
            ModelState.AddModelError(string.Empty, "This reset link could not be used. Request a new link.");
        return View(form);
    }

    private static string RecoveryHash(string code) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code)));

    private void ClearPassword(LoginViewModel model)
    {
        model.Password = string.Empty;
        ModelState.Remove(nameof(LoginViewModel.Password));
    }
    [AllowAnonymous]
[HttpGet]
public IActionResult AccessDenied()
{
    Response.StatusCode = StatusCodes.Status403Forbidden;
    return View();
}
}
