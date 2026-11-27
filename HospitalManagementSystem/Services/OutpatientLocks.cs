using HospitalManagementSystem.Data;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Services;

public static class OutpatientLocks
{
    // All schedule/appointment writers acquire the doctor lock before reading mutable state.
    public static async Task<bool> DoctorAsync(ApplicationDbContext db, long id) =>
        (await db.Doctors.FromSql($"""SELECT * FROM "Doctors" WHERE "Id" = {id} FOR UPDATE""")
            .AsNoTracking().ToListAsync()).Count == 1;

    public static async Task<bool> VisitAsync(ApplicationDbContext db, long id) =>
        (await db.MedicalVisits.FromSql($"""SELECT * FROM "MedicalVisits" WHERE "Id" = {id} FOR UPDATE""")
            .AsNoTracking().ToListAsync()).Count == 1;
}
