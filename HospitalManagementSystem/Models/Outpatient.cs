using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Models;

public class Patient
{
    public long Id { get; set; }
    [StringLength(40)] public string PatientNumber { get; set; } = "";
    [Required, StringLength(120)] public string FullName { get; set; } = "";
    public DateOnly? DateOfBirth { get; set; }
    [StringLength(40)] public string? Sex { get; set; }
    [StringLength(40)] public string? Phone { get; set; }
    [StringLength(250)] public string? Address { get; set; }
    [StringLength(120)] public string? EmergencyContact { get; set; }
}
public class Department
{
    public long Id { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = "";
}
public class DoctorProfile
{
    public long Id { get; set; }
    [Required] public string UserId { get; set; } = "";
    public ApplicationUser User { get; set; } = null!;
    [Required, StringLength(120)] public string Name { get; set; } = "";
    [Required, StringLength(60)] public string RegistrationNumber { get; set; } = "";
    public long DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    [Precision(12, 2)] public decimal ConsultationPrice { get; set; }
}
public class DoctorSchedule
{
    public long Id { get; set; }
    public long DoctorId { get; set; }
    public DoctorProfile Doctor { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int SlotMinutes { get; set; }
}
public enum AppointmentStatus { Booked, Completed, Cancelled, NoShow }
public class Appointment
{
    public long Id { get; set; }
    public long PatientId { get; set; }
    public Patient Patient { get; set; } = null!;
    public long DoctorId { get; set; }
    public DoctorProfile Doctor { get; set; } = null!;
    public long ScheduleId { get; set; }
    public DoctorSchedule Schedule { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public AppointmentStatus Status { get; set; }
}
public class MedicalVisit
{
    public long Id { get; set; }
    public long AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;
    public string ClinicianUserId { get; set; } = "";
    public ApplicationUser ClinicianUser { get; set; } = null!;
    public DateTime EncounterAt { get; set; }
    [Required, StringLength(500)] public string Diagnosis { get; set; } = "";
    [Required, StringLength(4000)] public string TreatmentNotes { get; set; } = "";
    [Precision(12, 2)] public decimal ConsultationPrice { get; set; }
    public List<LabOrder> LabOrders { get; set; } = [];
    public List<Prescription> Prescriptions { get; set; } = [];
}
public class LaboratoryTest
{
    public long Id { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = "";
    [Precision(12, 2)] public decimal Price { get; set; }
}
public class LabOrder
{
    public long Id { get; set; }
    public long MedicalVisitId { get; set; }
    public MedicalVisit MedicalVisit { get; set; } = null!;
    public long LaboratoryTestId { get; set; }
    public LaboratoryTest LaboratoryTest { get; set; } = null!;
    [Precision(12, 2)] public decimal Price { get; set; }
    public DateTime? CollectedAt { get; set; }
    public string? CollectedBy { get; set; }
    [StringLength(2000)] public string? Result { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? CompletedBy { get; set; }
}
public class Medicine
{
    public long Id { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = "";
    public int ReorderLevel { get; set; }
    public List<MedicineBatch> Batches { get; set; } = [];
}
public class MedicineBatch
{
    public long Id { get; set; }
    public long MedicineId { get; set; }
    public Medicine Medicine { get; set; } = null!;
    [Required, StringLength(60)] public string BatchNumber { get; set; } = "";
    public DateOnly ExpiryDate { get; set; }
    public int QuantityOnHand { get; set; }
    [Precision(12, 2)] public decimal SellingPrice { get; set; }
}
public class Prescription
{
    public long Id { get; set; }
    public long MedicalVisitId { get; set; }
    public MedicalVisit MedicalVisit { get; set; } = null!;
    public long MedicineId { get; set; }
    public Medicine Medicine { get; set; } = null!;
    [Required, StringLength(500)] public string Directions { get; set; } = "";
    public int Quantity { get; set; }
    public Dispense? Dispense { get; set; }
}
public class Dispense
{
    public long Id { get; set; }
    public long PrescriptionId { get; set; }
    public Prescription Prescription { get; set; } = null!;
    public long MedicineBatchId { get; set; }
    public MedicineBatch MedicineBatch { get; set; } = null!;
    public DateTime DispensedAt { get; set; }
    public string PharmacistUserId { get; set; } = "";
    public int Quantity { get; set; }
    [Precision(12, 2)] public decimal UnitPrice { get; set; }
}
public class Invoice
{
    public long Id { get; set; }
    public long? MedicalVisitId { get; set; }
    public MedicalVisit? MedicalVisit { get; set; }
    public long? AdmissionId { get; set; }
    public Admission? Admission { get; set; }
    public Patient Patient => MedicalVisit?.Appointment.Patient ?? Admission!.Patient;
    public DateTime IssuedAt { get; set; }
    public List<InvoiceLine> Lines { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
    public decimal Balance => Lines.Sum(line => line.Total) - Payments.Sum(payment => payment.Amount);
}
public class InvoiceLine
{
    public long Id { get; set; }
    public long InvoiceId { get; set; }
    public long? ConsultationId { get; set; }
    public MedicalVisit? Consultation { get; set; }
    public long? LabOrderId { get; set; }
    public LabOrder? LabOrder { get; set; }
    public long? AdmissionId { get; set; }
    public Admission? Admission { get; set; }
    public long? DispenseId { get; set; }
    public Dispense? Dispense { get; set; }
    [Required, StringLength(160)] public string Description { get; set; } = "";
    public int Quantity { get; set; }
    [Precision(12, 2)] public decimal UnitPrice { get; set; }
    public decimal Total => Quantity * UnitPrice;
}
public class Payment
{
    public long Id { get; set; }
    public long InvoiceId { get; set; }
    public Invoice Invoice { get; set; } = null!;
    public Guid RequestId { get; set; }
    [Precision(12, 2)] public decimal Amount { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string AccountantUserId { get; set; } = "";
}



public class StockMovement
{
    public long Id { get; set; }
    public long MedicineBatchId { get; set; }
    public MedicineBatch MedicineBatch { get; set; } = null!;
    public int Change { get; set; }
    public int Balance { get; set; }
    [Required, StringLength(160)] public string Reason { get; set; } = "";
    public string ActorUserId { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public Guid RequestId { get; set; }
}
