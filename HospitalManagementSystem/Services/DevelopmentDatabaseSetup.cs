using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace HospitalManagementSystem.Services;

/// <summary>
/// A one-time, local-only setup command. It never adopts, resets, or removes existing objects.
/// Run it in an interactive terminal; administrator credentials are never saved.
/// </summary>
public static class DevelopmentDatabaseSetup
{
    public const string DatabaseName = "hospital_management_dev";
    public const string RoleName = "hospital_management_app";
    private const string SecretKey = "ConnectionStrings:HospitalDatabase";

    public static async Task<int> RunAsync(string projectPath)
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Open your own VS Code PowerShell terminal and run --setup-database there. Password input must be interactive.");
            return 1;
        }

        var roleCreated = false;
        var databaseCreated = false;
        var secretSaved = false;
        try
        {
            projectPath = Path.GetFullPath(projectPath);
            if (Directory.Exists(projectPath))
                projectPath = Path.Combine(projectPath, "HospitalManagementSystem.csproj");
            if (!File.Exists(projectPath))
                throw new InvalidOperationException("The application project file was not found.");

            // Inspect only this application's local settings, without printing their contents.
            var localSettings = new ConfigurationBuilder()
                .AddUserSecrets(typeof(DevelopmentDatabaseSetup).Assembly, optional: true)
                .Build();
            if (!string.IsNullOrWhiteSpace(localSettings[SecretKey]) ||
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ConnectionStrings__HospitalDatabase")))
            {
                Console.Error.WriteLine("A HospitalDatabase connection is already configured. Setup stopped without changes. Use --check-database to inspect the dedicated target; do not overwrite existing credentials.");
                return 1;
            }

            Console.WriteLine("Local PostgreSQL setup: 127.0.0.1:5432.");
            Console.WriteLine($"Only the NEW database {DatabaseName} and NEW role {RoleName} may be created.");
            Console.Write("Existing PostgreSQL administrator username [postgres]: ");
            var administrator = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(administrator)) administrator = "postgres";
            Console.Write("Administrator password (hidden; Escape cancels): ");
            var administratorPassword = ReadHiddenPassword();
            if (administratorPassword.Length == 0)
            {
                Console.Error.WriteLine("No password entered. Nothing was changed.");
                return 1;
            }

            var adminOptions = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1", Port = 5432, Database = "postgres",
                Username = administrator, Password = administratorPassword,
                Timeout = 5, CommandTimeout = 15, Pooling = false,
                IncludeErrorDetail = false, PersistSecurityInfo = false,
                ApplicationName = "HospitalManagementSystem.LocalSetup"
            };
            await using var adminConnection = new NpgsqlConnection(adminOptions.ConnectionString);
            await adminConnection.OpenAsync();
            // The version is obtained only after an authenticated server connection.
            Console.WriteLine($"Authenticated PostgreSQL server version: {adminConnection.PostgreSqlVersion}.");

            await using (var privilegeCheck = new NpgsqlCommand("SELECT rolsuper FROM pg_roles WHERE rolname = current_user", adminConnection))
            {
                if (await privilegeCheck.ExecuteScalarAsync() is not true)
                {
                    Console.Error.WriteLine("This one-time helper needs an existing PostgreSQL superuser to assign a new database owner. The application role will be a non-superuser. Nothing was changed.");
                    return 1;
                }
            }
            await using (var conflictCheck = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @database) OR EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @role)", adminConnection))
            {
                conflictCheck.Parameters.AddWithValue("database", DatabaseName);
                conflictCheck.Parameters.AddWithValue("role", RoleName);
                if (await conflictCheck.ExecuteScalarAsync() is true)
                {
                    Console.Error.WriteLine("A dedicated database or role name already exists. Setup refused to reuse, reset, or modify it. Nothing was changed; investigate the conflict before proceeding.");
                    return 1;
                }
            }

            // A random password is kept in memory and User Secrets, never arguments or output.
            var applicationPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            var appOptions = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1", Port = 5432, Database = DatabaseName,
                Username = RoleName, Password = applicationPassword,
                Timeout = 5, CommandTimeout = 15,
                IncludeErrorDetail = false, PersistSecurityInfo = false,
                ApplicationName = "HospitalManagementSystem"
            };
            // Save before creating server objects, so a partial failure cannot lose the new login.
            if (!await SaveUserSecretAsync(projectPath, appOptions.ConnectionString))
            {
                Console.Error.WriteLine("User Secrets could not be saved. No database or role was created. Run this command from your normal VS Code terminal and check access to your user profile.");
                return 1;
            }
            secretSaved = true;

            // Send a SCRAM verifier instead of a plaintext password in the administrative SQL.
            var verifier = MakeScramVerifier(applicationPassword);
            await using (var createRole = new NpgsqlCommand(
                $"CREATE ROLE {RoleName} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '{verifier}'", adminConnection))
            {
                await createRole.ExecuteNonQueryAsync();
                roleCreated = true;
            }
            await using (var createDatabase = new NpgsqlCommand($"CREATE DATABASE {DatabaseName} OWNER {RoleName}", adminConnection))
            {
                await createDatabase.ExecuteNonQueryAsync();
                databaseCreated = true;
            }
            await using (var restrictDatabase = new NpgsqlCommand($"REVOKE ALL ON DATABASE {DatabaseName} FROM PUBLIC", adminConnection))
                await restrictDatabase.ExecuteNonQueryAsync();

            // Restrict only our newly created database; other project databases are untouched.
            adminOptions.Database = DatabaseName;
            await using (var ownDatabase = new NpgsqlConnection(adminOptions.ConnectionString))
            {
                await ownDatabase.OpenAsync();
                await using var restrictSchema = new NpgsqlCommand(
                    $"REVOKE ALL ON SCHEMA public FROM PUBLIC; GRANT USAGE, CREATE ON SCHEMA public TO {RoleName}", ownDatabase);
                await restrictSchema.ExecuteNonQueryAsync();
            }
            await using (var appConnection = new NpgsqlConnection(appOptions.ConnectionString))
            {
                await appConnection.OpenAsync();
                await using var verify = new NpgsqlCommand(
                    "SELECT current_database() = @database AND current_user = @role AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolreplication AND NOT rolbypassrls FROM pg_roles WHERE rolname = current_user", appConnection);
                verify.Parameters.AddWithValue("database", DatabaseName);
                verify.Parameters.AddWithValue("role", RoleName);
                if (await verify.ExecuteScalarAsync() is not true)
                    throw new InvalidOperationException("Dedicated application login verification failed.");
            }
            Console.WriteLine($"Created and verified database {DatabaseName} with non-superuser owner {RoleName}.");
            Console.WriteLine("The connection was saved in this project's .NET User Secrets, outside the repository. No password was displayed.");
            Console.WriteLine("No migration was applied. Next run --check-database, then the guarded --migrate-database command.");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Setup cancelled.");
            return 1;
        }
        catch (PostgresException exception)
        {
            Console.Error.WriteLine($"PostgreSQL setup failed (SQLSTATE {exception.SqlState}). Server details are withheld to protect credentials.");
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Local setup could not complete. Check the service, administrator login, and local User Secrets access. Details are withheld to protect credentials.");
        }
        Console.Error.WriteLine($"Created during this attempt: role={roleCreated}, database={databaseCreated}; local secret saved={secretSaved}.");
        Console.Error.WriteLine("No existing objects were deleted, reset, or adopted. If an object or secret was created, do not rerun blindly: inspect the dedicated names locally and use --check-database. Keep the saved secret for recovery.");
        return 1;
    }

    private static string ReadHiddenPassword()
    {
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
            {
                Console.WriteLine();
                throw new OperationCanceledException();
            }
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Length > 0) password.Length--;
            }
            else if (!char.IsControl(key.KeyChar)) password.Append(key.KeyChar);
        }
    }

    private static async Task<bool> SaveUserSecretAsync(string projectPath, string connection)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "user-secrets", "set", "--project", projectPath })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
        if (process is null) return false;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new Dictionary<string, string> { [SecretKey] = connection }));
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        // Never forward CLI output: an error might contain submitted secret material.
        await output;
        await error;
        return process.ExitCode == 0;
    }

    private static string MakeScramVerifier(string password)
    {
        const int iterations = 4096;
        var salt = RandomNumberGenerator.GetBytes(16);
        var saltedPassword = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
        var clientKey = HMACSHA256.HashData(saltedPassword, Encoding.UTF8.GetBytes("Client Key"));
        var storedKey = SHA256.HashData(clientKey);
        var serverKey = HMACSHA256.HashData(saltedPassword, Encoding.UTF8.GetBytes("Server Key"));
        return $"SCRAM-SHA-256${iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}";
    }
}
