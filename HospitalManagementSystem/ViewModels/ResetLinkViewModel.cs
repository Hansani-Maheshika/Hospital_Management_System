using System.ComponentModel.DataAnnotations;

namespace HospitalManagementSystem.ViewModels;

public class ResetLinkViewModel
{
    [Required, StringLength(450)] public string UserId { get; set; } = "";
    [Required, StringLength(2048)] public string Code { get; set; } = "";
    [Required, StringLength(256)] public string NewPassword { get; set; } = "";
    [Required, Compare(nameof(NewPassword), ErrorMessage = "Enter the same new password in both fields.")]
    public string ConfirmPassword { get; set; } = "";
}

public class StaffRecoveryViewModel
{
    [Required, StringLength(256)] public string Username { get; set; } = "";
    [Required, StringLength(256)] public string CurrentPassword { get; set; } = "";
    public bool Verified { get; set; }
}
