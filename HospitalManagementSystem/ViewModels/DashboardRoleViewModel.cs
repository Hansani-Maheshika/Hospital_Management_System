namespace HospitalManagementSystem.ViewModels;

public class DashboardRoleViewModel
{
    public IReadOnlyList<DashboardSummary> Summaries { get; init; } = [];
    public PharmacyAlertSummary? PharmacyAlerts { get; init; }
    public string UserName { get; init; } = string.Empty;
    public IReadOnlyList<string> Roles { get; init; } = Array.Empty<string>();
}

public record DashboardSummary(string Label, string Value);
public record PharmacyAlertSummary(int LowStockCount, int ExpiryCount);
