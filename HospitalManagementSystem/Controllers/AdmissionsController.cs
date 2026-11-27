using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalManagementSystem.Controllers;

public record AdmissionPage(List<Admission> Admissions, List<DoctorProfile> Doctors, List<ApplicationUser> Nurses, Patient? Patient);

[Authorize(Roles = HospitalRoles.Receptionist + "," + HospitalRoles.Doctor + "," + HospitalRoles.Nurse)]
public class AdmissionsController(ApplicationDbContext db, UserManager<ApplicationUser> users) : Controller
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public async Task<IActionResult> Index(long? patientId)
    {
        var receptionist = User.IsInRole(HospitalRoles.Receptionist);
        var admissions = db.Admissions.AsNoTracking().Include(a => a.Patient).Include(a => a.Doctor).AsQueryable();
        var doctor = User.IsInRole(HospitalRoles.Doctor);
        var nurse = User.IsInRole(HospitalRoles.Nurse);
        if (!receptionist)
            admissions = admissions.Where(a => (doctor && a.Doctor.UserId == UserId)
                || (nurse && a.NurseUserId == UserId && a.DischargedAt == null));
        if (patientId is { } patient) admissions = admissions.Where(a => a.PatientId == patient);
        return View(new AdmissionPage(
            await admissions.OrderByDescending(a => a.AdmittedAt).Take(100).ToListAsync(),
            receptionist ? await db.Doctors.OrderBy(d => d.Name).ToListAsync() : [],
            receptionist ? (await users.GetUsersInRoleAsync(HospitalRoles.Nurse)).ToList() : [],
            receptionist && patientId is not null ? await db.Patients.FindAsync(patientId) : null));
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Receptionist)]
    public async Task<IActionResult> Admit(long patientId, long doctorId, string? nurseUserId, string? ward, string? bed, decimal dailyRate)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(ward) || ward.Trim().Length > 80
            || string.IsNullOrWhiteSpace(bed) || bed.Trim().Length > 40 || !HospitalTime.ValidMoney(dailyRate))
            return Feedback("Enter a ward, bed and a valid LKR daily rate.", patientId);
        if (!await db.Patients.AnyAsync(p => p.Id == patientId) || !await db.Doctors.AnyAsync(d => d.Id == doctorId))
            return NotFound();
        if (nurseUserId is not null)
        {
            var nurse = await users.FindByIdAsync(nurseUserId);
            if (nurse is null || !await users.IsInRoleAsync(nurse, HospitalRoles.Nurse))
                return Feedback("Choose a valid Nurse or leave the assignment empty.", patientId);
        }

        db.Admissions.Add(new Admission
        {
            PatientId = patientId, DoctorId = doctorId, NurseUserId = nurseUserId, Ward = ward.Trim().ToUpperInvariant(),
            Bed = bed.Trim().ToUpperInvariant(), DailyRate = dailyRate, AdmittedAt = DateTime.UtcNow
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Feedback("The patient already has an active admission or the bed is occupied.", patientId); }
        return Feedback("Admission recorded.", patientId);
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Doctor)]
    public async Task<IActionResult> Discharge(long id, string? summary)
    {
        var assigned = db.Admissions.Where(a => a.Id == id && a.Doctor.UserId == UserId);
        if (!await assigned.AnyAsync()) return NotFound();
        if (string.IsNullOrWhiteSpace(summary) || summary.Trim().Length > 4000)
            return Feedback("Enter a discharge summary of up to 4,000 characters.", null);
        var updated = await assigned.Where(a => a.DischargedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DischargedAt, DateTime.UtcNow)
                .SetProperty(a => a.DischargeSummary, summary.Trim()));
        return Feedback(updated == 1 ? "Discharge recorded. The bed is available again." : "This admission is already discharged.", null);
    }

    private IActionResult Feedback(string message, long? patientId)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(Index), new { patientId });
    }
}

