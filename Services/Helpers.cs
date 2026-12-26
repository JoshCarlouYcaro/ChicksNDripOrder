using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using ChicksNDrip.Models;

namespace ChicksNDrip.Services;

public static class UserExtensions
{
    public static int UserId(this ClaimsPrincipal user)
    {
        var v = user.FindFirst("uid");
        return v != null && int.TryParse(v.Value, out var id) ? id : 0;
    }

    /// <summary>"username (ID n)" as stored in AuditLogs.PerformedBy.</summary>
    public static string AuditName(this ClaimsPrincipal user)
    {
        return (user.Identity != null && user.Identity.Name != null ? user.Identity.Name : "unknown") + " (ID " + user.UserId() + ")";
    }
}

public static class Audit
{
    private static readonly JsonSerializerOptions Opts = new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public static AuditLog Make(string table, string recordId, string action, object details, string by, string reason)
    {
        return new AuditLog
        {
            TableName = table,
            RecordID = recordId,
            Action = action,
            OldValues = JsonSerializer.Serialize(details, Opts),
            PerformedBy = by,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : (reason.Trim().Length > 500 ? reason.Trim().Substring(0, 500) : reason.Trim()),
            Timestamp = AppClock.Now
        };
    }
}

public static class Fmt
{
    public static string Money(decimal v)
    {
        return "\u20B1" + v.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string Clip(string s, int max)
    {
        if (s == null) return null;
        s = s.Trim();
        return s.Length > max ? s.Substring(0, max) : s;
    }
}
