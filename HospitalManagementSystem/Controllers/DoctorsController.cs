using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Administrator + "," + HospitalRoles.Doctor)]
public class DoctorsController(ApplicationDbContext db, UserManager<ApplicationUser> users) : Controller
{
    public async Task<IActionResult> Index()
    {
        if (!User.IsInRole(HospitalRoles.Administrator))
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return View(new DoctorSetup([], await db.Doctors.Where(d => d.UserId == userId).ToListAsync(),
                await db.DoctorSchedules.Include(s => s.Doctor).Where(s => s.Doctor.UserId == userId)
                    .OrderByDescending(s => s.StartsAt).ToListAsync(), []));
        }
        return View(new DoctorSetup(
            await db.Departments.OrderBy(d => d.Name).ToListAsync(),
            await db.Doctors.Include(d => d.Department).Include(d => d.User).OrderBy(d => d.Name).ToListAsync(),
            await db.DoctorSchedules.Include(s => s.Doctor).OrderByDescending(s => s.StartsAt).ToListAsync(),
            (await users.GetUsersInRoleAsync(HospitalRoles.Doctor)).OrderBy(u => u.UserName).ToList()));
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Administrator)]
    public async Task<IActionResult> Department(Department input)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Name))
            return Feedback("Enter a department name of up to 100 characters.");
        db.Departments.Add(new Department { Name = input.Name.Trim() });
        return await Save("Department created.", "A department with that name already exists.");
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Administrator)]
    public async Task<IActionResult> Profile(long? id, DoctorInput input)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Name)
            || string.IsNullOrWhiteSpace(input.RegistrationNumber)
            || !HospitalTime.ValidMoney(input.ConsultationPrice)
            || !await db.Departments.AnyAsync(d => d.Id == input.DepartmentId))
            return Feedback("Provide a doctor name, registration number, department and valid LKR fee.");
        var login = await users.FindByIdAsync(input.UserId);
        if (login is null || !await users.IsInRoleAsync(login, HospitalRoles.Doctor))
            return Feedback("Select a user with the Doctor role.");
        var doctor = id is null ? new DoctorProfile() : await db.Doctors.FindAsync(id);
        if (doctor is null) return NotFound();
        if (id is not null && doctor.UserId != input.UserId)
            return Feedback("An existing profile keeps its original login to preserve clinical ownership.");
        doctor.Name = input.Name.Trim();
        doctor.RegistrationNumber = input.RegistrationNumber.Trim();
        doctor.DepartmentId = input.DepartmentId;
        doctor.UserId = input.UserId;
        doctor.ConsultationPrice = input.ConsultationPrice;
        if (id is null) db.Doctors.Add(doctor);
        return await Save("Doctor profile saved.", "That registration number or login is already linked.");
    }

    [HttpPost]
    public async Task<IActionResult> Schedule(long doctorId, DateTime startsAt, DateTime endsAt, int slotMinutes)
    {
        if (!ModelState.IsValid || startsAt.Year < 2000 || startsAt.Year > 9998 || endsAt <= startsAt
            || startsAt.Date != endsAt.Date || startsAt.Ticks % TimeSpan.TicksPerMinute != 0
            || slotMinutes is < 5 or > 120
            || (endsAt - startsAt).TotalMinutes % slotMinutes != 0)
            return Feedback("Enter a same-day window divided into whole slots of 5 to 120 minutes.");
        var start = HospitalTime.Utc(startsAt);
        var end = HospitalTime.Utc(endsAt);
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await CanManageSchedule(doctorId) || !await OutpatientLocks.DoctorAsync(db, doctorId)) return NotFound();
        if (await db.DoctorSchedules.AnyAsync(s => s.DoctorId == doctorId && s.StartsAt < end && s.EndsAt > start))
            return Feedback("This availability overlaps an existing window.");
        db.DoctorSchedules.Add(new DoctorSchedule { DoctorId = doctorId, StartsAt = start, EndsAt = end, SlotMinutes = slotMinutes });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Feedback("Availability added.");
    }

    [HttpPost]
    public async Task<IActionResult> RemoveSchedule(long id)
    {
        var schedule = await db.DoctorSchedules.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
        if (schedule is null || !await CanManageSchedule(schedule.DoctorId)) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await OutpatientLocks.DoctorAsync(db, schedule.DoctorId)) return NotFound();
        if (await db.Appointments.AnyAsync(a => a.ScheduleId == id))
            return Feedback("This window has appointment history and must be retained.");
            await db.DoctorSchedules.Where(s => s.Id == id).ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return Feedback("Availability removed.");
    }

    private Task<bool> CanManageSchedule(long doctorId)
    {
        if (User.IsInRole(HospitalRoles.Administrator)) return Task.FromResult(true);
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return db.Doctors.AnyAsync(d => d.Id == doctorId && d.UserId == userId);
    }

    private IActionResult Feedback(string message)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> Save(string success, string conflict)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        { return Feedback(conflict); }
        return Feedback(success);
    }
}


