namespace HospitalManagementSystem.ViewModels;

public record DatabaseStatusViewModel(string State, string Message,
    string? ServerVersion = null, bool Connected = false, bool MigrationApplied = false);
