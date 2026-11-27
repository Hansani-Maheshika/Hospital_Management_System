using Npgsql;

namespace HospitalManagementSystem.Data;

public static class DevelopmentDatabaseTarget
{
    public const string Database = "hospital_management_dev";
    public const string Role = "hospital_management_app";
    // No password: this is for model scaffolding only, never migration application.
    public const string DesignConnection =
        "Host=127.0.0.1;Port=5432;Database=hospital_management_dev;Username=hospital_management_app;Timeout=5;Command Timeout=10";

    public static bool IsExpected(string connection)
    {
        try
        {
            var value = new NpgsqlConnectionStringBuilder(connection);
            return value.Host == "127.0.0.1" && value.Port == 5432
                && value.Database == Database && value.Username == Role
                && !string.IsNullOrWhiteSpace(value.Password)
                && !value.IncludeErrorDetail && !value.LogParameters;
        }
        catch (ArgumentException) { return false; }
    }
}
