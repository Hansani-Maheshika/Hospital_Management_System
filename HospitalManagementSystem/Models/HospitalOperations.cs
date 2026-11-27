using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Models;

public class Employee
{
    public long Id { get; set; }
    [Required, StringLength(40)] public string EmployeeNumber { get; set; } = "";
    [Required, StringLength(120)] public string FullName { get; set; } = "";
    [Required, StringLength(80)] public string JobTitle { get; set; } = "";
    public long DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
}

public class AttendanceEntry
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateOnly WorkDate { get; set; }
    public TimeOnly CheckIn { get; set; }
    public TimeOnly CheckOut { get; set; }
}

public class EmployeeLeave
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateOnly Starts { get; set; }
    public DateOnly Ends { get; set; }
    [Required, StringLength(80)] public string LeaveType { get; set; } = "";
    public string ApprovedByUserId { get; set; } = "";
}

public class Admission
{
    public long Id { get; set; }
    public long PatientId { get; set; }
    public Patient Patient { get; set; } = null!;
    public long DoctorId { get; set; }
    public DoctorProfile Doctor { get; set; } = null!;
    public string? NurseUserId { get; set; }
    public ApplicationUser? NurseUser { get; set; }
    [Required, StringLength(80)] public string Ward { get; set; } = "";
    [Required, StringLength(40)] public string Bed { get; set; } = "";
    public DateTime AdmittedAt { get; set; }
    public DateTime? DischargedAt { get; set; }
    [StringLength(4000)] public string? DischargeSummary { get; set; }
    [Precision(12, 2)] public decimal DailyRate { get; set; }
}

public class PatientDocument
{
    public long Id { get; set; }
    public long PatientId { get; set; }
    public Patient Patient { get; set; } = null!;
    [Required, StringLength(150)] public string FileName { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public string UploadedByUserId { get; set; } = "";
    public DateTime UploadedAt { get; set; }
}
