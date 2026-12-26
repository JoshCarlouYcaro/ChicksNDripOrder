using System.Net;
using System.Text.Json;
using ChicksNDrip.Data;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace ChicksNDrip.Services;

public class PushService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PushService> _log;

    public PushService(IServiceScopeFactory scopes, ILogger<PushService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    /// <summary>Fire and forget. A failed push never blocks an order.</summary>
    public void NotifyNewOrder(string orderNumber, string customer, decimal total)
    {
        var title = "New online order";
        var body = orderNumber + " - " + customer + " - \u20B1" + total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
        _ = Task.Run(async () =>
        {
            try { await SendAllAsync(title, body); }
            catch (Exception ex) { _log.LogWarning(ex, "Push notification failed"); }
        });
    }

    /// <summary>Sends to every registered device and returns how many were delivered to the push service.</summary>
    public async Task<int> SendAllAsync(string title, string body)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();

        var subs = await db.DeviceSubscriptions.AsNoTracking().ToListAsync();
        if (subs.Count == 0) return 0;

        var (pub, priv, subject) = settings.GetVapid();
        var vapid = new VapidDetails(subject, pub, priv);
        var payload = JsonSerializer.Serialize(new { title, body, url = "/Pos?tab=online" });
        var client = new WebPushClient();

        var dead = new List<int>();
        var sent = 0;
        foreach (var s in subs)
        {
            try
            {
                var sub = new PushSubscription(s.Endpoint, s.P256dh, s.Auth);
                await client.SendNotificationAsync(sub, payload, vapid);
                sent++;
            }
            catch (WebPushException ex)
            {
                if (ex.StatusCode == HttpStatusCode.NotFound || ex.StatusCode == HttpStatusCode.Gone)
                    dead.Add(s.DeviceSubscriptionID);
                else
                    _log.LogWarning("Push to device {Id} failed: {Status}", s.DeviceSubscriptionID, ex.StatusCode);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Push to device {Id} failed", s.DeviceSubscriptionID);
            }
        }

        if (dead.Count > 0)
        {
            await db.DeviceSubscriptions.Where(d => dead.Contains(d.DeviceSubscriptionID)).ExecuteDeleteAsync();
        }
        return sent;
    }
}
