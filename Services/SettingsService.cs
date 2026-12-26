using System.Globalization;
using ChicksNDrip.Data;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace ChicksNDrip.Services;

public class SettingsService
{
    public const string OnlineEnabledKey = "online.enabled";
    public const string DeliveryFeeKey = "online.deliveryFee";
    public const string GcashNumberKey = "gcash.number";
    public const string GcashNameKey = "gcash.name";
    public const string VapidPublicKey = "vapid.public";
    public const string VapidPrivateKey = "vapid.private";

    private readonly AppDbContext _db;

    public SettingsService(AppDbContext db)
    {
        _db = db;
    }

    public string Get(string key, string fallback = null)
    {
        var row = _db.AppSettings.AsNoTracking().FirstOrDefault(s => s.Key == key);
        if (row == null || row.Value == null) return fallback;
        return row.Value;
    }

    public void Set(string key, string value)
    {
        var row = _db.AppSettings.FirstOrDefault(s => s.Key == key);
        if (row == null)
        {
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value });
        }
        else
        {
            row.Value = value;
        }
        _db.SaveChanges();
    }

    public bool OnlineEnabled => Get(OnlineEnabledKey, "true") != "false";

    public decimal DeliveryFee
    {
        get
        {
            var raw = Get(DeliveryFeeKey, "0");
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0) return v;
            return 0m;
        }
    }

    public string GcashNumber => Get(GcashNumberKey, "") ?? "";
    public string GcashName => Get(GcashNameKey, "") ?? "";

    /// <summary>VAPID keys come from env vars when present, otherwise generated once and stored.</summary>
    public (string publicKey, string privateKey, string subject) GetVapid()
    {
        var subject = Environment.GetEnvironmentVariable("VAPID_SUBJECT");
        if (string.IsNullOrWhiteSpace(subject)) subject = "mailto:admin@chicksndrip.local";

        var envPub = Environment.GetEnvironmentVariable("VAPID_PUBLIC_KEY");
        var envPriv = Environment.GetEnvironmentVariable("VAPID_PRIVATE_KEY");
        if (!string.IsNullOrWhiteSpace(envPub) && !string.IsNullOrWhiteSpace(envPriv))
            return (envPub.Trim(), envPriv.Trim(), subject);

        var pub = Get(VapidPublicKey);
        var priv = Get(VapidPrivateKey);
        if (string.IsNullOrWhiteSpace(pub) || string.IsNullOrWhiteSpace(priv))
        {
            var keys = VapidHelper.GenerateVapidKeys();
            pub = keys.PublicKey;
            priv = keys.PrivateKey;
            Set(VapidPublicKey, pub);
            Set(VapidPrivateKey, priv);
        }
        return (pub, priv, subject);
    }
}
