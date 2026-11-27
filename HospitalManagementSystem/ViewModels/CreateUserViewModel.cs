using System.ComponentModel.DataAnnotations;
using HospitalManagementSystem.Services;

namespace HospitalManagementSystem.ViewModels;

public class CreateUserViewModel
{
    [Required, StringLength(256), Display(Name = "Username")]
    public string UserName { get; set; } = string.Empty;
    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;
    [Required, DataType(DataType.Password), Display(Name = "Confirm password")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;
    [Required(ErrorMessage = "Select a staff role."), Display(Name = "Role")]
    public string Role { get; set; } = string.Empty;

    public IReadOnlyList<string> AvailableRoles => HospitalRoles.Staff;
}
