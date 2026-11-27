using System.ComponentModel.DataAnnotations;
using HospitalManagementSystem.Services;

namespace HospitalManagementSystem.ViewModels;

public class AssignStaffRoleViewModel
{
    [Required, StringLength(256), Display(Name = "Existing username")]
    public string ExistingUserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Select a staff role."), Display(Name = "Staff role")]
    public string ExistingRole { get; set; } = string.Empty;

    public IReadOnlyList<string> AvailableRoles => HospitalRoles.Staff;
}
