namespace HospitalManagementSystem.ViewModels;

public record AccountListItem(string Id, string UserName, bool IsActive, string Roles);

public class UserRolesViewModel
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public List<string> SelectedRoles { get; set; } = [];
}
