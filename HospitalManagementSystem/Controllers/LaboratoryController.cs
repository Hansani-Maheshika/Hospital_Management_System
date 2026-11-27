using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.LaboratoryStaff)]
public class LaboratoryController(ApplicationDbContext db) : Controller
{
    private IQueryable<LabOrder> Worklist => db.LabOrders.AsNoTracking().Include(o => o.LaboratoryTest)
        .Include(o => o.MedicalVisit).ThenInclude(v => v.Appointment).ThenInclude(a => a.Patient);

    public async Task<IActionResult> Index() => View(new LaboratoryPage(
        await db.LaboratoryTests.OrderBy(t => t.Name).ToListAsync(),
        await Worklist.OrderBy(o => o.CompletedAt != null).ThenByDescending(o => o.Id).ToListAsync()));

    [HttpPost]
    public async Task<IActionResult> AddTest(string? name, decimal price)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100
            || !HospitalTime.ValidMoney(price))
            return Feedback("Enter a test name and a valid LKR price.");
        db.LaboratoryTests.Add(new LaboratoryTest { Name = name.Trim(), Price = price });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Feedback("This test name is already in the catalogue."); }
        return Feedback("Test added.");
    }

    [HttpPost]
    public async Task<IActionResult> Collect(long id)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var changed = await db.LabOrders.Where(o => o.Id == id && o.CollectedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.CollectedAt, DateTime.UtcNow)
                .SetProperty(o => o.CollectedBy, userId));
        return Feedback(changed == 1 ? "Sample collection recorded." : "Collection was already recorded or the request is unavailable.");
    }

    [HttpPost]
    public async Task<IActionResult> Complete(long id, string? result)
    {
        if (string.IsNullOrWhiteSpace(result) || result.Trim().Length > 2000)
            return Feedback("Enter a result of up to 2,000 characters.");
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var changed = await db.LabOrders.Where(o => o.Id == id && o.CollectedAt != null && o.CompletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Result, result.Trim())
                .SetProperty(o => o.CompletedAt, DateTime.UtcNow).SetProperty(o => o.CompletedBy, userId));
        return Feedback(changed == 1 ? "Result finalized." : "Record collection first. A finalized result is preserved.");
    }

    public async Task<IActionResult> Report(long id) =>
        await Worklist.SingleOrDefaultAsync(o => o.Id == id && o.CompletedAt != null) is { } order ? View(order) : NotFound();

    private IActionResult Feedback(string message)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(Index));
    }
}
