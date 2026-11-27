using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

if (args.Contains("--demo-accounts"))
{
    await DemoAccountVerification.RunAsync();
    return;
}

// Deliberately fixed isolated fixture target. User Secrets never configure this DbContext.
var target = new NpgsqlConnectionStringBuilder
{
    Host = "127.0.0.1", Port = 55439, Database = "hms_outpatient_verification",
    Username = "hms_staff_test_app", Timeout = 5, CommandTimeout = 15
};
var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
var run = Guid.NewGuid().ToString("N")[..8];
var services = new ServiceCollection();
services.AddLogging();
services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(target.ConnectionString));
services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
services.AddScoped<IdentityRoleSetup>();
await using var provider = services.BuildServiceProvider();
var checks = 0;
using (var scope = provider.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await using var connection = new NpgsqlConnection(target.ConnectionString);
    await connection.OpenAsync();
    await using var guard = new NpgsqlCommand("SELECT current_database(), current_user", connection);
    await using var reader = await guard.ExecuteReaderAsync();
    Check(await reader.ReadAsync() && reader.GetString(0) == target.Database && reader.GetString(1) == target.Username,
        "Authenticated the isolated fixture database");
    await reader.DisposeAsync();
    await db.Database.MigrateAsync();
    Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "All migrations applied to the isolated fixture");
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    if (!await roles.RoleExistsAsync(HospitalRoles.Administrator))
        Check((await roles.CreateAsync(new IdentityRole(HospitalRoles.Administrator))).Succeeded, "Administrator role created");
    Check(await scope.ServiceProvider.GetRequiredService<IdentityRoleSetup>().EnsureStaffRolesAsync(), "Staff roles available");
    var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var administrator = new ApplicationUser { UserName = "visit_admin_" + run };
    Check((await users.CreateAsync(administrator, password)).Succeeded, "Fictional administrator created");
    Check((await users.AddToRoleAsync(administrator, HospitalRoles.Administrator)).Succeeded, "Administrator authorized");
}

await using var app = await LiveApplication.StartAsync(target.ConnectionString);
using var anonymous = app.CreateClient();
var frontPage = await anonymous.GetStringAsync("/");
Check(frontPage.Contains("Hospital staff portal") && frontPage.Contains("Staff login")
    && !frontPage.Contains("Development setup"), "Public home leads to staff login and hides setup links");
Check((await anonymous.GetStringAsync("/Account/Login")).Contains("autocomplete=\"current-password\""),
    "Staff login renders the correct password autocomplete hint");
using var secured = await anonymous.GetAsync("/Appointments");
Check(RedirectPath(secured) == "/Account/Login", "Anonymous visits are challenged by the real application");
using var admin = await Login("visit_admin_" + run);
using var reception = await Staff("reception", HospitalRoles.Receptionist);
using var doctor = await Staff("doctor", HospitalRoles.Doctor);
using var otherDoctor = await Staff("other", HospitalRoles.Doctor);
using var lab = await Staff("lab", HospitalRoles.LaboratoryStaff);
using var pharmacy = await Staff("pharmacy", HospitalRoles.Pharmacist);
using var accountant = await Staff("accountant", HospitalRoles.Accountant);
using var nurse = await Staff("nurse", HospitalRoles.Nurse);
Check(RedirectPath(await reception.GetAsync("/Admin")) == "/Account/AccessDenied", "Receptionist is denied Admin");
Check(RedirectPath(await nurse.GetAsync("/Patients")) == "/Account/AccessDenied", "Unassigned nurse is denied patient registration access");
const string logoutFormPattern = """<form\b(?=[^>]*\baction="/Account/Logout")(?=[^>]*\bmethod="post")[^>]*>.*?name="__RequestVerificationToken".*?</form>""";
foreach (var staffClient in new[] { admin, reception, doctor, nurse, lab, pharmacy, accountant })
{
    var dashboardHtml = await staffClient.GetStringAsync("/Dashboard");
    Check(Regex.Matches(dashboardHtml, logoutFormPattern, RegexOptions.Singleline).Count == 1
        && dashboardHtml.Contains("logout-button") && dashboardHtml.Contains("aria-controls=\"staff-menu\""),
        "Role dashboard renders one visible POST logout with antiforgery and the responsive menu");
}
Check(!(await anonymous.GetStringAsync("/Account/Login")).Contains("logout-button"), "Signed-out login page omits Logout");
using (var unverifiedLogout = await reception.PostAsync("/Account/Logout", new FormUrlEncodedContent([])))
    Check(unverifiedLogout.StatusCode == HttpStatusCode.BadRequest, "Logout rejects a POST without an antiforgery token");
var receptionDashboard = await reception.GetStringAsync("/Dashboard");
Check(!receptionDashboard.Contains("Quick actions") && receptionDashboard.Contains("Appointment day view") &&
    receptionDashboard.Contains("aria-current=\"page\"") && !receptionDashboard.Contains("Reset staff password")
    && !receptionDashboard.Contains("Development setup"), "Reception workspace shows its own actions and highlights the dashboard");
Check(!(await admin.GetStringAsync("/Dashboard")).Contains("Development setup") &&
    (await nurse.GetStringAsync("/Dashboard")).Contains("href=\"/Admissions\""),
    "Administrator menu hides setup and Nurse can find assigned admissions");
var initial = await Metrics();
var invalid = await Send(reception, "/Patients/Edit", "/Patients/Edit", ("FullName", "123"), ("DateOfBirth", "2099-01-01"));
Check(invalid.StatusCode == HttpStatusCode.OK && (await invalid.Content.ReadAsStringAsync()).Contains("at least one letter"),
    "Patient form rejects invalid names and future births");
using (var unsigned = await reception.PostAsync("/Patients/Edit", new FormUrlEncodedContent(
    new Dictionary<string, string> { ["FullName"] = "Unsigned fictional registration " + run })))
    Check(unsigned.StatusCode == HttpStatusCode.BadRequest &&
        !await Read(db => db.Patients.AnyAsync(p => p.FullName == "Unsigned fictional registration " + run)),
        "Real startup rejects a patient POST without antiforgery proof");
var patientPath = await Post(reception, "/Patients/Edit", "/Patients/Edit", ("FullName", "Demo Nila " + run));
var patientId = Id(patientPath);
var patientNumber = await Read(db => db.Patients.Where(p => p.Id == patientId).Select(p => p.PatientNumber).SingleAsync());
Check(Regex.IsMatch(patientNumber, "^HMS-[0-9]{6,}$"), "Registration assigns a short hospital number automatically");
Check((await reception.GetStringAsync($"/Patients/Edit?id={patientId}")).Contains($"/Patients/Edit/{patientId}"),
    "Editing by query-string ID still posts to the existing registration");
await Post(reception, $"/Patients/Edit/{patientId}", $"/Patients/Edit/{patientId}", ("FullName", "Demo Nila Updated " + run), ("Phone", "0000"));
Check((await reception.GetStringAsync("/Patients?search=" + patientNumber)).Contains("Demo Nila Updated " + run),
    "Hospital number still finds registration after editing");

await Post(admin, "/Doctors", "/Doctors/Department", ("name", "Demo Department " + run));
var departmentId = await Read(db => db.Departments.Where(d => d.Name == "Demo Department " + run).Select(d => d.Id).SingleAsync());
var doctorUser = await Read(db => db.Users.Where(u => u.UserName == "visit_doctor_" + run).Select(u => u.Id).SingleAsync());
await Post(admin, "/Doctors", "/Doctors/Profile", ("Name", "Demo Doctor"), ("RegistrationNumber", run),
    ("DepartmentId", departmentId), ("UserId", doctorUser), ("ConsultationPrice", 1200));
var doctorId = await Read(db => db.Doctors.Where(d => d.UserId == doctorUser).Select(d => d.Id).SingleAsync());
var otherUser = await Read(db => db.Users.Where(u => u.UserName == "visit_other_" + run).Select(u => u.Id).SingleAsync());
await Post(admin, "/Doctors", "/Doctors/Profile", ("Name", "Other Demo Clinician"), ("RegistrationNumber", "other_" + run),
    ("DepartmentId", departmentId), ("UserId", otherUser), ("ConsultationPrice", 1200));
Check(await Read(db => db.Doctors.AnyAsync(d => d.UserId == otherUser)), "The second Doctor has a separate linked profile");
var day = HospitalTime.Today;
var start = day.ToDateTime(TimeOnly.MinValue).AddHours(HospitalTime.Local(DateTime.UtcNow).Hour + 1);
if (start.Hour >= 22 || DateOnly.FromDateTime(start) != day) start = day.AddDays(1).ToDateTime(new TimeOnly(9, 0));
var dayText = start.ToString("yyyy-MM-dd");
var startText = start.ToString("yyyy-MM-ddTHH:mm");
await Post(doctor, "/Doctors", "/Doctors/Schedule", ("doctorId", doctorId), ("startsAt", startText),
    ("endsAt", start.AddHours(1).ToString("yyyy-MM-ddTHH:mm")), ("slotMinutes", 30));
Check((await doctor.GetStringAsync("/Doctors")).Contains("My availability")
    && !(await otherDoctor.GetStringAsync("/Doctors")).Contains("Demo Doctor"), "Availability lists are scoped to the signed-in Doctor");
using (var forbidden = await Send(otherDoctor, "/Doctors", "/Doctors/Schedule", ("doctorId", doctorId),
    ("startsAt", startText), ("endsAt", start.AddHours(1).ToString("yyyy-MM-ddTHH:mm")), ("slotMinutes", 30)))
    Check(forbidden.StatusCode == HttpStatusCode.NotFound, "Other Doctor cannot change this doctor's availability");
var scheduleId = await Read(db => db.DoctorSchedules.Where(s => s.DoctorId == doctorId).Select(s => s.Id).SingleAsync());
var availableWithoutPatient = await reception.GetStringAsync($"/Appointments?day={dayText}");
Check(availableWithoutPatient.Contains("Available slots") &&
    availableWithoutPatient.Contains("Demo Doctor") && availableWithoutPatient.Contains(start.ToString("HH:mm")),
    "Receptionist sees availability posted by the Doctor before selecting a patient");
var availableForPatient = await reception.GetStringAsync($"/Appointments?day={dayText}&patientId={patientId}");
Check(availableForPatient.Contains($"Book {start:HH:mm} with Demo Doctor"),
    "Receptionist can select a Doctor's slot with a patient and no doctor filter");
var dayPath = $"/Appointments?day={dayText}&doctorId={doctorId}&patientId={patientId}";
Check((await reception.GetStringAsync(dayPath)).Contains("Available slots"), "Receptionist can see availability");
var booking = new (string, object)[] { ("patientId", patientId), ("scheduleId", scheduleId), ("startsAt", startText) };
var booked = await Task.WhenAll(Post(reception, dayPath, "/Appointments/Book", booking),
    Post(reception, dayPath, "/Appointments/Book", booking));
Check(booked.Count(x => x.Contains("patientId=")) == 1, "Concurrent same-slot booking accepts exactly one request");
var appointmentId = await Read(db => db.Appointments.Where(a => a.PatientId == patientId).Select(a => a.Id).SingleAsync());
await Post(reception, dayPath, "/Appointments/Book", ("patientId", patientId), ("scheduleId", scheduleId),
    ("startsAt", start.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm")));
var movePage = dayPath + "&editId=" + appointmentId;
await Post(reception, movePage, $"/Appointments/Book/{appointmentId}", ("patientId", patientId), ("scheduleId", scheduleId),
    ("startsAt", start.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm")));
Check(await Read(db => db.Appointments.Where(a => a.Id == appointmentId).Select(a => a.StartsAt).SingleAsync()) == HospitalTime.Utc(start),
    "Failed reschedule preserves original slot");
var extraId = await Read(db => db.Appointments.Where(a => a.PatientId == patientId && a.Id != appointmentId).Select(a => a.Id).SingleAsync());
await Post(reception, dayPath, $"/Appointments/Cancel/{extraId}");
Check(await Read(db => db.Appointments.AnyAsync(a => a.Id == extraId && a.Status == AppointmentStatus.Cancelled)), "Receptionist cancels a booking");

await Post(reception, movePage, $"/Appointments/Book/{appointmentId}", ("patientId", patientId), ("scheduleId", scheduleId),
    ("startsAt", start.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm")));
Check(await Read(db => db.Appointments.Where(a => a.Id == appointmentId).Select(a => a.StartsAt).SingleAsync())
    == HospitalTime.Utc(start.AddMinutes(30)), "Rescheduling into the freed slot updates the original appointment");
await Post(lab, "/Laboratory", "/Laboratory/AddTest", ("name", "Demo Test " + run), ("price", 450));
var testId = await Read(db => db.LaboratoryTests.Where(t => t.Name == "Demo Test " + run).Select(t => t.Id).SingleAsync());
await Post(pharmacy, "/Pharmacy", "/Pharmacy/SaveMedicine", ("name", "Demo Medicine " + run), ("reorderLevel", 8));
var medicineId = await Read(db => db.Medicines.Where(m => m.Name == "Demo Medicine " + run).Select(m => m.Id).SingleAsync());
var batchIds = new Dictionary<string, long>();
foreach (var (batch, expiry, quantity) in new[] { ("expired", day.AddDays(-1), 99), ("small", day.AddDays(90), 1), ("usable", day.AddDays(90), 9) })
{
    await Post(pharmacy, "/Pharmacy", "/Pharmacy/AddBatch", ("medicineId", medicineId),
        ("batchNumber", batch), ("expiryDate", expiry.ToString("yyyy-MM-dd")), ("quantityOnHand", quantity), ("sellingPrice", 25));
    batchIds.Add(batch, await Read(db => db.MedicineBatches.Where(b => b.MedicineId == medicineId && b.BatchNumber == batch).Select(b => b.Id).SingleAsync()));
}
var beforeClinical = await Metrics();
var monthPath = $"/Appointments/Calendar?month={dayText}&doctorId={doctorId}&patientId={patientId}";
var calendar = await reception.GetStringAsync(monthPath);
Check(calendar.Contains("Appointment calendar") && calendar.Contains("Previous month") &&
    calendar.Contains("Next month") && calendar.Contains("1 appointments") &&
    calendar.Contains("patientId=" + patientId), "Calendar shows the booked day and preserves the patient selection");
var restrictedCalendar = await otherDoctor.GetStringAsync(monthPath);
Check(!restrictedCalendar.Contains("1 appointments") && !restrictedCalendar.Contains("Demo Doctor"),
    "A different Doctor cannot read calendar counts for an unassigned profile");
Check((await doctor.GetStringAsync("/Dashboard")).Contains("worklist-dot"), "Doctor sees a red dot for a newly assigned booking");
Check(!(await otherDoctor.GetStringAsync("/Dashboard")).Contains("worklist-dot"), "Unassigned Doctor gets no appointment dot");
Check((await doctor.GetStringAsync("/Visits")).Contains("Open consultation"), "Doctor can open the consultations worklist");
var upcomingPage = await doctor.GetStringAsync("/Appointments");
Check(upcomingPage.Contains("Upcoming bookings") && upcomingPage.Contains(patientNumber)
    && upcomingPage.Contains(start.ToString("dd MMM yyyy")), "Doctor sees assigned upcoming appointments with dates without selecting a day");
Check(!(await otherDoctor.GetStringAsync("/Appointments")).Contains(patientNumber),
    "Default upcoming view excludes another doctor's bookings");
Check(!(await doctor.GetStringAsync("/Dashboard")).Contains("worklist-dot"), "Opening appointments clears the red dot");
var consultation = $"/Visits/Consult/{appointmentId}";
Check((await doctor.GetStringAsync($"/Appointments?day={dayText}")).Contains("Open consultation"), "Assigned doctor sees booking");
Check(!(await otherDoctor.GetStringAsync($"/Appointments?day={dayText}&doctorId={doctorId}")).Contains(patientNumber),
    "Second Doctor cannot list the first Doctor's appointment by changing the day-view filter");
Check((await otherDoctor.GetAsync(consultation)).StatusCode == HttpStatusCode.NotFound, "Other doctor cannot open consultation URL");
var clinicalForm = new (string, object)[] { ("Diagnosis", "Fictional finding"), ("TreatmentNotes", "Simulated consultation"),
    ("MedicineId", medicineId), ("Quantity", 3), ("Directions", "Training example"), ("LaboratoryTestId", testId) };
using (var forbidden = await Send(otherDoctor, "/Doctors", consultation, clinicalForm))
    Check(forbidden.StatusCode == HttpStatusCode.NotFound, "Changing the consultation URL cannot authorize another Doctor's write");
var clinicalToken = await FormToken(doctor, consultation);
var report = await PostToken(doctor, consultation, clinicalToken, clinicalForm);
var visitId = Id(report);
Check(await PostToken(doctor, consultation, clinicalToken, clinicalForm) == report, "Consultation retry resolves to the same visit");
Check((await otherDoctor.GetAsync(report)).StatusCode == HttpStatusCode.NotFound, "Other doctor cannot open visit report URL");
Check(RedirectPath(await reception.GetAsync(report)) == "/Account/AccessDenied", "Receptionist is denied clinical report");
Check((await doctor.GetStringAsync($"/Visits/History/{patientId}")).Contains(report), "Assigned doctor sees recorded history");
var orderId = await Read(db => db.LabOrders.Where(o => o.MedicalVisitId == visitId).Select(o => o.Id).SingleAsync());
var prescriptionId = await Read(db => db.Prescriptions.Where(p => p.MedicalVisitId == visitId).Select(p => p.Id).SingleAsync());
Check((await lab.GetStringAsync("/Laboratory")).Contains(patientNumber) &&
    (await pharmacy.GetStringAsync("/Pharmacy")).Contains(patientNumber), "Both worklists show the same patient's hospital number");
Check((await Metrics()).Labs == beforeClinical.Labs + 1, "New lab request raises pending dashboard count");

await Post(accountant, "/Billing", $"/Billing/Generate/{visitId}");
Check(!await Read(db => db.Invoices.AnyAsync(i => i.MedicalVisitId == visitId)),
    "An invoice cannot be issued before lab and pharmacy complete");
await Post(lab, "/Laboratory", $"/Laboratory/Complete/{orderId}", ("result", "Too early"));
Check(!await Read(db => db.LabOrders.AnyAsync(o => o.Id == orderId && o.CompletedAt != null)), "Result requires sample collection");
await Post(lab, "/Laboratory", $"/Laboratory/Collect/{orderId}");
await Post(lab, "/Laboratory", $"/Laboratory/Complete/{orderId}", ("result", "Fictional completed result"));
Check((await lab.GetStringAsync($"/Laboratory/Report/{orderId}")).Contains("Fictional completed result")
    && (await doctor.GetStringAsync(report)).Contains("Fictional completed result"), "Lab result appears in lab and assigned visit reports");
foreach (var rejected in new[] { "expired", "small" })
    await Post(pharmacy, "/Pharmacy", $"/Pharmacy/Dispense/{prescriptionId}", ("batchId", batchIds[rejected]));
Check(!await Read(db => db.Dispenses.AnyAsync(d => d.PrescriptionId == prescriptionId)), "Expired and insufficient stock rejected");
var dispenseToken = await FormToken(pharmacy, "/Pharmacy");
await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => PostToken(pharmacy, $"/Pharmacy/Dispense/{prescriptionId}",
    dispenseToken, ("batchId", batchIds["usable"]))));
Check(await Read(db => db.Dispenses.CountAsync(d => d.PrescriptionId == prescriptionId)) == 1
    && await Read(db => db.MedicineBatches.Where(b => b.Id == batchIds["usable"]).Select(b => b.QuantityOnHand).SingleAsync()) == 6,
    "Concurrent dispense retries record once and deduct stock once");

var generate = $"/Billing/Generate/{visitId}";
var genToken = await FormToken(accountant, "/Billing");
var invoicePaths = await Task.WhenAll(PostToken(accountant, generate, genToken), PostToken(accountant, generate, genToken));
Check(invoicePaths[0] == invoicePaths[1], "Concurrent invoice retries resolve to one invoice");
var invoiceId = Id(invoicePaths[0]);
var lines = await Read(db => db.InvoiceLines.Where(l => l.InvoiceId == invoiceId).ToListAsync());
Check(lines.Count == 3 && lines.Sum(l => l.Total) == 1725
    && lines.Any(l => l.ConsultationId == visitId) && lines.Any(l => l.LabOrderId == orderId)
    && lines.Any(l => l.DispenseId != null), "Invoice has three linked source lines and correct LKR total");
var invoicePage = await accountant.GetStringAsync(invoicePaths[0]);
var invoiceToken = Token(invoicePage);
var paymentKey = Regex.Match(invoicePage, "name=\"requestId\" value=\"([^\"]+)\"").Groups[1].Value;
Check(Guid.TryParse(paymentKey, out _), "Invoice supplies a payment retry key");
var pay = $"/Billing/Pay/{invoiceId}";
await PostToken(accountant, pay, invoiceToken, ("requestId", Guid.NewGuid()), ("amount", 9999));
Check(!await Read(db => db.Payments.AnyAsync(p => p.InvoiceId == invoiceId)), "Overpayment rejected");
var receipts = await Task.WhenAll(PostToken(accountant, pay, invoiceToken, ("requestId", paymentKey), ("amount", 500)),
    PostToken(accountant, pay, invoiceToken, ("requestId", paymentKey), ("amount", 500)));
Check(receipts[0] == receipts[1] && await Read(db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId)) == 1,
    "Payment retry returns the existing receipt");
Check((await accountant.GetStringAsync(receipts[0])).Contains("LKR 500.00") &&
    (await accountant.GetStringAsync(invoicePaths[0])).Contains("LKR 1,225.00"), "Receipt and partial-payment balance match stored amounts");
var receiptId = Id(receipts[0]);
Check(await Read(db => db.Payments.AnyAsync(p => p.Id == receiptId && p.InvoiceId == invoiceId &&
    p.Invoice.MedicalVisitId == visitId && p.Invoice.MedicalVisit!.AppointmentId == appointmentId &&
    p.Invoice.MedicalVisit!.Appointment.PatientId == patientId &&
    p.Invoice.Lines.Any(l => l.LabOrderId == orderId && l.LabOrder!.MedicalVisitId == visitId) &&
    p.Invoice.Lines.Any(l => l.Dispense!.PrescriptionId == prescriptionId &&
        l.Dispense.Prescription.MedicalVisitId == visitId))),
    "Patient, appointment, consultation, lab, prescription, dispense, invoice and receipt share the same stored visit");

using var receiptResponse = await accountant.GetAsync(receipts[0]);
var receiptHtml = await receiptResponse.Content.ReadAsStringAsync();
Check(receiptResponse.IsSuccessStatusCode && receiptHtml.Contains(patientNumber) &&
    receiptHtml.Contains($"Invoice</dt><dd>#{invoiceId}") && receiptHtml.Contains("data-print"),
    "The live receipt includes the patient number, invoice reference and Print button");
var printScript = Regex.Match(receiptHtml, "src=\"(/js/site\\.js[^\"]*)\"").Groups[1].Value;
var printCss = Regex.Match(receiptHtml, "href=\"(/css/site\\.css[^\"]*)\"").Groups[1].Value;
Check(printScript.Length > 0 && printCss.Length > 0 &&
    (await accountant.GetStringAsync(printScript)).Contains("window.print()") &&
    (await accountant.GetStringAsync(printCss)).Contains("@media print") &&
    receiptResponse.Headers.Contains("Content-Security-Policy"), "Receipt print script and stylesheet load under the live application");
foreach (var (client, path) in new[]
{
    (reception, receipts[0]), (doctor, invoicePaths[0]), (lab, report),
    (pharmacy, $"/Laboratory/Report/{orderId}"), (accountant, $"/Patients/Details/{patientId}"),
    (admin, report), (nurse, $"/Visits/History/{patientId}")
})
{
    using var denied = await client.GetAsync(path);
    Check(RedirectPath(denied) == "/Account/AccessDenied", $"Cross-role access denied for {path.Split('/')[1]}");
}
using (var forbiddenDispense = await Send(lab, "/Laboratory", $"/Pharmacy/Dispense/{prescriptionId}", ("batchId", batchIds["usable"])))
    Check(RedirectPath(forbiddenDispense) == "/Account/AccessDenied", "Laboratory Staff cannot submit a dispensing write");

var amountConflict = await PostToken(accountant, pay, invoiceToken, ("requestId", paymentKey), ("amount", 700));
Check(amountConflict == invoicePaths[0] &&
    (await accountant.GetStringAsync(amountConflict)).Contains("already recorded with a different amount"),
    "Reusing a payment key with a different amount prompts the Accountant to review the invoice");
Check(receiptResponse.Headers.CacheControl?.NoStore == true, "Sensitive printable receipt is served with no-store");
var after = await Metrics();
Check(after.Patients == initial.Patients + 1 && after.Revenue == initial.Revenue + 500 && after.Labs == initial.Labs
    && after.Low == beforeClinical.Low + 1 && after.Expiry == initial.Expiry + 1
    && after.Appointments == initial.Appointments + (dayText == day.ToString("yyyy-MM-dd") ? 1 : 0),
    "Patient, appointment, payment, pending lab and stock metrics reconcile");
var dashboard = await admin.GetStringAsync("/Dashboard");
Check(dashboard.Contains($"LKR {after.Revenue:N2}") && dashboard.Contains($"{after.Low} low-stock medicines")
    && Regex.IsMatch(dashboard, $"""Total patients</h2>\s*<p[^>]*>{after.Patients}</p>"""),
    "Dashboard displays the reconciled patient, revenue and pharmacy values");
Check(new[] { "Total patients", "Today", "Revenue", "Pending laboratory requests", "Pharmacy alerts" }.All(dashboard.Contains)
    && !(await reception.GetStringAsync("/Dashboard")).Contains("Revenue")
    && !(await accountant.GetStringAsync("/Dashboard")).Contains("Total patients"), "Dashboard renders summaries within role scope");
Check((await anonymous.GetStringAsync("/health/live")).Contains("Live")
    && (await anonymous.GetStringAsync("/health/ready")).Contains("Ready"), "Liveness and readiness routes respond");
var unavailableTarget = new NpgsqlConnectionStringBuilder(target.ConnectionString)
    { Database = "hms_missing_" + run };
await using (var unavailableApp = await LiveApplication.StartAsync(unavailableTarget.ConnectionString))
{
    using var probe = unavailableApp.CreateClient();
    using var unavailable = await probe.GetAsync("/health/ready");
    Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable
        && (await probe.GetStringAsync("/health/live")).Contains("Live"), "Readiness fails when database is unreachable while the app stays alive");
}

var admissionPage = $"/Admissions?patientId={patientId}";
var nurseId = await Read(db => db.Users.Where(u => u.UserName == "visit_nurse_" + run).Select(u => u.Id).SingleAsync());
var admissionInput = new (string, object)[] { ("patientId", patientId), ("doctorId", doctorId), ("nurseUserId", nurseId),
    ("ward", "Test Ward " + run), ("bed", "T5"), ("dailyRate", 2400) };
await Post(reception, admissionPage, "/Admissions/Admit", admissionInput);
await Post(reception, admissionPage, "/Admissions/Admit", admissionInput);
Check(await Read(db => db.Admissions.CountAsync(a => a.PatientId == patientId)) == 1,
    "Only one active admission per patient or bed");
var admissionId = await Read(db => db.Admissions.Where(a => a.PatientId == patientId).Select(a => a.Id).SingleAsync());
Check((await nurse.GetStringAsync("/Dashboard")).Contains("worklist-dot"), "Assigned Nurse sees a red admissions dot");
Check((await nurse.GetStringAsync("/Admissions")).Contains(patientNumber)
    && !(await otherDoctor.GetStringAsync("/Admissions")).Contains(patientNumber), "Admission is scoped to assigned care staff");
Check(!(await nurse.GetStringAsync("/Dashboard")).Contains("worklist-dot"), "Opening admissions clears the Nurse's red dot");
using (var deniedDischarge = await Send(otherDoctor, "/Admissions", $"/Admissions/Discharge/{admissionId}", ("summary", "Outside assigned scope")))
    Check(deniedDischarge.StatusCode == HttpStatusCode.NotFound, "Another Doctor cannot discharge the patient");
await Post(accountant, "/Billing", $"/Billing/GenerateAdmission/{admissionId}");
Check(!await Read(db => db.Invoices.AnyAsync(i => i.AdmissionId == admissionId)), "Admission billing waits for discharge");
await Post(doctor, "/Admissions", $"/Admissions/Discharge/{admissionId}", ("summary", "Fictional discharge instructions"));
Check(await Read(db => db.Admissions.AnyAsync(a => a.Id == admissionId && a.DischargedAt != null))
    && !(await nurse.GetStringAsync("/Admissions")).Contains(patientNumber), "Assigned Doctor discharges and releases the nurse's active assignment");
Check((await doctor.GetStringAsync($"/Visits/History/{patientId}")).Contains("Fictional discharge instructions"),
    "Doctor's patient history includes the assigned inpatient discharge");
using (var otherHistory = await otherDoctor.GetAsync($"/Visits/History/{patientId}"))
    Check(otherHistory.StatusCode == HttpStatusCode.NotFound, "Unassigned Doctor cannot open patient history");
var admissionInvoice = await Post(accountant, "/Billing", $"/Billing/GenerateAdmission/{admissionId}");
Check(admissionInvoice == await Post(accountant, "/Billing", $"/Billing/GenerateAdmission/{admissionId}") &&
    (await accountant.GetStringAsync(admissionInvoice)).Contains("LKR 2,400.00"), "Admission invoice uses the daily rate and is idempotent");
var admissionInvoiceKey = Regex.Match(await accountant.GetStringAsync(admissionInvoice), "name=\"requestId\" value=\"([^\"]+)\"").Groups[1].Value;
var admissionReceipt = await Post(accountant, admissionInvoice, $"/Billing/Pay/{Id(admissionInvoice)}",
    ("requestId", admissionInvoiceKey), ("amount", 2400));
Check((await accountant.GetStringAsync(admissionReceipt)).Contains(patientNumber), "Admission payment uses the same patient and printable receipt flow");

var documents = $"/Documents/Index/{patientId}";
var fileBytes = "%PDF-1.4\n% Fictional registration document\n%%EOF\n"u8.ToArray();
await Upload("wrong.pdf", "invalid"u8.ToArray());
Check(!await Read(db => db.PatientDocuments.AnyAsync(d => d.PatientId == patientId)), "Invalid PDF header is rejected");
await Upload("fictional.pdf", fileBytes);
var documentId = await Read(db => db.PatientDocuments.Where(d => d.PatientId == patientId).Select(d => d.Id).SingleAsync());
using var download = await doctor.GetAsync($"/Documents/Download/{documentId}");
Check(download.IsSuccessStatusCode && download.Content.Headers.ContentDisposition?.DispositionType == "attachment"
    && (await download.Content.ReadAsByteArrayAsync()).SequenceEqual(fileBytes), "Assigned Doctor downloads private PDF as an attachment");
using var deniedFile = await otherDoctor.GetAsync($"/Documents/Download/{documentId}");
Check(deniedFile.StatusCode == HttpStatusCode.NotFound, "Changing a document URL cannot bypass patient scope");

var employeePath = await Post(admin, "/Employees", "/Employees/Save", ("EmployeeNumber", run),
    ("FullName", "Fictional Employee"), ("JobTitle", "Demo Nurse"), ("DepartmentId", departmentId));
var employeeId = Id(employeePath);
await Post(admin, employeePath, $"/Employees/RecordAttendance/{employeeId}", ("workDate", day.ToString("yyyy-MM-dd")),
    ("checkIn", "09:00"), ("checkOut", "17:00"));
await Post(admin, employeePath, $"/Employees/RecordLeave/{employeeId}", ("starts", day.AddDays(1).ToString("yyyy-MM-dd")),
    ("ends", day.AddDays(3).ToString("yyyy-MM-dd")), ("leaveType", "Annual leave"));
await Post(admin, employeePath, $"/Employees/RecordLeave/{employeeId}", ("starts", day.AddDays(2).ToString("yyyy-MM-dd")),
    ("ends", day.AddDays(4).ToString("yyyy-MM-dd")), ("leaveType", "Conflicting leave"));
Check(await Read(db => db.Attendance.CountAsync(a => a.EmployeeId == employeeId)) == 1
    && await Read(db => db.LeaveEntries.CountAsync(l => l.EmployeeId == employeeId)) == 1,
    "Employee attendance and approved leave save; overlapping leave is rejected");
using var deniedEmployees = await reception.GetAsync("/Employees");
Check(RedirectPath(deniedEmployees) == "/Account/AccessDenied", "Employee administration is Administrator-only");

foreach (var category in new[] { "patients", "appointments", "revenue", "pharmacy", "laboratory", "staff" })
    Check((await admin.GetStringAsync("/Reports?report=" + category)).Contains("Run report"), "Report renders: " + category);
using var deniedRevenue = await reception.GetAsync("/Reports?report=revenue");
Check(RedirectPath(deniedRevenue) == "/Account/AccessDenied", "Receptionist cannot open the Revenue report");

var replacementPassword = "Rp1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
using var codeResponse = await Send(nurse, "/Account/ChangePassword", "/Account/CreateRecoveryCode", ("currentPassword", password));
var recoveryCode = Regex.Match(await codeResponse.Content.ReadAsStringAsync(), "id=\"recovery-code\">([A-F0-9]{6}(?:-[A-F0-9]{6}){7})").Groups[1].Value;
Check(recoveryCode.Length == 55 && codeResponse.Headers.CacheControl?.NoStore == true, "Staff can generate a private recovery code");
Check((await admin.GetAsync("/Passwords")).StatusCode == HttpStatusCode.NotFound, "The Administrator password reset route was removed");
var recoveryFields = new (string, object)[] { ("Username", "visit_nurse_" + run), ("RecoveryCode", recoveryCode),
    ("NewPassword", replacementPassword), ("ConfirmPassword", replacementPassword) };
const string forgot = "/Account/ForgotPassword";
using var wrongCode = await Send(anonymous, forgot, forgot, ("Username", "visit_nurse_" + run),
    ("RecoveryCode", new string('0', 48)), ("NewPassword", replacementPassword), ("ConfirmPassword", replacementPassword));
Check((await wrongCode.Content.ReadAsStringAsync()).Contains("Check your username and recovery code"), "Incorrect recovery code is rejected");
Check(await Post(anonymous, forgot, forgot, recoveryFields) == "/Account/Login", "A logged-out user resets their own password");
using var revoked = await nurse.GetAsync("/Admissions");
Check(RedirectPath(revoked) == "/Account/Login", "Password recovery revokes the previous session");
using var newNurseSession = await Login("visit_nurse_" + run, replacementPassword);
using var repeated = await Send(anonymous, forgot, forgot, recoveryFields);
Check((await repeated.Content.ReadAsStringAsync()).Contains("Check your username and recovery code"), "Recovery code is single use");
Check(await Read(db => db.AuditEvents.AnyAsync(e => e.Action == "POST Discharge" && e.EntityId == admissionId.ToString()))
    && await Read(db => db.AuditEvents.AnyAsync(e => e.Action == "POST ForgotPassword" && e.EntityType == "Account"))
    && (await admin.GetStringAsync("/Audit")).Contains("Audit log"), "Audit records route metadata for clinical and account actions");

using var recoveryStaff = await Staff("email_recovery", HospitalRoles.Nurse);
var recoveryUsername = "visit_email_recovery_" + run;
const string staffRecovery = "/StaffRecovery";
using (var deniedRecovery = await recoveryStaff.GetAsync(staffRecovery))
    Check(RedirectPath(deniedRecovery) == "/Account/AccessDenied", "Staff cannot open Administrator recovery");
using (var unverifiedRequest = await Send(admin, staffRecovery, staffRecovery,
    ("Username", recoveryUsername), ("CurrentPassword", password)))
    Check((await unverifiedRequest.Content.ReadAsStringAsync()).Contains("Confirm that you verified"), "Administrator must confirm staff identity");
Check((await anonymous.GetAsync("/Account/RequestPasswordReset")).StatusCode == HttpStatusCode.NotFound,
    "Email recovery endpoint was removed");
using var issued = await Send(admin, staffRecovery, staffRecovery, ("Username", recoveryUsername),
    ("CurrentPassword", password), ("Verified", "true"));
var issuedHtml = await issued.Content.ReadAsStringAsync();
var temporary = Regex.Match(issuedHtml, """id="temporary-password"[^>]*value="([^"]+)" """.TrimEnd()).Groups[1].Value;
Check(temporary.Length > 20 && issued.Headers.CacheControl?.NoStore == true, "Administrator receives a one-time display of the temporary password");
var recoveryUserId = await Read(db => db.Users.Where(u => u.UserName == recoveryUsername).Select(u => u.Id).SingleAsync());
Check(await Read(db => db.AuditEvents.AnyAsync(e => e.Action == "Issue temporary password" && e.EntityId == recoveryUserId)),
    "Temporary password issuance records an audit event without including the password");
using (var revokedStaff = await recoveryStaff.GetAsync("/Admissions"))
    Check(RedirectPath(revokedStaff) == "/Account/Login", "Administrator reset invalidates the old staff session");

using var temporarySession = app.CreateClient();
Check(await Post(temporarySession, "/Account/Login", "/Account/Login", ("UserName", recoveryUsername), ("Password", temporary))
    == "/Account/ChangePassword", "Temporary login opens Change Password immediately");
var changePage = await temporarySession.GetStringAsync("/Account/ChangePassword");
Check(changePage.Contains("Temporary password"), "Temporary session can open the password change form");
foreach (var (asset, mediaType) in new[]
{
    ("/css/site.css", "text/css"),
    ("/lib/bootstrap/dist/css/bootstrap.min.css", "text/css"),
    ("/lib/bootstrap/dist/js/bootstrap.bundle.min.js", "text/javascript")
})
{
    using var resource = await temporarySession.GetAsync(asset);
    Check(resource.IsSuccessStatusCode &&
        (resource.Content.Headers.ContentType?.MediaType == mediaType ||
         (mediaType == "text/javascript" && resource.Content.Headers.ContentType?.MediaType == "application/javascript")),
        "Temporary session can load page styles and scripts");
}
using (var blocked = await temporarySession.GetAsync("/Admissions"))
    Check(RedirectPath(blocked) == "/Account/ChangePassword", "Temporary session cannot open protected work");
var privatePassword = "Pr1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
await Post(temporarySession, "/Account/ChangePassword", "/Account/ChangePassword", ("CurrentPassword", temporary),
    ("NewPassword", privatePassword), ("ConfirmPassword", privatePassword));
using var completedRecovery = await Login(recoveryUsername, privatePassword);
Check((await completedRecovery.GetAsync("/Admissions")).IsSuccessStatusCode, "Staff can open protected work after password change");

using var expiredIssue = await Send(admin, staffRecovery, staffRecovery, ("Username", recoveryUsername),
    ("CurrentPassword", password), ("Verified", "true"));
var expiredTemporary = Regex.Match(await expiredIssue.Content.ReadAsStringAsync(), """id="temporary-password"[^>]*value="([^"]+)" """.TrimEnd()).Groups[1].Value;
await Read(db => db.Set<IdentityUserToken<string>>().Where(t => t.UserId == recoveryUserId && t.Name == "TemporaryPasswordExpires")
    .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.Value, "0")));
using var expiredSession = app.CreateClient();
using var expiredLogin = await Send(expiredSession, "/Account/Login", "/Account/Login", ("UserName", recoveryUsername), ("Password", expiredTemporary));
Check((await expiredLogin.Content.ReadAsStringAsync()).Contains("Unable to log in"), "Expired temporary password is rejected");

async Task Upload(string name, byte[] bytes)
{
    using var form = new MultipartFormDataContent();
    form.Add(new StringContent(await FormToken(reception, documents)), "__RequestVerificationToken");
    form.Add(new ByteArrayContent(bytes), "upload", name);
    using var response = await reception.PostAsync($"/Documents/Upload/{patientId}", form);
    Check(response.StatusCode == HttpStatusCode.Redirect, "Document upload handled by the live route");
}

using (var hero = await anonymous.GetAsync("/images/hospital-portal-hero.jpg"))
    Check(hero.IsSuccessStatusCode && hero.Content.Headers.ContentType?.MediaType == "image/jpeg", "Blue portal hero is served locally");
var pastEnd = HospitalTime.Utc(HospitalTime.Today.AddDays(-1).ToDateTime(new TimeOnly(12, 0)));
await Read(db => db.Appointments.Where(a => a.Id == extraId).ExecuteUpdateAsync(setters => setters
    .SetProperty(a => a.Status, AppointmentStatus.Booked).SetProperty(a => a.StartsAt, pastEnd.AddMinutes(-30))
    .SetProperty(a => a.EndsAt, pastEnd)));
var pastDay = DateOnly.FromDateTime(HospitalTime.Local(pastEnd));
var pastPage = $"/Appointments?day={pastDay:yyyy-MM-dd}";
Check((await reception.GetStringAsync(pastPage)).Contains("Mark no-show"), "Ended appointments expose the no-show action");
await Post(reception, pastPage, $"/Appointments/MarkNoShow/{extraId}");
Check(await Read(db => db.Appointments.AnyAsync(a => a.Id == extraId && a.Status == AppointmentStatus.NoShow)),
    "Reception marks an ended booking as no-show");

var stockBatch = batchIds["usable"];
var historyPath = $"/Pharmacy/StockHistory/{stockBatch}";
Check((await pharmacy.GetStringAsync(historyPath)).Contains("Dispensed")
    && (await pharmacy.GetStringAsync(historyPath)).Contains("Received"), "Stock history records intake and dispensing");
var adjustment = Guid.NewGuid();
await Post(pharmacy, historyPath, $"/Pharmacy/AdjustStock/{stockBatch}", ("change", 2), ("reason", "Count reconciliation"), ("requestId", adjustment));
await Post(pharmacy, historyPath, $"/Pharmacy/AdjustStock/{stockBatch}", ("change", 2), ("reason", "Count reconciliation"), ("requestId", adjustment));
await Post(pharmacy, historyPath, $"/Pharmacy/AdjustStock/{stockBatch}", ("change", -100), ("reason", "Invalid test"), ("requestId", Guid.NewGuid()));
Check(await Read(db => db.MedicineBatches.AnyAsync(b => b.Id == stockBatch && b.QuantityOnHand == 8))
    && await Read(db => db.StockMovements.CountAsync(m => m.MedicineBatchId == stockBatch)) == 3,
    "Stock adjustment writes once and rejects a negative balance");
Check(await Post(reception, "/Dashboard", "/Account/Logout") == "/", "Logout returns to the hospital home page");
using (var loggedOut = await reception.GetAsync("/Patients"))
    Check(RedirectPath(loggedOut) == "/Account/Login", "Logout removes access to protected pages");
Console.WriteLine($"PASS: {checks} outpatient checks on isolated PostgreSQL and live application routes.");

async Task<(int Patients, int Appointments, decimal Revenue, int Labs, int Low, int Expiry)> Metrics() =>
    await Read(async db =>
    {
        var today = HospitalTime.Today;
        var midnight = HospitalTime.Utc(today.ToDateTime(TimeOnly.MinValue));
        var tomorrow = midnight.AddDays(1);
        return (await db.Patients.CountAsync(),
            await db.Appointments.CountAsync(a => a.StartsAt >= midnight && a.StartsAt < tomorrow && a.Status != AppointmentStatus.Cancelled),
            await db.Payments.Where(p => p.ReceivedAt >= midnight && p.ReceivedAt < tomorrow).SumAsync(p => p.Amount),
            await db.LabOrders.CountAsync(o => o.CompletedAt == null),
            await db.Medicines.CountAsync(m => m.Batches.Where(b => b.ExpiryDate >= today).Sum(b => (long)b.QuantityOnHand) <= m.ReorderLevel),
            await db.MedicineBatches.CountAsync(b => b.QuantityOnHand > 0 && b.ExpiryDate <= today.AddDays(30)));
    });
async Task<T> Read<T>(Func<ApplicationDbContext, Task<T>> query)
{
    await using var scope = provider.CreateAsyncScope();
    return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
}
async Task<HttpClient> Staff(string suffix, string role)
{
    var name = $"visit_{suffix}_{run}";
    await Post(admin, "/Admin", "/Admin/CreateUser", ("UserName", name), ("Role", role),
        ("Password", password), ("ConfirmPassword", password));
    return await Login(name);
}
async Task<HttpClient> Login(string name, string? suppliedPassword = null)
{
    var client = app.CreateClient();
    using var response = await Send(client, "/Account/Login", "/Account/Login", ("UserName", name), ("Password", suppliedPassword ?? password));
    Check(RedirectPath(response) == "/Dashboard", "Account can sign in");
    var authCookie = response.Headers.GetValues("Set-Cookie")
        .Single(value => value.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
    Check(authCookie.Contains("; httponly", StringComparison.OrdinalIgnoreCase)
        && authCookie.Contains("; samesite=lax", StringComparison.OrdinalIgnoreCase),
        "Real startup issues an HttpOnly, SameSite=Lax Identity cookie");
    return client;
}
async Task<HttpResponseMessage> Send(HttpClient client, string page, string path, params (string, object)[] fields) =>
    await SendToken(client, path, await FormToken(client, page), fields);
async Task<string> Post(HttpClient client, string page, string path, params (string, object)[] fields) =>
    await PostToken(client, path, await FormToken(client, page), fields);
async Task<string> PostToken(HttpClient client, string path, string token, params (string, object)[] fields)
{
    using var response = await SendToken(client, path, token, fields);
    if (response.StatusCode != HttpStatusCode.Redirect)
        throw new InvalidOperationException($"Expected redirect from {path}, received {(int)response.StatusCode}.");
    return response.Headers.Location!.OriginalString;
}
Task<HttpResponseMessage> SendToken(HttpClient client, string path, string token, params (string, object)[] fields) =>
    client.PostAsync(path, new FormUrlEncodedContent(fields.Append(("__RequestVerificationToken", token))
        .Select(f => new KeyValuePair<string, string>(f.Item1, Convert.ToString(f.Item2, System.Globalization.CultureInfo.InvariantCulture)!))));
async Task<string> FormToken(HttpClient client, string page) => Token(await client.GetStringAsync(page));
static string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html,
    "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
static string? RedirectPath(HttpResponseMessage response) => response.Headers.Location is { } location
    ? location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?')[0]
    : null;
static long Id(string path) => long.Parse(path.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture);
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    checks++;
    Console.WriteLine("PASS: " + message);
}
