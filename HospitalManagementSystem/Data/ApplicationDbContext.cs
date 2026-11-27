using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Data;

public class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<DoctorProfile> Doctors => Set<DoctorProfile>();
    public DbSet<DoctorSchedule> DoctorSchedules => Set<DoctorSchedule>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<MedicalVisit> MedicalVisits => Set<MedicalVisit>();
    public DbSet<LaboratoryTest> LaboratoryTests => Set<LaboratoryTest>();
    public DbSet<LabOrder> LabOrders => Set<LabOrder>();
    public DbSet<Medicine> Medicines => Set<Medicine>();
    public DbSet<MedicineBatch> MedicineBatches => Set<MedicineBatch>();
    public DbSet<Prescription> Prescriptions => Set<Prescription>();
    public DbSet<Dispense> Dispenses => Set<Dispense>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<AttendanceEntry> Attendance => Set<AttendanceEntry>();
    public DbSet<EmployeeLeave> LeaveEntries => Set<EmployeeLeave>();
    public DbSet<Admission> Admissions => Set<Admission>();
    public DbSet<PatientDocument> PatientDocuments => Set<PatientDocument>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<StockMovement>().HasIndex(x => new { x.MedicineBatchId, x.RequestId }).IsUnique();
        builder.Entity<Employee>().HasIndex(e => e.EmployeeNumber).IsUnique();
        builder.Entity<AttendanceEntry>().HasIndex(e => new { e.EmployeeId, e.WorkDate }).IsUnique();
        builder.Entity<EmployeeLeave>().HasIndex(e => new { e.EmployeeId, e.Starts, e.Ends });
        builder.Entity<Admission>().HasIndex(a => a.PatientId).IsUnique().HasFilter("\"DischargedAt\" IS NULL");
        builder.Entity<Admission>().HasIndex(a => new { a.Ward, a.Bed }).IsUnique().HasFilter("\"DischargedAt\" IS NULL");
        builder.Entity<Admission>().HasOne(a => a.NurseUser).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PatientDocument>().HasOne(d => d.Patient).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AuditEvent>().HasIndex(e => e.OccurredAt);
        builder.Entity<Invoice>().Ignore(i => i.Patient);
        builder.Entity<Invoice>().HasIndex(i => i.AdmissionId).IsUnique();
        builder.Entity<Invoice>().ToTable(table => table.HasCheckConstraint("CK_Invoices_Source",
            """num_nonnulls("MedicalVisitId", "AdmissionId") = 1"""));
        builder.Entity<InvoiceLine>().HasIndex(i => i.AdmissionId).IsUnique();
        builder.Entity<Patient>().HasIndex(x => x.PatientNumber).IsUnique();
        builder.Entity<Patient>().HasIndex(x => x.FullName);
        builder.Entity<Department>().HasIndex(x => x.Name).IsUnique();
        builder.Entity<DoctorProfile>().HasIndex(x => x.UserId).IsUnique();
        builder.Entity<DoctorProfile>().HasIndex(x => x.RegistrationNumber).IsUnique();
        builder.Entity<DoctorProfile>().HasOne(x => x.User).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<MedicalVisit>().HasOne(x => x.ClinicianUser).WithMany().OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Appointment>().HasIndex(x => new { x.DoctorId, x.StartsAt, x.EndsAt });
        builder.Entity<Appointment>().HasIndex(x => x.StartsAt);
        builder.Entity<Appointment>().Property(x => x.Status).HasConversion<string>();
        builder.Entity<MedicalVisit>().HasIndex(x => x.AppointmentId).IsUnique();
        builder.Entity<LaboratoryTest>().HasIndex(x => x.Name).IsUnique();
        builder.Entity<Medicine>().HasIndex(x => x.Name).IsUnique();
        builder.Entity<MedicineBatch>().HasIndex(x => new { x.MedicineId, x.BatchNumber }).IsUnique();
        builder.Entity<MedicineBatch>().ToTable(table => table.HasCheckConstraint(
            "CK_MedicineBatches_Stock", "\"QuantityOnHand\" >= 0"));
        builder.Entity<Prescription>().HasOne(x => x.Dispense).WithOne(x => x.Prescription)
            .HasForeignKey<Dispense>(x => x.PrescriptionId);
        builder.Entity<Invoice>().HasIndex(x => x.MedicalVisitId).IsUnique();
        builder.Entity<InvoiceLine>().HasIndex(x => x.ConsultationId).IsUnique();
        builder.Entity<InvoiceLine>().HasIndex(x => x.LabOrderId).IsUnique();
        builder.Entity<InvoiceLine>().HasIndex(x => x.DispenseId).IsUnique();
        builder.Entity<InvoiceLine>().ToTable(table => table.HasCheckConstraint("CK_InvoiceLines_Source",
            """num_nonnulls("ConsultationId", "LabOrderId", "DispenseId", "AdmissionId") = 1"""));
        builder.Entity<Payment>().HasIndex(x => new { x.InvoiceId, x.RequestId }).IsUnique();
    }
}



