using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;


namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Receptionist)]
public class PatientsController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = 20;
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        var query = db.Patients.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(p => p.PatientNumber.Contains(term) || p.FullName.ToUpper().Contains(term));
        }
        var patients = await query.OrderBy(p => p.FullName).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1).ToListAsync();
        return View(new PatientList(patients.Take(pageSize).ToList(), search, page, patients.Count > pageSize));
    }

    public async Task<IActionResult> Details(long id) =>
        await db.Patients.FindAsync(id) is { } patient ? View(patient) : NotFound();

    public async Task<IActionResult> Edit(long? id)
    {
        if (id is null) return View(new PatientInput());
        var patient = await db.Patients.FindAsync(id);
        if (patient is null) return NotFound();
        ViewData["PatientId"] = id;
        ViewData["PatientNumber"] = patient.PatientNumber;
        return View(new PatientInput
        {
            FullName = patient.FullName, DateOfBirth = patient.DateOfBirth, Sex = patient.Sex,
            Phone = patient.Phone, Address = patient.Address, EmergencyContact = patient.EmergencyContact
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(long? id, PatientInput input)
    {
        var patient = id is null ? new Patient() : await db.Patients.FindAsync(id);
        if (patient is null) return NotFound();
        if (string.IsNullOrWhiteSpace(input.FullName) || !input.FullName.Any(char.IsLetter))
            ModelState.AddModelError(nameof(input.FullName), "Enter a name containing at least one letter.");
        if (input.DateOfBirth is { } date && (date > HospitalTime.Today || date.Year < 1900))
            ModelState.AddModelError(nameof(input.DateOfBirth), "Enter a date from 1900 through today.");
        if (!ModelState.IsValid)
        {
            ViewData["PatientId"] = id;
            ViewData["PatientNumber"] = patient.PatientNumber;
            return View(input);
        }
        input.Apply(patient);
        if (id is null)
        {
            patient.Id = await db.Database.SqlQuery<long>(
                $"""SELECT nextval(pg_get_serial_sequence('"Patients"', 'Id')) AS "Value" """).SingleAsync();
            patient.PatientNumber = $"HMS-{patient.Id:D6}";
            db.Patients.Add(patient);
        }

        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = patient.Id });
    }
}
