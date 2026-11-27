using HospitalManagementSystem.Models;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HospitalManagementSystem.Services;

// The record describes a route attempt and its response, without submitted names or clinical data.
public class AuditRouteFilter(AuditService audit, ILogger<AuditRouteFilter> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (context.ActionDescriptor is not ControllerActionDescriptor route) return;
        var request = context.HttpContext.Request;
        var writes = HttpMethods.IsPost(request.Method);
        var sensitiveRead = route.ControllerName is "Visits" or "Documents" or "Laboratory" or "Billing"
            or "Admissions" or "Reports" or "Audit" or "Patients";
        if ((!writes && !sensitiveRead) || route.ControllerName == "Home") return;
        var reportedStatus = (executed.Result as Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)?.StatusCode;
        var outcome = executed.Exception is not null ? "Error" : reportedStatus is { } status ? $"HTTP {status}" : "Action returned";
        var entityId = long.TryParse(context.RouteData.Values["id"]?.ToString(), out var id) ? id.ToString() : "";
        try
        {
            await audit.RecordAsync($"{request.Method} {route.ActionName}", route.ControllerName, entityId, outcome);
        }
        catch (Exception error) when (error is Microsoft.EntityFrameworkCore.DbUpdateException or Npgsql.NpgsqlException
            or InvalidOperationException or TimeoutException)
        {
            logger.LogWarning("Could not persist audit metadata for {Controller}.{Action}.", route.ControllerName, route.ActionName);
        }
    }
}
