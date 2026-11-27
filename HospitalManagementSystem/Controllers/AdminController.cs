using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Administrator)]
public class AdminController(StaffAccountService staffAccounts) : Controller
{
    [HttpGet]
    public IActionResult Index() => View(new CreateUserViewModel());

    [HttpGet]
    public IActionResult CreateUser() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateUser(CreateUserViewModel model)
    {
        // Do not trust the dropdown: a caller can post any value directly.
        if (!string.IsNullOrWhiteSpace(model.Role)
            && !HospitalRoles.Staff.Contains(model.Role, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(model.Role), "Select a valid staff role.");

        if (!ModelState.IsValid) return ShowFormWithErrors(model);

        var result = await staffAccounts.CreateAsync(model.UserName, model.Password, model.Role);
        if (result.Succeeded)
        {
            TempData["SuccessMessage"] = "User account created successfully.";
            TempData["CreatedUserName"] = model.UserName.Trim();
            TempData["AssignedRole"] = model.Role;
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);
        return ShowFormWithErrors(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignRole(AssignStaffRoleViewModel model)
    {
        if (!string.IsNullOrWhiteSpace(model.ExistingRole)
            && !HospitalRoles.Staff.Contains(model.ExistingRole, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(model.ExistingRole), "Select a valid staff role.");

        if (ModelState.IsValid)
        {
            var result = await staffAccounts.AssignToExistingAsync(model.ExistingUserName, model.ExistingRole);
            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = "Staff role assigned successfully.";
                TempData["CreatedUserName"] = model.ExistingUserName.Trim();
                TempData["AssignedRole"] = model.ExistingRole;
                return RedirectToAction(nameof(Index));
            }
            foreach (var error in result.Errors)
                ModelState.AddModelError(error.Code is "ExistingUserRequired" or "ExistingUserNotFound"
                    ? nameof(model.ExistingUserName) : nameof(model.ExistingRole), error.Description);
        }

        // Separate field names keep Create User and assignment validation independent.
        ViewData["AssignRoleForm"] = model;
        return View(nameof(Index), new CreateUserViewModel());
    }

    private IActionResult ShowFormWithErrors(CreateUserViewModel model)
    {
        model.Password = string.Empty;
        model.ConfirmPassword = string.Empty;
        // Keep field errors, username and role; erase only submitted password values.
        ModelState.SetModelValue(nameof(model.Password), string.Empty, string.Empty);
        ModelState.SetModelValue(nameof(model.ConfirmPassword), string.Empty, string.Empty);
        return View(nameof(Index), model);
    }
}
