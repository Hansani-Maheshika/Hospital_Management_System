using System.Globalization;
using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Services;

public static class WorklistAlerts
{
    public static async Task<HashSet<string>> UnseenAsync(HttpContext context, ApplicationDbContext db, string? opened)
    {
        var unseen = new HashSet<string>();
        var user = context.User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return unseen;

        if (user.IsInRole(HospitalRoles.Doctor))
        {
            await Observe("Appointments", db.Appointments.Where(a =>
                a.Status == AppointmentStatus.Booked && a.Doctor.UserId == userId).Select(a => (long?)a.Id));
        }

        var doctor = user.IsInRole(HospitalRoles.Doctor);
        var nurse = user.IsInRole(HospitalRoles.Nurse);
        if (doctor || nurse)
        {
            await Observe("Admissions", db.Admissions.Where(a => a.DischargedAt == null &&
                ((doctor && a.Doctor.UserId == userId) || (nurse && a.NurseUserId == userId))).Select(a => (long?)a.Id));
        }

        return unseen;

        async Task Observe(string section, IQueryable<long?> items)
        {
            var latest = await items.MaxAsync(context.RequestAborted) ?? 0;
            var key = $"hms.seen.{userId}.{section}";
            long.TryParse(context.Request.Cookies[key], NumberStyles.None, CultureInfo.InvariantCulture, out var seen);
            if (latest <= seen) return;
            if (section == opened)
                context.Response.Cookies.Append(key, latest.ToString(CultureInfo.InvariantCulture), new CookieOptions
                {
                    HttpOnly = true,
                    Secure = context.Request.IsHttps,
                    SameSite = SameSiteMode.Lax,
                    MaxAge = TimeSpan.FromDays(365),
                    Path = "/"
                });
            else
                unseen.Add(section);
        }
    }
}
