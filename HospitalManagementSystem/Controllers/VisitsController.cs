using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Doctor)]
public class VisitsController(ApplicationDbContext db) : Controller
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private IQueryable<Appointment> AssignedAppointments => db.Appointments.Where(a => a.Doctor.UserId == UserId);
    private IQueryable<MedicalVisit> OwnVisits => db.MedicalVisits.AsNoTracking().AsSplitQuery()
        .Where(v => v.ClinicianUserId == UserId && v.Appointment.Doctor.UserId == UserId)
        .Include(v => v.Appointment).ThenInclude(a => a.Patient)
        .Include(v => v.Appointment).ThenInclude(a => a.Doctor)
        .Include(v => v.LabOrders).ThenInclude(o => o.LaboratoryTest)
        .Include(v => v.Prescriptions).ThenInclude(p => p.Medicine);

    public async Task<IActionResult> Index()
    {
        var work = await AssignedAppointments.AsNoTracking().Include(a => a.Patient)
            .Where(a => a.Status == AppointmentStatus.Booked || a.Status == AppointmentStatus.Completed)
            .OrderBy(a => a.Status != AppointmentStatus.Booked)
            .ThenByDescending(a => a.StartsAt).Take(100).ToListAsync();
        return View(work);
    }

    public async Task<IActionResult> Consult(long id)
    {
        var appointment = await AssignedAppointments.Include(a => a.Patient).SingleOrDefaultAsync(a => a.Id == id);
        if (appointment is null) return NotFound();
        var existing = await OwnVisits.Where(v => v.AppointmentId == id).Select(v => (long?)v.Id).SingleOrDefaultAsync();
        if (existing is not null) return RedirectToAction(nameof(Report), new { id = existing });
        return appointment.Status == AppointmentStatus.Booked
            ? await ConsultPage(appointment, new ConsultationInput()) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> Consult(long id, ConsultationInput input)
    {
        var doctorId = await AssignedAppointments.Where(a => a.Id == id).Select(a => a.DoctorId).SingleOrDefaultAsync();
        if (doctorId == 0) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await OutpatientLocks.DoctorAsync(db, doctorId)) return NotFound();
        var appointment = await AssignedAppointments.Include(a => a.Patient).Include(a => a.Doctor)
            .SingleOrDefaultAsync(a => a.Id == id && a.DoctorId == doctorId);
        if (appointment is null) return NotFound();
        var existing = await OwnVisits.Where(v => v.AppointmentId == id).Select(v => (long?)v.Id).SingleOrDefaultAsync();
        if (existing is not null) return RedirectToAction(nameof(Report), new { id = existing });
        if (appointment.Status != AppointmentStatus.Booked) return NotFound();
        if (string.IsNullOrWhiteSpace(input.Diagnosis) || string.IsNullOrWhiteSpace(input.TreatmentNotes))
            ModelState.AddModelError("", "Enter a diagnosis and treatment notes.");
        if (input.MedicineId is { } medicineId)
        {
            if (string.IsNullOrWhiteSpace(input.Directions) || input.Quantity is null
                || !await db.Medicines.AnyAsync(m => m.Id == medicineId))
                ModelState.AddModelError("", "Select an existing medicine and enter directions and quantity.");
        }
        else if (input.Quantity is not null || !string.IsNullOrWhiteSpace(input.Directions))
            ModelState.AddModelError("", "Select a medicine for the prescription or clear its directions and quantity.");
        var test = input.LaboratoryTestId is { } testId ? await db.LaboratoryTests.FindAsync(testId) : null;
        if (input.LaboratoryTestId is not null && test is null) ModelState.AddModelError("", "Select an existing lab test.");
        if (!ModelState.IsValid) return await ConsultPage(appointment, input);

        var visit = new MedicalVisit
        {
            Appointment = appointment, ClinicianUserId = UserId, EncounterAt = DateTime.UtcNow,
            Diagnosis = input.Diagnosis.Trim(), TreatmentNotes = input.TreatmentNotes.Trim(),
            ConsultationPrice = appointment.Doctor.ConsultationPrice
        };
        if (input.MedicineId is { } selectedMedicine)
            visit.Prescriptions.Add(new Prescription
            {
                MedicineId = selectedMedicine, Directions = input.Directions!.Trim(), Quantity = input.Quantity!.Value
            });
        if (test is not null)
            visit.LabOrders.Add(new LabOrder { LaboratoryTestId = test.Id, Price = test.Price });
        appointment.Status = AppointmentStatus.Completed;
        db.MedicalVisits.Add(visit);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Report), new { id = visit.Id });
    }

    public async Task<IActionResult> Report(long id) =>
        await OwnVisits.SingleOrDefaultAsync(v => v.Id == id) is { } visit ? View(visit) : NotFound();

    public async Task<IActionResult> History(long id)
    {
        if (!await AssignedAppointments.AnyAsync(a => a.PatientId == id && a.Status != AppointmentStatus.Cancelled)
            && !await db.Admissions.AnyAsync(a => a.PatientId == id && a.Doctor.UserId == UserId))
            return NotFound();
        var patient = await db.Patients.FindAsync(id);
        if (patient is null) return NotFound();
        var visits = await OwnVisits.Where(v => v.Appointment.PatientId == id)
            .OrderByDescending(v => v.EncounterAt).ToListAsync();
        var admissions = await db.Admissions.AsNoTracking()
            .Where(a => a.PatientId == id && a.Doctor.UserId == UserId)
            .OrderByDescending(a => a.AdmittedAt).ToListAsync();
        return View(new ClinicalHistory(patient, visits, admissions));
    }

    private async Task<IActionResult> ConsultPage(Appointment appointment, ConsultationInput input) =>
        View("Consult", new ConsultationPage(appointment, input,
            await db.Medicines.OrderBy(m => m.Name).ToListAsync(),
            await db.LaboratoryTests.OrderBy(t => t.Name).ToListAsync()));
}

