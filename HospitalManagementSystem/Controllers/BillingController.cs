using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using HospitalManagementSystem.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

[Authorize(Roles = HospitalRoles.Accountant)]
public class BillingController(ApplicationDbContext db) : Controller
{
    private IQueryable<Invoice> Invoices => db.Invoices.AsSplitQuery()
        .Include(i => i.MedicalVisit).ThenInclude(v => v!.Appointment).ThenInclude(a => a.Patient)
        .Include(i => i.Admission).ThenInclude(a => a!.Patient)
        .Include(i => i.Lines).Include(i => i.Payments);

    public async Task<IActionResult> Index() => View(new BillingPage(
        await db.MedicalVisits.AsNoTracking().Include(v => v.Appointment).ThenInclude(a => a.Patient)
            .Where(v => !db.Invoices.Any(i => i.MedicalVisitId == v.Id)
                && !v.LabOrders.Any(o => o.CompletedAt == null) && !v.Prescriptions.Any(p => p.Dispense == null))
            .OrderByDescending(v => v.Id).ToListAsync(),
        await Invoices.AsNoTracking().OrderByDescending(i => i.Id).ToListAsync(),
        await db.Admissions.AsNoTracking().Include(a => a.Patient)
            .Where(a => a.DischargedAt != null && !db.Invoices.Any(i => i.AdmissionId == a.Id))
            .OrderByDescending(a => a.DischargedAt).ToListAsync()));

    [HttpPost]
    public async Task<IActionResult> Generate(long id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await OutpatientLocks.VisitAsync(db, id)) return NotFound();
        var existing = await db.Invoices.Where(i => i.MedicalVisitId == id).Select(i => (long?)i.Id).SingleOrDefaultAsync();
        if (existing is not null) return RedirectToAction(nameof(Invoice), new { id = existing });
        var visit = await db.MedicalVisits.AsSplitQuery().Include(v => v.LabOrders).ThenInclude(o => o.LaboratoryTest)
            .Include(v => v.Prescriptions).ThenInclude(p => p.Dispense)
            .Include(v => v.Prescriptions).ThenInclude(p => p.Medicine).SingleAsync(v => v.Id == id);
        if (visit.LabOrders.Any(o => o.CompletedAt is null) || visit.Prescriptions.Any(p => p.Dispense is null))
        {
            TempData["Feedback"] = "Complete the lab and pharmacy work before issuing this invoice.";
            return RedirectToAction(nameof(Index));
        }
        var invoice = new Invoice { MedicalVisitId = id, IssuedAt = DateTime.UtcNow };
        invoice.Lines.Add(new InvoiceLine { ConsultationId = id, Description = "Consultation", Quantity = 1, UnitPrice = visit.ConsultationPrice });
        foreach (var order in visit.LabOrders)
            invoice.Lines.Add(new InvoiceLine
            { LabOrderId = order.Id, Description = $"Laboratory - {order.LaboratoryTest.Name}", Quantity = 1, UnitPrice = order.Price });
        foreach (var prescription in visit.Prescriptions)
        {
            var dispense = prescription.Dispense!;
            invoice.Lines.Add(new InvoiceLine
            { DispenseId = dispense.Id, Description = $"Pharmacy - {prescription.Medicine.Name}", Quantity = dispense.Quantity, UnitPrice = dispense.UnitPrice });
        }
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Invoice), new { id = invoice.Id });
    }

    [HttpPost]
    public async Task<IActionResult> GenerateAdmission(long id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var admission = (await db.Admissions.FromSql($"""SELECT * FROM "Admissions" WHERE "Id" = {id} FOR UPDATE""")
            .AsNoTracking().ToListAsync()).SingleOrDefault();
        if (admission is null) return NotFound();
        var existing = await db.Invoices.Where(i => i.AdmissionId == id).Select(i => (long?)i.Id).SingleOrDefaultAsync();
        if (existing is not null) return RedirectToAction(nameof(Invoice), new { id = existing });
        if (admission.DischargedAt is not { } discharged)
        {
            TempData["Feedback"] = "Discharge the patient before issuing admission charges.";
            return RedirectToAction(nameof(Index));
        }
        var days = Math.Max(1, (int)Math.Ceiling((discharged - admission.AdmittedAt).TotalDays));
        var invoice = new Invoice { AdmissionId = id, IssuedAt = DateTime.UtcNow };
        invoice.Lines.Add(new InvoiceLine
        {
            AdmissionId = id, Description = "Admission stay", Quantity = days, UnitPrice = admission.DailyRate
        });
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Invoice), new { id = invoice.Id });
    }

    public async Task<IActionResult> Invoice(long id) =>
        await Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id) is { } invoice ? View(invoice) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Pay(long id, Guid requestId, decimal amount)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var locked = await db.Invoices.FromSql($"""SELECT * FROM "Invoices" WHERE "Id" = {id} FOR UPDATE""")
            .AsNoTracking().ToListAsync();
        if (locked.Count == 0) return NotFound();
        var existing = await db.Payments.Where(p => p.InvoiceId == id && p.RequestId == requestId)
            .Select(p => new { p.Id, p.Amount }).SingleOrDefaultAsync();
        if (existing is not null)
        {
            if (ModelState.IsValid && existing.Amount == amount)
                return RedirectToAction(nameof(Receipt), new { id = existing.Id });
            TempData["Feedback"] = "This payment was already recorded with a different amount. Review the invoice before recording another payment.";
            return RedirectToAction(nameof(Invoice), new { id });
        }
        var invoice = await Invoices.SingleAsync(i => i.Id == id);
        if (!ModelState.IsValid || requestId == Guid.Empty || !HospitalTime.ValidMoney(amount) || amount <= 0 || amount > invoice.Balance)
        {
            TempData["Feedback"] = "Enter a positive LKR payment, with up to two decimal places, within the outstanding balance.";
            return RedirectToAction(nameof(Invoice), new { id });
        }
        var payment = new Payment
        {
            InvoiceId = id, RequestId = requestId, Amount = amount, ReceivedAt = DateTime.UtcNow,
            AccountantUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Receipt), new { id = payment.Id });
    }

    public async Task<IActionResult> Receipt(long id) =>
        await db.Payments.AsNoTracking().Include(p => p.Invoice).ThenInclude(i => i.MedicalVisit)
            .ThenInclude(v => v!.Appointment).ThenInclude(a => a.Patient)
            .Include(p => p.Invoice).ThenInclude(i => i.Admission).ThenInclude(a => a!.Patient)
            .SingleOrDefaultAsync(p => p.Id == id) is { } payment ? View(payment) : NotFound();
}


