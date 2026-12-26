namespace ChicksNDrip.Services;

/// <summary>
/// Business clock. All stored timestamps are Manila local time (DateTime.Kind = Unspecified).
/// </summary>
public static class AppClock
{
    private static readonly TimeZoneInfo Zone = ResolveZone();

    private static TimeZoneInfo ResolveZone()
    {
        var names = new List<string>();
        var env = Environment.GetEnvironmentVariable("APP_TIMEZONE");
        if (!string.IsNullOrWhiteSpace(env)) names.Add(env.Trim());
        names.Add("Asia/Manila");
        names.Add("Singapore Standard Time");
        foreach (var n in names)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(n); }
            catch (Exception) { }
        }
        return TimeZoneInfo.Local;
    }

    public static DateTime Now
    {
        get
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);
            return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        }
    }

    public static DateTime Today => Now.Date;
}
