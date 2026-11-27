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

[Authorize(Roles = HospitalRoles.Pharmacist)]
public class PharmacyController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index() => View(new PharmacyPage(
        await db.Medicines.AsNoTracking().Include(m => m.Batches).OrderBy(m => m.Name).ToListAsync(),
        await db.Prescriptions.AsNoTracking().Include(p => p.Medicine).Include(p => p.Dispense)
            .Include(p => p.MedicalVisit).ThenInclude(v => v.Appointment).ThenInclude(a => a.Patient)
            .OrderBy(p => p.Dispense != null).ThenByDescending(p => p.Id).ToListAsync()));

    [HttpPost]
    public async Task<IActionResult> SaveMedicine(long? id, string? name, int reorderLevel)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || reorderLevel < 0)
            return Feedback("Enter a medicine name and a nonnegative reorder level.");
        var medicine = id is null ? new Medicine() : await db.Medicines.FindAsync(id);
        if (medicine is null) return NotFound();
        medicine.Name = name.Trim();
        medicine.ReorderLevel = reorderLevel;
        if (id is null) db.Medicines.Add(medicine);
        return await Save("Medicine saved.", "A medicine with this name already exists.");
    }

    [HttpPost]
    public async Task<IActionResult> AddBatch(long medicineId, string? batchNumber, DateOnly expiryDate,
        int quantityOnHand, decimal sellingPrice)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(batchNumber) || batchNumber.Trim().Length > 60
            || expiryDate.Year < 2000 || quantityOnHand <= 0 || !HospitalTime.ValidMoney(sellingPrice))
            return Feedback("Enter a batch number, expiry date, positive stock quantity and valid LKR unit price.");
        if (!await db.Medicines.AnyAsync(m => m.Id == medicineId)) return NotFound();
        var batch = new MedicineBatch
        {
            MedicineId = medicineId, BatchNumber = batchNumber.Trim(), ExpiryDate = expiryDate,
            QuantityOnHand = quantityOnHand, SellingPrice = sellingPrice
        };
        db.MedicineBatches.Add(batch);
        db.StockMovements.Add(Movement(batch, quantityOnHand, quantityOnHand, "Received", Guid.NewGuid()));
        return await Save("Stock batch received.", "That batch number is already registered for this medicine.");
    }

    [HttpPost]
    public async Task<IActionResult> Dispense(long id, long batchId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Lock the prescription first for idempotency, then make an atomic conditional stock deduction.
        var prescription = (await db.Prescriptions.FromSql($"""SELECT * FROM "Prescriptions" WHERE "Id" = {id} FOR UPDATE""")
            .AsNoTracking().ToListAsync()).SingleOrDefault();
        if (prescription is null) return NotFound();
        if (await db.Dispenses.AnyAsync(d => d.PrescriptionId == id)) return Feedback("This prescription was already dispensed.");
        var today = HospitalTime.Today;
        var changed = await db.MedicineBatches.Where(b => b.Id == batchId && b.MedicineId == prescription.MedicineId
            && b.ExpiryDate >= today && b.QuantityOnHand >= prescription.Quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.QuantityOnHand, b => b.QuantityOnHand - prescription.Quantity));
        if (changed == 0) return Feedback("Select an unexpired batch for this medicine with enough stock.");
        var stock = await db.MedicineBatches.AsNoTracking().SingleAsync(b => b.Id == batchId);
        db.Dispenses.Add(new Dispense
        {
            PrescriptionId = id, MedicineBatchId = batchId, Quantity = prescription.Quantity,
            UnitPrice = stock.SellingPrice, DispensedAt = DateTime.UtcNow, PharmacistUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!
        });
        db.StockMovements.Add(new StockMovement
        {
            MedicineBatchId = batchId, Change = -prescription.Quantity, Balance = stock.QuantityOnHand,
            Reason = "Dispensed", ActorUserId = Actor, OccurredAt = DateTime.UtcNow, RequestId = Guid.NewGuid()
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Feedback("Prescription dispensed.");
    }

    public async Task<IActionResult> StockHistory(long id)
    {
        var batch = await db.MedicineBatches.AsNoTracking().Include(b => b.Medicine).SingleOrDefaultAsync(b => b.Id == id);
        if (batch is null) return NotFound();
        ViewData["Batch"] = batch;
        return View(await db.StockMovements.AsNoTracking().Where(m => m.MedicineBatchId == id)
            .OrderByDescending(m => m.Id).Take(100).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> AdjustStock(long id, int change, string? reason, Guid requestId)
    {
        if (!ModelState.IsValid || change == 0 || requestId == Guid.Empty ||
            string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 160)
            return StockFeedback(id, "Enter a nonzero stock change and a reason up to 160 characters.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        var batch = (await db.MedicineBatches.FromSql($"""SELECT * FROM "MedicineBatches" WHERE "Id" = {id} FOR UPDATE""")
            .ToListAsync()).SingleOrDefault();
        if (batch is null) return NotFound();
        if (await db.StockMovements.AnyAsync(m => m.MedicineBatchId == id && m.RequestId == requestId))
            return StockFeedback(id, "This stock adjustment was already recorded.");
        var balance = (long)batch.QuantityOnHand + change;
        if (balance < 0 || balance > int.MaxValue)
            return StockFeedback(id, "The adjustment would put the stock count outside its allowed range.");
        batch.QuantityOnHand = (int)balance;
        db.StockMovements.Add(Movement(batch, change, (int)balance, reason.Trim(), requestId));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return StockFeedback(id, "Stock adjustment recorded.");
    }

    private IActionResult StockFeedback(long id, string message)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(StockHistory), new { id });
    }

    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private StockMovement Movement(MedicineBatch batch, int change, int balance, string reason, Guid requestId) =>
        new() { MedicineBatch = batch, Change = change, Balance = balance, Reason = reason,
            ActorUserId = Actor, OccurredAt = DateTime.UtcNow, RequestId = requestId };

    private async Task<IActionResult> Save(string success, string conflict)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Feedback(conflict); }
        return Feedback(success);
    }

    private IActionResult Feedback(string message)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(Index));
    }
}


