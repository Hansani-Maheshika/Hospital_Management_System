using System.ComponentModel.DataAnnotations;
using HospitalManagementSystem.Models;

namespace HospitalManagementSystem.ViewModels;

public class PatientInput
{
    [Required, StringLength(120)] public string FullName { get; set; } = "";
    public DateOnly? DateOfBirth { get; set; }
    [StringLength(40)] public string? Sex { get; set; }
    [StringLength(40)] public string? Phone { get; set; }
    [StringLength(250)] public string? Address { get; set; }
    [StringLength(120)] public string? EmergencyContact { get; set; }

    public void Apply(Patient patient)
    {
        patient.FullName = FullName.Trim();
        patient.DateOfBirth = DateOfBirth;
        patient.Sex = Sex;
        patient.Phone = Phone;
        patient.Address = Address;
        patient.EmergencyContact = EmergencyContact;
    }
}

public record PatientList(List<Patient> Patients, string? Search, int Page, bool HasNext);
public record DoctorSetup(List<Department> Departments, List<DoctorProfile> Doctors,
    List<DoctorSchedule> Schedules, List<ApplicationUser> Logins);
public record AppointmentDay(DateOnly Day, long? DoctorId, List<DoctorProfile> Doctors,
    List<Appointment> Appointments, List<DoctorSchedule> Schedules, Patient? Patient, Appointment? Editing);
public class DoctorInput
{
    [Required] public string UserId { get; set; } = "";
    [Required, StringLength(120)] public string Name { get; set; } = "";
    [Required, StringLength(60)] public string RegistrationNumber { get; set; } = "";
    public long DepartmentId { get; set; }
    public decimal ConsultationPrice { get; set; }
}
public class ConsultationInput
{
    [Required, StringLength(500)] public string Diagnosis { get; set; } = "";
    [Required, StringLength(4000)] public string TreatmentNotes { get; set; } = "";
    public long? MedicineId { get; set; }
    [StringLength(500)] public string? Directions { get; set; }
    [Range(1, 10000)] public int? Quantity { get; set; }
    public long? LaboratoryTestId { get; set; }
}
public record ConsultationPage(Appointment Appointment, ConsultationInput Input,
    List<Medicine> Medicines, List<LaboratoryTest> Tests);
public record ClinicalHistory(Patient Patient, List<MedicalVisit> Visits, List<Admission> Admissions);
public record LaboratoryPage(List<LaboratoryTest> Tests, List<LabOrder> Orders);
public record PharmacyPage(List<Medicine> Medicines, List<Prescription> Prescriptions);
public record BillingPage(List<MedicalVisit> Ready, List<Invoice> Invoices, List<Admission> Admissions);


public record AppointmentCalendar(DateOnly Month, long? DoctorId, long? PatientId, long? EditId,
    List<DoctorProfile> Doctors, Dictionary<DateOnly, int> Counts);
