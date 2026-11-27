using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalManagementSystem.Controllers;

public record EmployeePage(List<Employee> Employees, List<Department> Departments,
    List<AttendanceEntry> Attendance, List<EmployeeLeave> Leave, Employee? Selected);

[Authorize(Roles = HospitalRoles.Administrator)]
public class EmployeesController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(long? id)
    {
        var selected = id is null ? null : await db.Employees.FindAsync(id);
        if (id is not null && selected is null) return NotFound();
        return View(new EmployeePage(
            await db.Employees.Include(e => e.Department).OrderBy(e => e.FullName).ToListAsync(),
            await db.Departments.OrderBy(d => d.Name).ToListAsync(),
            selected is null ? [] : await db.Attendance.Where(a => a.EmployeeId == id)
                .OrderByDescending(a => a.WorkDate).Take(90).ToListAsync(),
            selected is null ? [] : await db.LeaveEntries.Where(a => a.EmployeeId == id)
                .OrderByDescending(a => a.Starts).Take(90).ToListAsync(), selected));
    }

    [HttpPost]
    public async Task<IActionResult> Save(long? id, [Bind("EmployeeNumber,FullName,JobTitle,DepartmentId")] Employee input)
    {
        // Department is bound by its ID below; the navigation is populated by EF.
        ModelState.Remove(nameof(Employee.Department));
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.EmployeeNumber)
            || string.IsNullOrWhiteSpace(input.FullName) || string.IsNullOrWhiteSpace(input.JobTitle)
            || !await db.Departments.AnyAsync(d => d.Id == input.DepartmentId))
            return Feedback("Enter an employee number, name, job title, and department.", id);
        var employee = id is null ? new Employee() : await db.Employees.FindAsync(id);
        if (employee is null) return NotFound();
        employee.EmployeeNumber = input.EmployeeNumber.Trim().ToUpperInvariant();
        employee.FullName = input.FullName.Trim();
        employee.JobTitle = input.JobTitle.Trim();
        employee.DepartmentId = input.DepartmentId;
        if (id is null) db.Employees.Add(employee);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Feedback("That employee number is already in use.", id); }
        return Feedback("Employee saved.", employee.Id);
    }

    [HttpPost]
    public async Task<IActionResult> RecordAttendance(long id, DateOnly workDate, TimeOnly? checkIn, TimeOnly? checkOut)
    {
        if (!ModelState.IsValid || workDate.Year < 2000 || workDate > HospitalTime.Today
            || checkIn is null || checkOut is null || checkOut <= checkIn)
            return Feedback("Enter a completed same-day shift with check-out after check-in.", id);
        if (!await db.Employees.AnyAsync(e => e.Id == id)) return NotFound();
        db.Attendance.Add(new AttendanceEntry
        { EmployeeId = id, WorkDate = workDate, CheckIn = checkIn.Value, CheckOut = checkOut.Value });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Feedback("Attendance is already recorded for that employee and date.", id); }
        return Feedback("Attendance recorded.", id);
    }

    [HttpPost]
    public async Task<IActionResult> RecordLeave(long id, DateOnly starts, DateOnly ends, string? leaveType)
    {
        if (!ModelState.IsValid || starts.Year < 2000 || ends < starts
            || string.IsNullOrWhiteSpace(leaveType) || leaveType.Trim().Length > 80)
            return Feedback("Enter a leave type and valid start and end dates.", id);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var locked = await db.Employees.FromSql($"""SELECT * FROM "Employees" WHERE "Id" = {id} FOR UPDATE""")
            .AsNoTracking().ToListAsync();
        if (locked.Count == 0) return NotFound();
        if (await db.LeaveEntries.AnyAsync(l => l.EmployeeId == id && l.Starts <= ends && l.Ends >= starts))
            return Feedback("Leave already covers part of that date range.", id);
        db.LeaveEntries.Add(new EmployeeLeave
        {
            EmployeeId = id, Starts = starts, Ends = ends, LeaveType = leaveType.Trim(),
            ApprovedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Feedback("Approved leave recorded.", id);
    }

    private IActionResult Feedback(string message, long? id)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(Index), new { id });
    }
}
