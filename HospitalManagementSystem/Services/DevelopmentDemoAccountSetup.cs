using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalManagementSystem.Services;

public class DevelopmentDemoAccountSetup(
    IWebHostEnvironment environment,
    DatabaseFoundation foundation,
    ApplicationDbContext db,
    UserManager<ApplicationUser> users,
    StaffAccountService accounts)
{
    private const string DemoDepartment = "Demo Outpatient";
    private const string DemoRegistration = "DEMO-RAVI-01";

    private static readonly (string Username, string Role)[] DemoAccounts =
    [
        ("demo.reception01", HospitalRoles.Receptionist),
        ("demo.doctor01", HospitalRoles.Doctor),
        ("demo.nurse01", HospitalRoles.Nurse),
        ("demo.lab01", HospitalRoles.LaboratoryStaff),
        ("demo.pharmacy01", HospitalRoles.Pharmacist),
        ("demo.accounts01", HospitalRoles.Accountant)
    ];

    public async Task<int> RunAsync()
    {
        if (!environment.IsDevelopment())
        {
            Console.Error.WriteLine("Demo account setup is available only in Development.");
            return 1;
        }

        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Run demo account setup in an interactive terminal for hidden password entry.");
            return 1;
        }

        var status = await foundation.InspectAsync();
        if (!status.Connected || !status.MigrationApplied)
        {
            Console.Error.WriteLine($"Demo account setup stopped ({status.State}). The reviewed hospital_management_dev database must be Ready.");
            return 1;
        }

        return await SeedAsync(PromptPassword, Console.WriteLine);
    }

    internal async Task<int> SeedAsync(Func<string, string?> readPassword, Action<string> report)
    {
        var needsReview = false;
        foreach (var (username, role) in DemoAccounts)
        {
            try
            {
                var created = false;
                var user = await users.FindByNameAsync(username);
                if (user is null)
                {
                    var password = readPassword(username);
                    if (string.IsNullOrEmpty(password))
                    {
                        report($"Needs review: {username} — no confirmed password entered.");
                        needsReview = true;
                        continue;
                    }

                    var result = await accounts.CreateAsync(username, password, role);
                    created = result.Succeeded;
                    // Recheck in case another run created the account while this terminal was prompting.
                    user = await users.FindByNameAsync(username);
                    if (user is null)
                    {
                        var reasons = string.Join(", ", result.Errors.Select(error => error.Code));
                        report($"Needs review: {username} — creation failed ({reasons}).");
                        needsReview = true;
                        continue;
                    }
                }

                var memberships = await users.GetRolesAsync(user);
                if (memberships.Count != 1 || !memberships.Contains(role, StringComparer.Ordinal))
                {
                    report($"Needs review: {username} — expected only {role}; existing roles: {(memberships.Count == 0 ? "none" : string.Join(", ", memberships))}.");
                    needsReview = true;
                    continue;
                }

                report(created ? $"Created: {username} ({role})." : $"Skipped: {username} ({role}) already exists.");
                if (role == HospitalRoles.Doctor && !await EnsureDoctorProfileAsync(user, report)) needsReview = true;
            }
            catch (Exception error) when (error is DbUpdateException or NpgsqlException or InvalidOperationException or TimeoutException)
            {
                db.ChangeTracker.Clear();
                report($"Needs review: {username} — setup could not finish. Check database status and rerun.");
                needsReview = true;
            }
        }
        return needsReview ? 1 : 0;
    }

    private async Task<bool> EnsureDoctorProfileAsync(ApplicationUser doctor, Action<string> report)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT 1 FROM "AspNetUsers" WHERE "Id" = {doctor.Id} FOR UPDATE""");
        if (await db.Doctors.AnyAsync(profile => profile.UserId == doctor.Id))
        {
            report("Skipped: demo.doctor01 already has a linked doctor profile.");
            return true;
        }

        if (await db.Doctors.AnyAsync(profile => profile.RegistrationNumber == DemoRegistration))
        {
            report($"Needs review: demo.doctor01 profile — registration number {DemoRegistration} is already in use.");
            return false;
        }

        // The same department, unique login link, registration number and fee used by Doctors/Profile.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO "Departments" ("Name") VALUES ({DemoDepartment}) ON CONFLICT ("Name") DO NOTHING""");
        var departmentId = await db.Departments.Where(department => department.Name == DemoDepartment)
            .Select(department => department.Id).SingleAsync();
        db.Doctors.Add(new DoctorProfile
        {
            UserId = doctor.Id,
            Name = "Ravi Silva",
            RegistrationNumber = DemoRegistration,
            DepartmentId = departmentId,
            ConsultationPrice = 1200m
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        report("Linked: demo.doctor01 → Ravi Silva in Demo Outpatient.");
        return true;
    }

    private static string? PromptPassword(string username)
    {
        Console.Write($"Password for {username} (hidden; Enter to skip): ");
        var password = TerminalPassword.Read();
        if (password.Length == 0) return null;
        Console.Write($"Confirm password for {username} (hidden): ");
        if (password == TerminalPassword.Read()) return password;
        Console.WriteLine("The two passwords did not match.");
        return null;
    }
}

