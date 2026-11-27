using HospitalManagementSystem.Data;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Administrator)]
public class AuditController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(long? before)
    {
        var query = db.AuditEvents.AsNoTracking();
        if (before is { } id) query = query.Where(e => e.Id < id);
        return View(await query.OrderByDescending(e => e.Id).Take(50).ToListAsync());
    }
}
