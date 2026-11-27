using System.Security.Cryptography;
using HospitalManagementSystem;
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

internal static class DemoAccountVerification
{
    public static async Task RunAsync()
    {
        // This owner and port belong exclusively to the verification cluster.
        var target = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = 55439, Database = "postgres",
            Username = "hms_test_owner", Timeout = 5, CommandTimeout = 15
        };
        var databaseName = "hms_demo_accounts_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(target.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                $"""CREATE DATABASE "{databaseName}" OWNER hms_staff_test_app""", connection);
            await command.ExecuteNonQueryAsync();
        }

        target.Database = databaseName;
        target.Username = "hms_staff_test_app";
        await using var app = HospitalApplication.Create(new WebApplicationOptions
        {
            ApplicationName = typeof(HospitalApplication).Assembly.GetName().Name,
            EnvironmentName = "Development"
        }, builder =>
        {
            builder.Configuration["ConnectionStrings:HospitalDatabase"] = target.ConnectionString;
            builder.Logging.ClearProviders();
        });
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var setup = scope.ServiceProvider.GetRequiredService<DevelopmentDemoAccountSetup>();
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var messages = new List<string>();

        await using (var connection = new NpgsqlConnection(target.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("SELECT current_database(), current_user", connection);
            await using var reader = await command.ExecuteReaderAsync();
            Check(await reader.ReadAsync() && reader.GetString(0) == databaseName && reader.GetString(1) == target.Username,
                "Verified the isolated PostgreSQL database and login");
        }

        var wrongTarget = await scope.ServiceProvider.GetRequiredService<DatabaseFoundation>().InspectAsync();
        Check(wrongTarget.State == "Target refused", "Normal command guard refuses the isolated name and port");
        await db.Database.MigrateAsync();
        Check(await scope.ServiceProvider.GetRequiredService<IdentityRoleSetup>().EnsureAsync(), "Identity roles are available");
        var administrator = await CreateFixture("dev.admin", HospitalRoles.Administrator);
        var adminHash = administrator.PasswordHash;
        var wrongRole = await CreateFixture("demo.lab01", HospitalRoles.Nurse);
        var noRole = await CreateFixture("demo.nurse01", null);

        // Inject a PostgreSQL failure on the last step of one account transaction.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION reject_demo_accountant() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Id" = NEW."UserId"
                           AND "UserName" = 'demo.accounts01') THEN
                    RAISE EXCEPTION 'Verification fixture rejects assignment';
                END IF;
                RETURN NEW;
            END; $$;
            CREATE TRIGGER reject_demo_accountant BEFORE INSERT ON "AspNetUserRoles"
            FOR EACH ROW EXECUTE FUNCTION reject_demo_accountant();
            """);

        var prompted = new List<string>();
        Check(await setup.SeedAsync(username =>
        {
            prompted.Add(username);
            return username == "demo.pharmacy01" ? password[..1] : password;
        }, messages.Add) == 1, "Role conflicts, validation and assignment failure return a review result");
        foreach (var message in messages) Console.WriteLine(message);
        Check(prompted.SequenceEqual(new[] { "demo.reception01", "demo.doctor01", "demo.pharmacy01", "demo.accounts01" }),
            "Only missing usernames prompt for a password");
        Check(!await db.Users.AnyAsync(user => user.UserName == "demo.accounts01" || user.UserName == "demo.pharmacy01"),
            "A rejected role assignment and an invalid password leave no partial account");
        var doctor = await users.FindByNameAsync("demo.doctor01");
        Check(doctor is not null && await db.Doctors.AnyAsync(profile => profile.UserId == doctor.Id
            && profile.Name == "Ravi Silva" && profile.Department.Name == "Demo Outpatient"), "Doctor login links to Ravi Silva");
        var receptionist = await users.FindByNameAsync("demo.reception01");
        Check(receptionist is not null && await users.CheckPasswordAsync(receptionist, password), "Identity validates the saved password hash");
        var passwordHash = receptionist!.PasswordHash;

        await db.Database.ExecuteSqlRawAsync("""
            DROP TRIGGER reject_demo_accountant ON "AspNetUserRoles";
            DROP FUNCTION reject_demo_accountant();
            """);
        messages.Clear();
        Check(await setup.SeedAsync(_ => password, messages.Add) == 1, "A rerun can create the remaining users while conflicts stay visible");
        foreach (var message in messages) Console.WriteLine(message);
        Check(await users.IsInRoleAsync((await users.FindByNameAsync("demo.accounts01"))!, HospitalRoles.Accountant)
            && await users.IsInRoleAsync((await users.FindByNameAsync("demo.pharmacy01"))!, HospitalRoles.Pharmacist),
            "Retried accounts have their intended roles");

        messages.Clear();
        Check(await setup.SeedAsync(_ => throw new InvalidOperationException("Unexpected prompt"), messages.Add) == 1,
            "A repeat run needs no passwords and reports the two unresolved conflicts");
        Check(messages.Count(message => message.StartsWith("Skipped: demo.", StringComparison.Ordinal)) == 5
            && messages.Count(message => message.StartsWith("Needs review:", StringComparison.Ordinal)) == 2,
            "Repeat output distinguishes skipped accounts, their profile, and conflicts");
        db.ChangeTracker.Clear();
        Check((await users.FindByNameAsync("demo.reception01"))!.PasswordHash == passwordHash
            && (await users.FindByNameAsync("dev.admin"))!.PasswordHash == adminHash
            && await users.IsInRoleAsync(administrator, HospitalRoles.Administrator)
            && await users.IsInRoleAsync(wrongRole, HospitalRoles.Nurse)
            && (await users.GetRolesAsync(noRole)).Count == 0, "Existing accounts, passwords and permissions are preserved");
        Check(await db.Doctors.CountAsync() == 1 && await db.Departments.CountAsync() == 1,
            "Reruns do not duplicate the profile or department");
        Check((await users.SetUserNameAsync(wrongRole, "fixture.wrong-role")).Succeeded
            && (await users.SetUserNameAsync(noRole, "fixture.no-role")).Succeeded,
            "Only the isolated fixtures are moved aside for the clean-success check");
        messages.Clear();
        Check(await setup.SeedAsync(_ => password, messages.Add) == 0, "All six intended usernames can be provisioned");
        foreach (var message in messages.Where(message => message.StartsWith("Created:", StringComparison.Ordinal)))
            Console.WriteLine(message);
        messages.Clear();
        Check(await setup.SeedAsync(_ => throw new InvalidOperationException("Unexpected prompt"), messages.Add) == 0
            && messages.Count(message => message.StartsWith("Skipped: demo.", StringComparison.Ordinal)) == 7,
            "Successful rerun skips all six accounts and their existing profile");
        Console.WriteLine("PASS: isolated demo account verification.");

        async Task<ApplicationUser> CreateFixture(string name, string? role)
        {
            var user = new ApplicationUser { UserName = name };
            Check((await users.CreateAsync(user, password)).Succeeded, "Fictional fixture created: " + name);
            if (role is not null) Check((await users.AddToRoleAsync(user, role)).Succeeded, "Fixture role assigned: " + role);
            return user;
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        Console.WriteLine("PASS: " + description);
    }
}

