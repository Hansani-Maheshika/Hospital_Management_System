using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Receptionist + "," + HospitalRoles.Doctor)]
public class AppointmentsController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(DateOnly? day, long? doctorId, long? patientId, long? editId)
    {
        var date = day is { Year: >= 2000 and <= 9998 } valid ? valid : HospitalTime.Today;
        var start = HospitalTime.Utc(date.ToDateTime(TimeOnly.MinValue));
        var end = start.AddDays(1);
        var doctors = VisibleDoctors();
        var receptionist = User.IsInRole(HospitalRoles.Receptionist);
        var showUpcoming = !receptionist && day is null;
        var appointmentQuery = db.Appointments.AsNoTracking().Include(a => a.Patient).Include(a => a.Doctor)
            .Where(a => doctors.Any(d => d.Id == a.DoctorId) && (doctorId == null || a.DoctorId == doctorId));
        var appointments = showUpcoming
            ? await appointmentQuery.Where(a => a.Status == AppointmentStatus.Booked && a.StartsAt >= start)
                .OrderBy(a => a.StartsAt).ThenBy(a => a.Id).Take(50).ToListAsync()
            : await appointmentQuery.Where(a => a.StartsAt >= start && a.StartsAt < end)
                .OrderBy(a => a.StartsAt).ThenBy(a => a.Id).ToListAsync();
        ViewData["ShowUpcoming"] = showUpcoming;
        var editing = receptionist && editId is not null ? await db.Appointments.FindAsync(editId) : null;
        if (receptionist && editId is not null && editing?.Status != AppointmentStatus.Booked) return NotFound();
        var selectedPatient = editing?.PatientId ?? patientId;
        var patient = receptionist && selectedPatient is not null ? await db.Patients.FindAsync(selectedPatient) : null;
        var schedules = !receptionist ? [] : await db.DoctorSchedules
            .Where(s => (doctorId == null || s.DoctorId == doctorId) && s.StartsAt >= start && s.StartsAt < end).OrderBy(s => s.StartsAt).ToListAsync();
        return View(new AppointmentDay(date, doctorId, await doctors.OrderBy(d => d.Name).ToListAsync(),
            appointments, schedules, patient, editing));
    }

    public async Task<IActionResult> Calendar(DateOnly? month, long? doctorId, long? patientId, long? editId)
    {
        var date = month is { Year: >= 2000 and <= 9998 } valid ? valid : HospitalTime.Today;
        var first = new DateOnly(date.Year, date.Month, 1);
        var start = HospitalTime.Utc(first.ToDateTime(TimeOnly.MinValue));
        var end = HospitalTime.Utc(first.AddMonths(1).ToDateTime(TimeOnly.MinValue));
        var doctors = VisibleDoctors();
        var rows = await db.Appointments.Where(a => doctors.Any(d => d.Id == a.DoctorId)
            && (doctorId == null || a.DoctorId == doctorId) && a.StartsAt >= start && a.StartsAt < end
            && a.Status != AppointmentStatus.Cancelled).Select(a => a.StartsAt).ToListAsync();
        var counts = rows.GroupBy(time => DateOnly.FromDateTime(HospitalTime.Local(time)))
            .ToDictionary(group => group.Key, group => group.Count());
        return View(new AppointmentCalendar(first, doctorId, patientId, editId,
            await doctors.OrderBy(d => d.Name).ToListAsync(), counts));
    }

    private IQueryable<DoctorProfile> VisibleDoctors()
    {
        var doctors = db.Doctors.AsNoTracking();
        if (User.IsInRole(HospitalRoles.Receptionist)) return doctors;
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return doctors.Where(d => d.UserId == userId);
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Receptionist)]
    public async Task<IActionResult> Book(long patientId, long scheduleId, DateTime startsAt, long? id)
    {
        var schedule = await db.DoctorSchedules.AsNoTracking().SingleOrDefaultAsync(s => s.Id == scheduleId);
        if (schedule is null) return NotFound();
        IActionResult Feedback(string message)
        {
            TempData["Feedback"] = message;
            return RedirectToAction(nameof(Index), new { day = DateOnly.FromDateTime(HospitalTime.Local(schedule.StartsAt)),
                doctorId = schedule.DoctorId, patientId, editId = id });
        }
        await using var transaction = await db.Database.BeginTransactionAsync();
        var originalDoctor = id is null ? schedule.DoctorId : await db.Appointments.Where(a => a.Id == id)
            .Select(a => a.DoctorId).SingleOrDefaultAsync();
        // Both doctor rows are locked in canonical order when rescheduling across doctors.
        foreach (var doctor in new[] { originalDoctor, schedule.DoctorId }.Distinct().Order())
            if (!await OutpatientLocks.DoctorAsync(db, doctor)) return NotFound();
        if (!await db.DoctorSchedules.AnyAsync(s => s.Id == scheduleId)
            || !await db.Patients.AnyAsync(p => p.Id == patientId)) return NotFound();
        var appointment = id is null ? new Appointment { PatientId = patientId } : await db.Appointments.FindAsync(id);
        if (appointment is null || appointment.PatientId != patientId) return NotFound();
        if (appointment.Status != AppointmentStatus.Booked || (id is not null && appointment.DoctorId != originalDoctor))
            return Feedback("The appointment changed. Refresh the schedule before trying again.");
        if (!ModelState.IsValid || startsAt.Year < 2000 || startsAt.Year > 9998)
            return Feedback("Choose a future slot from the doctor's availability.");
        var start = HospitalTime.Utc(startsAt);
        if (start < schedule.StartsAt || start >= schedule.EndsAt || start < DateTime.UtcNow
            || (start - schedule.StartsAt).Ticks % TimeSpan.FromMinutes(schedule.SlotMinutes).Ticks != 0)
            return Feedback("Choose a future slot from the doctor's availability.");
        var end = start.AddMinutes(schedule.SlotMinutes);
        if (end > schedule.EndsAt || await db.Appointments.AnyAsync(a => a.Id != id && a.DoctorId == schedule.DoctorId
            && a.Status != AppointmentStatus.Cancelled && a.StartsAt < end && a.EndsAt > start))
            return Feedback("That time is already booked. Choose another slot.");
        appointment.DoctorId = schedule.DoctorId;
        appointment.ScheduleId = scheduleId;
        appointment.StartsAt = start;
        appointment.EndsAt = end;
        if (id is null) db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Feedback"] = "Appointment saved.";
        return RedirectToAction(nameof(Index), new { day = DateOnly.FromDateTime(startsAt), doctorId = schedule.DoctorId });
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Receptionist)]
    public async Task<IActionResult> Cancel(long id)
    {
        var previous = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (previous is null) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await OutpatientLocks.DoctorAsync(db, previous.DoctorId);
        var changed = await db.Appointments.Where(a => a.Id == id && a.DoctorId == previous.DoctorId
            && a.Status == AppointmentStatus.Booked).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AppointmentStatus.Cancelled));
        await transaction.CommitAsync();
        TempData["Feedback"] = changed == 1 ? "Appointment cancelled." : "The appointment changed. Refresh before trying again.";
        return RedirectToAction(nameof(Index), new { day = DateOnly.FromDateTime(HospitalTime.Local(previous.StartsAt)), doctorId = previous.DoctorId });
    }
    [HttpPost, Authorize(Roles = HospitalRoles.Receptionist)]
    public async Task<IActionResult> MarkNoShow(long id)
    {
        var appointment = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (appointment is null) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await OutpatientLocks.DoctorAsync(db, appointment.DoctorId);
        var now = DateTime.UtcNow;
        var updated = await db.Appointments.Where(a => a.Id == id && a.DoctorId == appointment.DoctorId
            && a.Status == AppointmentStatus.Booked && a.EndsAt <= now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.Status, AppointmentStatus.NoShow));
        await transaction.CommitAsync();
        TempData["Feedback"] = updated == 1 ? "Appointment marked as no-show." : "Only ended, booked appointments can be marked as no-show.";
        return RedirectToAction(nameof(Index), new { day = DateOnly.FromDateTime(HospitalTime.Local(appointment.StartsAt)),
            doctorId = appointment.DoctorId });
    }
}
