using HospitalManagementSystem.Data;
using HospitalManagementSystem.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace HospitalManagementSystem.Services;

// Only local diagnostics and explicit execution of reviewed migrations.
public class DatabaseFoundation(ApplicationDbContext db, IConfiguration configuration)
{
    private static readonly string[] ReviewedMigrations =
    [
        "20261116063454_InitialFoundation",
        "20261117050822_AddIdentityTables",
        "20261120193844_AddOutpatientWorkflow",
        "20261123183833_AddHospitalOperations",
        "20261124131453_AddStockMovementHistory"
    ];

    public async Task<DatabaseStatusViewModel> InspectAsync(CancellationToken cancellationToken = default)
    {
        var configured = configuration.GetConnectionString("HospitalDatabase");
        if (string.IsNullOrWhiteSpace(configured))
            return new("Not configured", "Enter credentials privately with the local database setup command in the setup guide.");
        if (!DevelopmentDatabaseTarget.IsExpected(configured))
            return new("Target refused", "Configuration must use the dedicated local development database and restricted application role. No connection was attempted.");
        try
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT current_database(), current_user, current_setting('server_version'),
                    r.rolsuper, r.rolcreatedb, r.rolcreaterole, r.rolreplication, r.rolbypassrls,
                    pg_get_userbyid(d.datdba),
                    EXISTS (SELECT 1 FROM pg_auth_members WHERE member = r.oid)
                FROM pg_roles r JOIN pg_database d ON d.datname = current_database()
                WHERE r.rolname = current_user
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                return new("Target refused", "Could not verify database ownership and role.");
            var serverVersion = reader.GetString(2);
            if (reader.GetString(0) != DevelopmentDatabaseTarget.Database
                || reader.GetString(1) != DevelopmentDatabaseTarget.Role
                || Enumerable.Range(3, 5).Any(reader.GetBoolean)
                || reader.GetString(8) != DevelopmentDatabaseTarget.Role || reader.GetBoolean(9))
                return new("Target refused", "Database ownership or role privileges do not match the isolated development target.");
            await reader.DisposeAsync();
            var known = db.Database.GetMigrations().ToArray();
            var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
            if (!known.SequenceEqual(ReviewedMigrations, StringComparer.Ordinal)
                || applied.Length == 0
                || applied.Length > known.Length
                || !applied.SequenceEqual(known.Take(applied.Length), StringComparer.Ordinal))
            {
                return new("Target refused",
                    "Migration history does not match the reviewed migrations in order. No schema was changed.");
            }

            return applied.Length == known.Length
                ? new("Ready",
                    "Connected using the restricted application role. All reviewed migrations are applied.",
                    serverVersion, true, true)
                : new("Migration pending",
                    $"Connection and role checks passed. Next reviewed migration: {known[applied.Length]}. No schema was changed.",
                    serverVersion, true);
        }
        catch (Exception exception) when (exception is NpgsqlException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            // Never return/log raw provider errors, which can contain sensitive values.
            return new("Unavailable", "The database check failed. Check the service and local credentials; no schema was changed.");
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    public async Task<int> RunCommandAsync(bool migrate)
    {
        var status = await InspectAsync();
        Console.WriteLine($"Database status: {status.State}. {status.Message}");
        if (!status.Connected) return 1;
        Console.WriteLine($"Verified target: {DevelopmentDatabaseTarget.Database}; role: {DevelopmentDatabaseTarget.Role}; server: {status.ServerVersion}.");
        if (!migrate || status.MigrationApplied) return 0;
        try
        {
            await db.Database.OpenConnectionAsync();
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            if (applied.Length == 0 || applied.Length >= ReviewedMigrations.Length
                || !applied.SequenceEqual(ReviewedMigrations.Take(applied.Length), StringComparer.Ordinal)
                || !db.Database.GetMigrations().SequenceEqual(ReviewedMigrations, StringComparer.Ordinal))
            {
                Console.Error.WriteLine("Migration refused: current history is outside the reviewed sequence.");
                return 1;
            }

            // Apply one explicitly reviewed target at a time and verify its expected starting schema.
            foreach (var target in ReviewedMigrations.Skip(applied.Length))
            {
                var previousCount = Array.IndexOf(ReviewedMigrations, target);
                if (!await HasExpectedSchemaAsync(previousCount))
                {
                    Console.Error.WriteLine("Migration refused: starting schema differs from the reviewed schema. Existing data was preserved.");
                    return 1;
                }
                Console.WriteLine($"Applying reviewed migration {target}.");
                await db.GetService<IMigrator>().MigrateAsync(target);
            }
            if (!(await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(ReviewedMigrations, StringComparer.Ordinal))
            {
                Console.Error.WriteLine("Migration verification failed: applied history differs from the reviewed sequence.");
                return 1;
            }
            Console.WriteLine("All reviewed migrations are applied.");
            return 0;
        }
        catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            Console.Error.WriteLine("Migration failed. No database was deleted or reset. Check local permissions and the setup guide.");
            return 1;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private async Task<bool> HasExpectedSchemaAsync(int appliedCount)
    {
        var expected = new HashSet<string>(StringComparer.Ordinal) { "public.__EFMigrationsHistory" };
        if (appliedCount >= 2)
            expected.UnionWith([
                "public.AspNetUsers", "public.AspNetRoles", "public.AspNetUserRoles", "public.AspNetUserClaims",
                "public.AspNetRoleClaims", "public.AspNetUserLogins", "public.AspNetUserTokens",
                "public.AspNetRoleClaims_Id_seq", "public.AspNetUserClaims_Id_seq"
            ]);
        if (appliedCount >= 3)
        {
            foreach (var table in new[] { "Appointments", "Departments", "Dispenses", "Doctors", "DoctorSchedules",
                "InvoiceLines", "Invoices", "LabOrders", "LaboratoryTests", "MedicalVisits", "MedicineBatches",
                "Medicines", "Patients", "Payments", "Prescriptions" })
            {
                expected.Add($"public.{table}");
                expected.Add($"public.{table}_Id_seq");
            }
        }
        if (appliedCount >= 4)
        {
            foreach (var table in new[] { "Admissions", "AuditEvents", "Employees", "PatientDocuments", "Attendance", "LeaveEntries" })
            {
                expected.Add($"public.{table}");
                expected.Add($"public.{table}_Id_seq");
            }
        }
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT n.nspname || '.' || c.relname, pg_get_userbyid(c.relowner) = current_user
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema')
              AND n.nspname NOT LIKE 'pg_toast%' AND n.nspname NOT LIKE 'pg_temp%'
              AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            if (!reader.GetBoolean(1) || !expected.Remove(reader.GetString(0))) return false;
        return expected.Count == 0;
    }
}


