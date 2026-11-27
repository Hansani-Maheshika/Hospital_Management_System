# Hospital Management System

An ASP.NET Core MVC staff portal for patient registration, appointments, consultations, admissions, laboratory, pharmacy, billing, and staff administration.

## Run locally

Install the .NET 10 SDK and start PostgreSQL. In PowerShell, open the project root and run:

```powershell
dotnet restore HospitalManagementSystem.sln --configfile NuGet.Config --locked-mode
dotnet run --project .\HospitalManagementSystem --launch-profile https
```

Open **https://localhost:7188** and select **Staff login**. Sign in with your existing staff account. Press **Ctrl+C** to stop the server.

If your browser warns about the local HTTPS certificate, run `dotnet dev-certs https --trust`.

## First-time local database setup

Run these commands from the project root in an interactive PowerShell terminal. The setup command prompts for database credentials privately. If your database is already configured, start with `--check-database` and apply migrations only if needed.

```powershell
dotnet run --project .\HospitalManagementSystem --launch-profile https -- --setup-database
dotnet run --project .\HospitalManagementSystem --launch-profile https -- --check-database
dotnet run --project .\HospitalManagementSystem --launch-profile https -- --migrate-database
dotnet run --project .\HospitalManagementSystem --launch-profile https -- --setup-admin
dotnet run --project .\HospitalManagementSystem --launch-profile https -- --setup-staff-roles
```

Use **Staff accounts** in the administrator workspace to create staff logins.

## Staff roles

| Role | Main workspace and responsibilities |
| --- | --- |
| Administrator | **Staff accounts**, **Doctors and departments**, **Employees**, **Staff password recovery**, and **Reports**. Create staff logins, link doctors to their profiles, and manage employee records. |
| Receptionist | **Patients**, **Appointment day view**, **Admissions**, and **Patient and appointment reports**. Register patients, upload registration PDFs, and book appointments using doctor availability. |
| Doctor | **My appointments**, **Consultations and records**, **Admissions**, and **My availability**. Review assigned patients, record consultations, prescribe medicines, and request laboratory tests. |
| Nurse | **Admissions**. Review assigned active admissions. |
| Laboratory Staff | **Laboratory** and **Laboratory report**. Record sample collection, finalize results, and review test volumes. |
| Pharmacist | **Pharmacy** and **Pharmacy report**. Receive stock, review batch expiry and stock history, and dispense prescriptions. |
| Accountant | **Billing** and **Revenue report**. Generate invoices, record payments, and print receipts. |

## Test an outpatient visit

Use fictional patient information and sign in separately for each role.

1. **Administrator** — Create the staff accounts. In **Doctors and departments**, link the doctor's login to a doctor profile.
2. **Doctor** — Open **My availability** and add an available time. The receptionist should see that availability when booking.
3. **Receptionist** — Register a patient under **Patients** and book an appointment. Verify the application assigns a hospital number and rejects an overlapping appointment for the same doctor.
4. **Doctor** — Open the appointment in **My appointments**, record the consultation, add a prescription, and request a laboratory test.
5. **Laboratory Staff** — In **Laboratory**, locate the test request, record collection, and finalize the result. Check that the doctor can see it on the same visit.
6. **Pharmacist** — Under **Pharmacy**, use **Receive stock batch** if stock is needed. Select an eligible batch, click **Dispense prescription**, and check **Stock history**. A 10-unit dispense from a batch of 50 should leave 40 and produce one stock movement.
7. **Accountant** — Open the same visit in **Billing**, generate the invoice, record payment, and open the printable receipt. Check the outstanding balance against the invoice total and recorded payments.

For an admission check, open **Admissions** with the relevant staff accounts and verify that the assigned nurse sees the admission. Test role access with separate sign-ins. For example, a doctor should only see their assigned appointments.

## Password recovery

- **Set up a recovery code while signed in.** Open the profile menu, choose **Get recovery code**, and confirm your current password. Save the code privately.
- **Use a saved code.** On the login page, click **Forgot Password?**, expand **Use a previously saved recovery code**, and enter your username, code, and new password.
- **Ask an administrator for help.** If you have no saved code, contact the administrator for identity verification. The administrator uses **Staff password recovery** to issue a temporary password. Sign in within 30 minutes and set a new password before opening your workspace.

## Project structure and verification

| Path | Purpose |
| --- | --- |
| `HospitalManagementSystem/Controllers` and `Views` | MVC routes and Razor screens. |
| `HospitalManagementSystem/Models`, `Data`, and `Migrations` | Domain records, EF Core configuration, and schema changes. |
| `HospitalManagementSystem/Services` | Workflow services, database setup, and account management. |
| `tests/Outpatient.Verification` | Console-based outpatient integration checks against a dedicated PostgreSQL fixture. |
| `scripts` | Local PostgreSQL backup and scheduling scripts. |
| [Hospital_system.pdf](Hospital_system.pdf) | Original project guideline. |

Build the solution from the project root:

```powershell
dotnet build HospitalManagementSystem.sln -c Release
```

The outpatient verification runner expects PostgreSQL at `127.0.0.1:55439`, database `hms_outpatient_verification`, and role `hms_staff_test_app`. Once the isolated fixture is available, run:

```powershell
dotnet run --project .\tests\Outpatient.Verification
```
