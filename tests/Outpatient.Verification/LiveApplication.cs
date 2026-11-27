using System.Net;
using HospitalManagementSystem;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal sealed class LiveApplication(WebApplication app, Uri address) : IAsyncDisposable
{
    public static async Task<LiveApplication> StartAsync(string isolatedConnection)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../HospitalManagementSystem"));
        var app = HospitalApplication.Create(new WebApplicationOptions
        {
            ApplicationName = typeof(HospitalApplication).Assembly.GetName().Name,
            EnvironmentName = "Development",
            ContentRootPath = root
        }, builder =>
        {
            builder.Configuration["ConnectionStrings:HospitalDatabase"] = isolatedConnection;
            builder.Configuration["ASPNETCORE_HTTPS_PORT"] = null;
            builder.Logging.ClearProviders();
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            builder.Services.PostConfigure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme, options =>
            {
                if (options.Cookie.SecurePolicy != CookieSecurePolicy.Always ||
                    options.ExpireTimeSpan != TimeSpan.FromMinutes(20) || options.SlidingExpiration)
                    throw new InvalidOperationException("The application's secure cookie or session expiry configuration changed.");

                // The sandbox lacks Schannel credentials for TLS. Only this isolated loopback host relaxes Secure.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            });
        });
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new LiveApplication(app, new Uri(address));
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            CookieContainer = new CookieContainer()
        };
        return new HttpClient(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(20) };
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
}
