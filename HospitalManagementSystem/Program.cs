using HospitalManagementSystem;
using HospitalManagementSystem.Services;
using Microsoft.EntityFrameworkCore;

var app = HospitalApplication.Create(new WebApplicationOptions { Args = args });
if (args.Contains("--seed-demo-accounts"))
{
    await using var scope = app.Services.CreateAsyncScope();
    return await scope.ServiceProvider.GetRequiredService<DevelopmentDemoAccountSetup>().RunAsync();
}

// Repeatable setup adds staff role definitions only; existing users are untouched.
if (args.Contains("--setup-staff-roles"))
{
    if (!app.Environment.IsDevelopment())
    {
        Console.WriteLine("Staff-role setup is available only in Development.");
        return 1;
    }
    await using var scope = app.Services.CreateAsyncScope();
    var foundation = scope.ServiceProvider.GetRequiredService<DatabaseFoundation>();
    var status = await foundation.InspectAsync();
    if (!status.Connected || !status.MigrationApplied)
    {
        Console.WriteLine("Staff-role setup stopped: database must be Ready.");
        return 1;
    }
    try
    {
        if (!await scope.ServiceProvider.GetRequiredService<IdentityRoleSetup>().EnsureStaffRolesAsync())
        {
            Console.WriteLine("Staff-role setup did not complete. Existing users and roles were preserved.");
            return 1;
        }
        Console.WriteLine("Six staff roles are available. Existing users, roles and memberships were preserved.");
        return 0;
    }
    catch (Exception error) when (error is DbUpdateException or Npgsql.NpgsqlException
        or InvalidOperationException or TimeoutException)
    {
        Console.WriteLine("Staff-role setup failed. Check the database; no users were reset.");
        return 1;
    }
}
if (args.Contains("--setup-admin"))
{
    await using var scope = app.Services.CreateAsyncScope();

    var adminSetup = scope.ServiceProvider
        .GetRequiredService<DevelopmentAdminSetup>();

    return await adminSetup.RunAsync();
}

// These are explicit local commands, not web endpoints or startup migrations.
var databaseCommands = new[] { "--setup-database", "--check-database", "--migrate-database" };
var command = args.FirstOrDefault(argument => databaseCommands.Contains(argument));
if (command is not null)
{
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine("Database setup commands are available only in Development.");
        return 1;
    }
    if (command == "--setup-database")
        return await DevelopmentDatabaseSetup.RunAsync(Path.Combine(app.Environment.ContentRootPath, "HospitalManagementSystem.csproj"));
    await using var scope = app.Services.CreateAsyncScope();
    var foundation = scope.ServiceProvider.GetRequiredService<DatabaseFoundation>();
    return await foundation.RunCommandAsync(command == "--migrate-database");
}

await app.RunAsync();
return 0;




