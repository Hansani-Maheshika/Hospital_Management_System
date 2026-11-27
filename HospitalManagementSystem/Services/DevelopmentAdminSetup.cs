
using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HospitalManagementSystem.Services;

public class DevelopmentAdminSetup
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _db;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IWebHostEnvironment _environment;
    private readonly DatabaseFoundation _foundation;

   public DevelopmentAdminSetup(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IWebHostEnvironment environment,
    DatabaseFoundation foundation,
    ApplicationDbContext db)
{
    _userManager = userManager;
    _roleManager = roleManager;
    _environment = environment;
    _foundation = foundation;
    _db = db;
}

    public async Task<int> RunAsync()
    {
        if (!_environment.IsDevelopment())
        {
            Console.WriteLine(
                "Admin setup is available only in Development.");
            return 1;
        }

        var status = await _foundation.InspectAsync();

        if (!status.Connected || !status.MigrationApplied)
        {
            Console.WriteLine(
                "Admin setup stopped: database must be Ready.");
            return 1;
        }

        if (await _userManager.Users.AnyAsync())
        {
            Console.WriteLine(
                "Admin setup stopped: user accounts already exist.");
            return 1;
        }
if (Console.IsInputRedirected)
{
    Console.WriteLine("Run this command in an interactive terminal.");
    return 1;
}

Console.Write("Administrator username: ");
var username = Console.ReadLine()?.Trim();

if (string.IsNullOrWhiteSpace(username))
{
    Console.WriteLine("Username is required.");
    return 1;
}

Console.Write("Password (hidden): ");
var password = TerminalPassword.Read();

Console.Write("Confirm password (hidden): ");
var confirmation = TerminalPassword.Read();

if (password != confirmation)
{
    Console.WriteLine("Passwords do not match. Nothing was created.");
    return 1;
}




try
{
    await using var transaction =
        await _db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable);

    // Check again inside the transaction.
    if (await _userManager.Users.AnyAsync())
    {
        Console.WriteLine("User accounts already exist. Setup stopped.");
        return 1;
    }

    const string adminRole = "Administrator";

    if (!await _roleManager.RoleExistsAsync(adminRole))
    {
        var roleResult = await _roleManager.CreateAsync(
            new IdentityRole(adminRole));

        if (!roleResult.Succeeded)
        {
            Console.WriteLine("Administrator role creation failed.");
            return 1;
        }
    }

    var user = new ApplicationUser
    {
        UserName = username
    };

    var userResult = await _userManager.CreateAsync(user, password);

    if (!userResult.Succeeded)
    {
        foreach (var error in userResult.Errors)
            Console.WriteLine($"Account creation failed: {error.Code}");

        return 1;
    }

    var membershipResult =
        await _userManager.AddToRoleAsync(user, adminRole);

    if (!membershipResult.Succeeded)
    {
        Console.WriteLine("Role assignment failed. Changes rolled back.");
        return 1;
    }

    await transaction.CommitAsync();

    Console.WriteLine("Administrator account created successfully.");
    return 0;
}
catch (Exception exception) when (
    exception is DbUpdateException
        or Npgsql.NpgsqlException
        or InvalidOperationException
        or TimeoutException)
{
    Console.WriteLine(
        "Setup failed. Check database status before trying again.");
    return 1;
}
    }
}
