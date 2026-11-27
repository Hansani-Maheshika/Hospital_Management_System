namespace HospitalManagementSystem.Services;

public static class HospitalTime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");
    public static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zone);
    public static DateTime Utc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone);
    public static DateOnly Today => DateOnly.FromDateTime(Local(DateTime.UtcNow));
    public static string Display(DateTime utc) => Local(utc).ToString("yyyy-MM-dd HH:mm");
    public static bool ValidMoney(decimal amount) =>
        amount >= 0 && amount <= 9999999999.99m && decimal.Round(amount, 2) == amount;
}
