namespace HospitalManagementSystem.Services;

public static class HospitalRoles
{
    public const string Administrator = "Administrator";
    public const string Doctor = "Doctor";
    public const string Nurse = "Nurse";
    public const string Receptionist = "Receptionist";
    public const string LaboratoryStaff = "Laboratory Staff";
    public const string Pharmacist = "Pharmacist";
    public const string Accountant = "Accountant";

    // One shared allowlist for the form, server validation and repeatable setup.
    public static IReadOnlyList<string> Staff { get; } = Array.AsReadOnly(new[]
        { Doctor, Nurse, Receptionist, LaboratoryStaff, Pharmacist, Accountant });
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(new[]
        { Administrator, Doctor, Nurse, Receptionist, LaboratoryStaff, Pharmacist, Accountant });
}
