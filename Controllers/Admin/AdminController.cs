using ChicksNDrip.Data;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

[Authorize(Roles = "Admin")]
public partial class AdminController : Controller
{
    private readonly AppDbContext _db;
    private readonly CatalogService _catalog;
    private readonly OrderService _orders;
    private readonly ReportService _reports;
    private readonly SettingsService _settings;
    private readonly PushService _push;
    private readonly IImageStore _images;
    private readonly PaymentFiles _payFiles;

    public AdminController(AppDbContext db, CatalogService catalog, OrderService orders, ReportService reports,
        SettingsService settings, PushService push, IImageStore images, PaymentFiles payFiles)
    {
        _db = db;
        _catalog = catalog;
        _orders = orders;
        _reports = reports;
        _settings = settings;
        _push = push;
        _images = images;
        _payFiles = payFiles;
    }

    public IActionResult Index()
    {
        return RedirectToAction("Dashboard");
    }

    private static decimal R2(decimal v)
    {
        return Math.Round(v, 2, MidpointRounding.AwayFromZero);
    }

    private IActionResult Back(string returnUrl, string action)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return RedirectToAction(action);
    }

    private void Ok(string message)
    {
        TempData["ok"] = message;
    }

    private void Err(string message)
    {
        TempData["err"] = message;
    }

    /// <summary>Parses a yyyy-MM-dd value; returns fallback when empty or invalid.</summary>
    private static DateTime ParseDate(string value, DateTime fallback)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d))
            return d.Date;
        return fallback;
    }
}
