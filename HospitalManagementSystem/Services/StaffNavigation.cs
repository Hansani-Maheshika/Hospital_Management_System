using System.Security.Claims;

namespace HospitalManagementSystem.Services;

public record StaffLink(string Controller, string Label);

public static class StaffNavigation
{
    public static IReadOnlyList<StaffLink> Work(ClaimsPrincipal user)
    {
        var links = new List<StaffLink>();
        if (user.IsInRole(HospitalRoles.Receptionist))
        {
            links.Add(new("Patients", "Patients"));
            links.Add(new("Appointments", "Appointment day view"));
        }
        else if (user.IsInRole(HospitalRoles.Doctor))
        {
            links.Add(new("Appointments", "My appointments"));
        }
        if (user.IsInRole(HospitalRoles.Receptionist) || user.IsInRole(HospitalRoles.Doctor) || user.IsInRole(HospitalRoles.Nurse))
            links.Add(new("Admissions", "Admissions"));
        if (user.IsInRole(HospitalRoles.Doctor))
            links.Add(new("Visits", "Consultations and records"));
        if (user.IsInRole(HospitalRoles.Doctor) && !user.IsInRole(HospitalRoles.Administrator))
            links.Add(new("Doctors", "My availability"));
        if (user.IsInRole(HospitalRoles.LaboratoryStaff))
            links.Add(new("Laboratory", "Laboratory"));
        if (user.IsInRole(HospitalRoles.Pharmacist))
            links.Add(new("Pharmacy", "Pharmacy"));
        if (user.IsInRole(HospitalRoles.Accountant))
            links.Add(new("Billing", "Billing"));
        var reportLabels = new List<string>();
        if (user.IsInRole(HospitalRoles.Receptionist)) reportLabels.Add("Patient and appointment reports");
        if (user.IsInRole(HospitalRoles.Accountant)) reportLabels.Add("Revenue report");
        if (user.IsInRole(HospitalRoles.Pharmacist)) reportLabels.Add("Pharmacy report");
        if (user.IsInRole(HospitalRoles.LaboratoryStaff)) reportLabels.Add("Laboratory report");
        if (user.IsInRole(HospitalRoles.Administrator) || reportLabels.Count > 0)
            links.Add(new("Reports", !user.IsInRole(HospitalRoles.Administrator) && reportLabels.Count == 1
                ? reportLabels[0] : "Reports"));
        return links;
    }

    public static IReadOnlyList<StaffLink> Management(ClaimsPrincipal user) =>
        user.IsInRole(HospitalRoles.Administrator)
            ?
            [
                new("Admin", "Staff accounts"),
                new("Doctors", "Doctors and departments"),
                new("Employees", "Employees"),
                new("StaffRecovery", "Staff password recovery"),
            ]
            : [];
}


