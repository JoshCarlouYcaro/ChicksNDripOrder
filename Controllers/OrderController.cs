using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using System.Text.RegularExpressions;
using ChicksNDrip.Data;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public class PlaceOrderReq
{
    public string Name { get; set; }
    public string Phone { get; set; }
    public string Address { get; set; }
    public string Notes { get; set; }
    /// <summary>"Cash" or "Online".</summary>
    public string PaymentMethod { get; set; }
    public int? PaymentAccountId { get; set; }
    public decimal? CashAmount { get; set; }
    public string Reference { get; set; }
    public List<LineReq> Lines { get; set; }
}

[AllowAnonymous]
public class OrderController : Controller
{
    private static readonly Regex PhoneRx = new Regex(@"^\+?[0-9]{10,13}$", RegexOptions.Compiled);
    private static readonly Regex TokenRx = new Regex(@"^[0-9a-f]{32}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly CatalogService _catalog;
    private readonly OrderService _orders;
    private readonly SettingsService _settings;
    private readonly PushService _push;
    private readonly PaymentFiles _payFiles;
    private readonly IAntiforgery _antiforgery;

    public OrderController(AppDbContext db, CatalogService catalog, OrderService orders, SettingsService settings, PushService push, PaymentFiles payFiles, IAntiforgery antiforgery)
    {
        _payFiles = payFiles;
        _antiforgery = antiforgery;
        _db = db;
        _catalog = catalog;
        _orders = orders;
        _settings = settings;
        _push = push;
    }

    [HttpGet]
    public IActionResult Index()
    {
        return View();
    }

    [HttpGet]
    public IActionResult Menu()
    {
        return Json(_catalog.BuildMenu(false));
    }

    [HttpPost]
    [IgnoreAntiforgeryToken]
    [EnableRateLimiting("place-order")]
    public async Task<IActionResult> Place([FromForm] string payload, IFormFile receipt)
    {
        // Validated by hand so a failure comes back as a readable message instead of an empty 400.
        try { await _antiforgery.ValidateRequestAsync(HttpContext); }
        catch (AntiforgeryValidationException)
        {
            return BadRequest(new { error = "Your session expired. Please refresh the page and try again." });
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is IOException)
        {
            return BadRequest(new { error = "The upload could not be read. Please use a smaller JPG or PNG (max 5 MB) and try again." });
        }

        PlaceOrderReq req = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(payload))
                req = JsonSerializer.Deserialize<PlaceOrderReq>(payload, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException) { }
        if (req == null) return BadRequest(new { error = "Invalid request." });
        if (!_settings.OnlineEnabled) return BadRequest(new { error = "Online ordering is closed right now. Please try again later." });

        var name = Fmt.Clip(req.Name, 60);
        if (string.IsNullOrWhiteSpace(name) || name.Length < 2) return BadRequest(new { error = "Please enter your name." });

        var phone = (req.Phone ?? "").Replace(" ", "").Replace("-", "").Trim();
        if (!PhoneRx.IsMatch(phone)) return BadRequest(new { error = "Please enter a valid mobile number (10 to 13 digits)." });

        var address = Fmt.Clip(req.Address, 250);
        if (string.IsNullOrWhiteSpace(address) || address.Length < 5) return BadRequest(new { error = "Please enter your delivery address (block and lot)." });

        var notes = Fmt.Clip(req.Notes, 300);
        if (string.IsNullOrWhiteSpace(notes)) notes = null;

        if (req.PaymentMethod != "Cash" && req.PaymentMethod != "Online")
            return BadRequest(new { error = "Please choose how you will pay." });

        PaymentAccount account = null;
        string receiptExt = null;
        if (req.PaymentMethod == "Online")
        {
            if (!req.PaymentAccountId.HasValue) return BadRequest(new { error = "Please choose a GCash or bank account to pay to." });
            var accId = req.PaymentAccountId.Value;
            account = _db.PaymentAccounts.AsNoTracking().FirstOrDefault(a => a.PaymentAccountID == accId && a.IsActive);
            if (account == null) return BadRequest(new { error = "That payment option is no longer available. Please choose another." });
            if (receipt == null || receipt.Length == 0) return BadRequest(new { error = "Please upload a screenshot or photo of your payment receipt." });
            var receiptError = ImageValidator.Check(receipt, out receiptExt);
            if (receiptError != null) return BadRequest(new { error = receiptError });
        }

        var built = _orders.BuildLines(req.Lines, 50);
        if (built.Error != null) return BadRequest(new { error = built.Error });

        var fee = _settings.DeliveryFee;
        var subtotal = Math.Round(built.Subtotal, 2, MidpointRounding.AwayFromZero);
        var total = subtotal + fee;

        decimal tendered = 0m;
        decimal change = 0m;
        string reference = null;
        if (req.PaymentMethod == "Cash")
        {
            if (!req.CashAmount.HasValue) return BadRequest(new { error = "Please tell us how much you will pay the rider." });
            tendered = Math.Round(req.CashAmount.Value, 2, MidpointRounding.AwayFromZero);
            if (tendered < total) return BadRequest(new { error = "The cash amount must be at least the total of " + Fmt.Money(total) + "." });
            if (tendered > 100000m) return BadRequest(new { error = "The cash amount is too large." });
            change = tendered - total;
        }
        else
        {
            reference = Fmt.Clip(req.Reference, 60);
            if (string.IsNullOrWhiteSpace(reference)) reference = null;
            tendered = total;
        }

        string receiptPath = null;
        if (account != null)
        {
            try { receiptPath = await _payFiles.SaveAsync(receipt, receiptExt, "rc-"); }
            catch (IOException) { return BadRequest(new { error = "Your receipt could not be saved. Please try again." }); }
        }

        var now = AppClock.Now;
        var order = new Order
        {
            OrderDate = now,
            OrderType = "Delivery",
            DiscountType = "None",
            DiscountAmount = 0m,
            DeliveryFee = fee,
            PaymentMethod = account == null ? "Cash" : account.Kind,
            BankName = account != null && account.Kind == "Online Bank" ? account.Label : null,
            ReceiptPath = receiptPath,
            IsTest = built.Lines.Any(l => l.Product.IsTest),
            TotalAmount = total,
            TotalCost = Math.Round(built.Cost, 2, MidpointRounding.AwayFromZero),
            CashTendered = tendered,
            ChangeAmount = change,
            Status = OrderStatus.Pending,
            Source = "Online",
            FulfillmentStatus = Fulfillment.Waiting,
            CustomerName = name,
            CustomerPhone = phone,
            DeliveryAddress = address,
            CustomerNotes = notes,
            PaymentReference = reference,
            PublicToken = TokenGenerator.Hex32(),
            StatusUpdatedAt = now
        };

        var err = _orders.CreateOrder(order, built.Lines, "ON-");
        if (err != null)
        {
            _payFiles.Delete(receiptPath);
            return BadRequest(new { error = err });
        }

        _push.NotifyNewOrder(order.OrderNumber, name, total);
        return Json(new { orderNumber = order.OrderNumber, token = order.PublicToken, total });
    }

    [HttpGet("Order/Track/{token}")]
    public IActionResult Track(string token)
    {
        if (string.IsNullOrEmpty(token) || !TokenRx.IsMatch(token)) return NotFound();
        var order = _db.Orders.AsNoTracking().Include(o => o.Items).ThenInclude(i => i.Product)
            .FirstOrDefault(o => o.PublicToken == token);
        if (order == null) return NotFound();
        return View(order);
    }

    [HttpGet("Order/Status/{token}")]
    public IActionResult Status(string token)
    {
        if (string.IsNullOrEmpty(token) || !TokenRx.IsMatch(token)) return NotFound();
        var o = _db.Orders.AsNoTracking().Where(x => x.PublicToken == token)
            .Select(x => new { x.OrderNumber, x.Status, x.FulfillmentStatus }).FirstOrDefault();
        if (o == null) return NotFound();
        return Json(new { orderNumber = o.OrderNumber, status = o.Status, fulfillment = o.FulfillmentStatus });
    }
}
