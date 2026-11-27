using System.ComponentModel.DataAnnotations;

namespace HospitalManagementSystem.ViewModels;

public class RecoverPasswordViewModel
{
    [Required(ErrorMessage = "Enter your username."), StringLength(256)]
    public string Username { get; set; } = "";

    [Required(ErrorMessage = "Paste your recovery code.")]
    [StringLength(128, ErrorMessage = "Paste only the recovery code you saved.")]
    [RegularExpression(@"\s*(?:[A-Fa-f0-9][\s-]*){48}",
        ErrorMessage = "Paste the full recovery code you saved. Spaces and dashes are okay.")]
    public string RecoveryCode { get; set; } = "";

    [Required(ErrorMessage = "Enter a new password.")]
    public string NewPassword { get; set; } = "";

    [Required(ErrorMessage = "Enter your new password again.")]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match. Enter the same new password in both fields.")]
    public string ConfirmPassword { get; set; } = "";

    public string NormalizedRecoveryCode =>
        string.Concat(RecoveryCode.Where(character => character != '-' && !char.IsWhiteSpace(character))).ToUpperInvariant();
}
