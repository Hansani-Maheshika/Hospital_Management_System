using System.Security.Claims;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Controllers;

public record DocumentDetails(long Id, string FileName, DateTime UploadedAt);
public record PatientDocumentsPage(long PatientId, string Name, string Number, List<DocumentDetails> Documents);

[Authorize(Roles = HospitalRoles.Receptionist + "," + HospitalRoles.Doctor)]
public class DocumentsController(ApplicationDbContext db) : Controller
{
    private const int FileLimit = 5 * 1024 * 1024;

    private IQueryable<Patient> AccessiblePatients()
    {
        if (User.IsInRole(HospitalRoles.Receptionist)) return db.Patients;
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return db.Patients.Where(p => db.Appointments.Any(a => a.PatientId == p.Id && a.Doctor.UserId == userId
                && a.Status != AppointmentStatus.Cancelled)
            || db.Admissions.Any(a => a.PatientId == p.Id && a.Doctor.UserId == userId));
    }

    public async Task<IActionResult> Index(long id)
    {
        var patient = await AccessiblePatients().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id);
        if (patient is null) return NotFound();
        var documents = await db.PatientDocuments.Where(d => d.PatientId == id).OrderByDescending(d => d.Id)
            .Select(d => new DocumentDetails(d.Id, d.FileName, d.UploadedAt)).ToListAsync();
        return View(new PatientDocumentsPage(id, patient.FullName, patient.PatientNumber, documents));
    }

    [HttpPost, Authorize(Roles = HospitalRoles.Receptionist)]
    [RequestSizeLimit(FileLimit + 65536)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileLimit)]
    public async Task<IActionResult> Upload(long id, IFormFile? upload)
    {
        if (!await AccessiblePatients().AnyAsync(p => p.Id == id)) return NotFound();
        if (upload is null || upload.Length < 5 || upload.Length > FileLimit)
            return Feedback("Choose a PDF file of up to 5 MB.", id);
        var extension = Path.GetExtension(upload.FileName);
        if (!string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase))
            return Feedback("Only PDF files can be uploaded.", id);
        using var content = new MemoryStream();
        await upload.CopyToAsync(content);
        var bytes = content.ToArray();
        if (!bytes.AsSpan().StartsWith("%PDF-"u8))
            return Feedback("The selected file does not have a PDF header.", id);

        var fileName = Path.GetFileName(upload.FileName.Replace('\\', '/'));
        var safeStem = string.Concat(Path.GetFileNameWithoutExtension(fileName).Where(c => char.IsLetterOrDigit(c)
            || c is ' ' or '-' or '_').Take(140)).Trim();
        db.PatientDocuments.Add(new PatientDocument
        {
            PatientId = id, FileName = (safeStem.Length == 0 ? "document" : safeStem) + ".pdf",
            Content = bytes, UploadedAt = DateTime.UtcNow, UploadedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!
        });
        await db.SaveChangesAsync();
        return Feedback("Document uploaded.", id);
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Download(long id)
    {
        var patients = AccessiblePatients();
        var file = await db.PatientDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id
            && patients.Any(p => p.Id == d.PatientId));
        return file is null ? NotFound() : File(file.Content, "application/octet-stream", file.FileName);
    }

    private IActionResult Feedback(string message, long id)
    {
        TempData["Feedback"] = message;
        return RedirectToAction(nameof(Index), new { id });
    }
}

