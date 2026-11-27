using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace HospitalManagementSystem.Models;

public class ApplicationUser : IdentityUser
{
    // Account disabling is reserved for a later administrative workflow.
    [NotMapped]
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
}

