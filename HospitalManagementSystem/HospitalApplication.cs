using HospitalManagementSystem.Data;
using HospitalManagementSystem.Models;
using HospitalManagementSystem.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace HospitalManagementSystem;

public static class HospitalApplication
{
    public static WebApplication Create(WebApplicationOptions options, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(options);
        // Console logging works in VS Code without Windows Event Log permissions.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        configure?.Invoke(builder);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<AuditService>();
        builder.Services.AddScoped<AuditRouteFilter>();
        builder.Services.AddControllersWithViews(mvc =>
        {
            mvc.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            mvc.Filters.AddService<AuditRouteFilter>();
        });
        builder.Services.AddDbContext<ApplicationDbContext>(database =>
            database.UseNpgsql(builder.Configuration.GetConnectionString("HospitalDatabase")
                ?? DevelopmentDatabaseTarget.DesignConnection));
        builder.Services.AddScoped<DatabaseFoundation>();
        builder.Services.AddScoped<DevelopmentAdminSetup>();
        builder.Services.AddScoped<DevelopmentDemoAccountSetup>();
        builder.Services.AddScoped<IdentityRoleSetup>();
        builder.Services.AddScoped<StaffAccountService>();

        builder.Services.Configure<DataProtectionTokenProviderOptions>(token => token.TokenLifespan = TimeSpan.FromHours(1));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("password-recovery", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(15) }));
        });
        builder.Services
            .AddIdentity<ApplicationUser, IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();
        builder.Services.ConfigureApplicationCookie(cookie =>
        {
            cookie.LoginPath = "/Account/Login";
            cookie.AccessDeniedPath = "/Account/AccessDenied";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.ExpireTimeSpan = TimeSpan.FromMinutes(20);
            cookie.SlidingExpiration = false;
        });
        builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
        var app = builder.Build();
        // Always show a safe error page, including during development.
        app.UseExceptionHandler("/Home/Error");
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        if (!app.Environment.IsDevelopment() || builder.Configuration["ASPNETCORE_HTTPS_PORT"] is not null)
            app.UseHttpsRedirection();
        app.UseStatusCodePagesWithReExecute("/Home/Status", "?code={0}");
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; style-src 'self'; script-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
            await next();
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(AccountSecurity.RequirePasswordChangeAsync);
        app.MapGet("/health/live", () => Results.Ok("Live"));
        app.MapGet("/health/ready", async (ApplicationDbContext database, CancellationToken cancellationToken) =>
            await database.Database.CanConnectAsync(cancellationToken)
                ? Results.Ok("Ready") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
        // The password-change page needs public assets before authentication redirects apply.
        app.MapStaticAssets().ShortCircuit();
        app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}")
            .WithStaticAssets();
        return app;
    }
}
