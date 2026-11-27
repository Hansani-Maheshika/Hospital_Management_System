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

[Authorize]
public class DashboardController(UserManager<ApplicationUser> users, ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var roles = await users.GetRolesAsync(user);
        var today = HospitalTime.Today;
        var starts = HospitalTime.Utc(today.ToDateTime(TimeOnly.MinValue));
        var ends = starts.AddDays(1);
        var admin = User.IsInRole(HospitalRoles.Administrator);
        var reception = User.IsInRole(HospitalRoles.Receptionist);
        var doctor = User.IsInRole(HospitalRoles.Doctor);
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var cards = new List<DashboardSummary>();
        if (admin || reception)
            cards.Add(new("Total patients", (await db.Patients.CountAsync()).ToString()));
        if (admin || reception || doctor)
        {
            var appointments = db.Appointments.Where(a => a.StartsAt >= starts && a.StartsAt < ends
                && a.Status != AppointmentStatus.Cancelled);
            if (!admin && !reception) appointments = appointments.Where(a => a.Doctor.UserId == userId);
            cards.Add(new("Today's appointments", (await appointments.CountAsync()).ToString()));
        }
        if (admin || User.IsInRole(HospitalRoles.Accountant))
            cards.Add(new("Revenue · payments received today", $"LKR {await db.Payments.Where(p => p.ReceivedAt >= starts && p.ReceivedAt < ends).SumAsync(p => p.Amount):N2}"));
        if (admin || doctor || User.IsInRole(HospitalRoles.LaboratoryStaff))
        {
            var requests = db.LabOrders.Where(o => o.CompletedAt == null);
            if (!admin && !User.IsInRole(HospitalRoles.LaboratoryStaff))
                requests = requests.Where(o => o.MedicalVisit.ClinicianUserId == userId
                    && o.MedicalVisit.Appointment.Doctor.UserId == userId);
            cards.Add(new("Pending laboratory requests", (await requests.CountAsync()).ToString()));
        }
        PharmacyAlertSummary? pharmacyAlerts = null;
        if (admin || User.IsInRole(HospitalRoles.Pharmacist))
        {
            var cutoff = today.AddDays(30);
            var low = await db.Medicines.CountAsync(m => m.Batches.Where(b => b.ExpiryDate >= today).Sum(b => (long)b.QuantityOnHand) <= m.ReorderLevel);
            var expiry = await db.MedicineBatches.CountAsync(b => b.QuantityOnHand > 0 && b.ExpiryDate <= cutoff);
            pharmacyAlerts = new(low, expiry);
        }

        return View(new DashboardRoleViewModel
        {
            UserName = user.UserName ?? string.Empty,
            Roles = roles.OrderBy(role => role, StringComparer.Ordinal).ToArray(),
            Summaries = cards,
            PharmacyAlerts = pharmacyAlerts
        });
    }
}
