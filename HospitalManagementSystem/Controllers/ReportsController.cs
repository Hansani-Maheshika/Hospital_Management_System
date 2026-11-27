using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

public record ReportOption(string Key, string Label, string Role);
public record ReportRow(string Label, string Value);
public record ReportPage(ReportOption Current, List<ReportOption> Options, DateOnly From, DateOnly To, List<ReportRow> Rows);

[Authorize(Roles = HospitalRoles.Administrator + "," + HospitalRoles.Receptionist + "," + HospitalRoles.Accountant
    + "," + HospitalRoles.Pharmacist + "," + HospitalRoles.LaboratoryStaff)]
public class ReportsController(ApplicationDbContext db) : Controller
{
    private static readonly ReportOption[] Options =
    [
        new("patients", "Patient report", HospitalRoles.Receptionist),
        new("appointments", "Appointment report", HospitalRoles.Receptionist),
        new("revenue", "Revenue report", HospitalRoles.Accountant),
        new("pharmacy", "Pharmacy report", HospitalRoles.Pharmacist),
        new("laboratory", "Laboratory report", HospitalRoles.LaboratoryStaff),
        new("staff", "Staff report", HospitalRoles.Administrator)
    ];

    public async Task<IActionResult> Index(string? report, DateOnly? from, DateOnly? to)
    {
        var allowed = Options.Where(option => User.IsInRole(HospitalRoles.Administrator) || User.IsInRole(option.Role)).ToList();
        var selected = report is null ? allowed.FirstOrDefault() : allowed.SingleOrDefault(option => option.Key == report);
        if (selected is null) return Forbid();
        var first = from ?? HospitalTime.Today.AddDays(-29);
        var last = to ?? HospitalTime.Today;
        if (!ModelState.IsValid || first.Year < 1900 || last.Year > 9998 || first > last || last.DayNumber - first.DayNumber > 366)
        {
            ModelState.AddModelError("", "Select a valid date range of up to 367 days.");
            return View(new ReportPage(selected, allowed, first, last, []));
        }
        var start = HospitalTime.Utc(first.ToDateTime(TimeOnly.MinValue));
        var end = HospitalTime.Utc(last.AddDays(1).ToDateTime(TimeOnly.MinValue));
        List<ReportRow> rows = selected.Key switch
        {
            "patients" => await PatientRows(start, end),
            "appointments" => await AppointmentRows(start, end),
            "revenue" => await RevenueRows(start, end),
            "pharmacy" => await PharmacyRows(start, end),
            "laboratory" => await LaboratoryRows(start, end),
            _ => await StaffRows(first, last)
        };
        return View(new ReportPage(selected, allowed, first, last, rows));
    }

    private async Task<List<ReportRow>> PatientRows(DateTime start, DateTime end) =>
    [
        new("Registered patients (all time)", (await db.Patients.CountAsync()).ToString()),
        new("Distinct patients with appointments in period", (await db.Appointments
            .Where(a => a.StartsAt >= start && a.StartsAt < end && a.Status != AppointmentStatus.Cancelled)
            .Select(a => a.PatientId).Distinct().CountAsync()).ToString()),
        new("Inpatient admissions in period", (await db.Admissions.CountAsync(a => a.AdmittedAt >= start && a.AdmittedAt < end)).ToString())
    ];

    private async Task<List<ReportRow>> AppointmentRows(DateTime start, DateTime end)
    {
        var data = await db.Appointments.Where(a => a.StartsAt >= start && a.StartsAt < end)
            .GroupBy(a => new { a.Doctor.Name, a.Status })
            .OrderBy(g => g.Key.Name).ThenBy(g => g.Key.Status)
            .Select(g => new { g.Key.Name, g.Key.Status, Total = g.Count() }).ToListAsync();
        return data.Select(row => new ReportRow($"{row.Name} - {row.Status}", row.Total.ToString())).ToList();
    }

    private async Task<List<ReportRow>> RevenueRows(DateTime start, DateTime end) =>
    [
        new("Payments received in period", $"LKR {await db.Payments.Where(p => p.ReceivedAt >= start && p.ReceivedAt < end).SumAsync(p => p.Amount):N2}"),
        new("Invoice value issued in period", $"LKR {await db.Invoices.Where(i => i.IssuedAt >= start && i.IssuedAt < end)
            .SelectMany(i => i.Lines).SumAsync(l => l.Quantity * l.UnitPrice):N2}")
    ];

    private async Task<List<ReportRow>> PharmacyRows(DateTime start, DateTime end)
    {
        var today = HospitalTime.Today;
        var medicines = await db.Medicines.OrderBy(m => m.Name).Select(m => new
        {
            m.Name, m.ReorderLevel,
            Stock = m.Batches.Where(b => b.ExpiryDate >= today).Sum(b => (long)b.QuantityOnHand),
            Alerts = m.Batches.Count(b => b.QuantityOnHand > 0 && b.ExpiryDate <= today.AddDays(30))
        }).ToListAsync();
        var rows = medicines.Select(m => new ReportRow(m.Name,
            $"{m.Stock} usable units, {m.Alerts} expiry alerts{(m.Stock <= m.ReorderLevel ? ", low stock" : "")}")).ToList();
        rows.Insert(0, new("Units dispensed in period", (await db.Dispenses
            .Where(d => d.DispensedAt >= start && d.DispensedAt < end).SumAsync(d => (long)d.Quantity)).ToString()));
        return rows;
    }

    private async Task<List<ReportRow>> LaboratoryRows(DateTime start, DateTime end)
    {
        var tests = await db.LabOrders.Where(o => o.MedicalVisit.EncounterAt >= start && o.MedicalVisit.EncounterAt < end)
            .GroupBy(o => o.LaboratoryTest.Name).OrderBy(g => g.Key)
            .Select(g => new { Name = g.Key, Requested = g.Count(), Done = g.Count(o => o.CompletedAt != null) }).ToListAsync();
        return tests.Select(t => new ReportRow(t.Name, $"{t.Requested} requested, {t.Done} finalized to date")).ToList();
    }

    private async Task<List<ReportRow>> StaffRows(DateOnly from, DateOnly to)
    {
        var data = await db.Departments.OrderBy(d => d.Name).Select(d => new
        {
            d.Name, Employees = db.Employees.Count(e => e.DepartmentId == d.Id),
            Attendance = db.Attendance.Count(a => a.Employee.DepartmentId == d.Id && a.WorkDate >= from && a.WorkDate <= to),
            Leave = db.LeaveEntries.Count(l => l.Employee.DepartmentId == d.Id && l.Starts <= to && l.Ends >= from)
        }).ToListAsync();
        return data.Select(d => new ReportRow(d.Name, $"{d.Employees} employees, {d.Attendance} attendance records, {d.Leave} leave entries")).ToList();
    }
}

