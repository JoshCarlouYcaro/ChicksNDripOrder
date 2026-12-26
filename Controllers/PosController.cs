using ChicksNDrip.Data;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public class ToggleReq
{
    public int ProductId { get; set; }
}

public class CheckoutReq
{
    public string OrderType { get; set; }
    public string Discount { get; set; }
    public decimal? DeliveryFee { get; set; }
    public string PaymentMethod { get; set; }
    public string BankName { get; set; }
    public decimal? CashReceived { get; set; }
    public List<LineReq> Lines { get; set; }
}

public class StatusReq
{
    public int OrderId { get; set; }
    public string Status { get; set; }
}

public class PushSubReq
{
    public string Endpoint { get; set; }
    public PushKeys Keys { get; set; }
}

public class PushKeys
{
    public string P256dh { get; set; }
    public string Auth { get; set; }
}

[Authorize(Roles = "Cashier,Admin")]
public class PosController : Controller
{
    private readonly AppDbContext _db;
    private readonly CatalogService _catalog;
    private readonly OrderService _orders;
    private readonly SettingsService _settings;

    public PosController(AppDbContext db, CatalogService catalog, OrderService orders, SettingsService settings)
    {
        _db = db;
        _catalog = catalog;
        _orders = orders;
        _settings = settings;
    }

    private static decimal R2(decimal v)
    {
        return Math.Round(v, 2, MidpointRounding.AwayFromZero);
    }

    [HttpGet]
    public IActionResult Index(string tab)
    {
        ViewBag.Tab = string.Equals(tab, "online", StringComparison.OrdinalIgnoreCase) ? "online" : "manual";
        return View();
    }

    [HttpGet]
    public IActionResult Menu()
    {
        return Json(_catalog.BuildMenu(true));
    }

    [HttpPost]
    public IActionResult ToggleAvailability([FromBody] ToggleReq req)
    {
        if (req == null) return BadRequest(new { error = "Invalid request." });
        var p = _db.Products.FirstOrDefault(x => x.ProductID == req.ProductId);
        if (p == null) return NotFound(new { error = "Product not found." });
        p.IsAvailable = !p.IsAvailable;
        _db.SaveChanges();
        return Json(new { ok = true, isAvailable = p.IsAvailable });
    }

    [HttpPost]
    public IActionResult Checkout([FromBody] CheckoutReq req)
    {
        if (req == null) return BadRequest(new { error = "Invalid request." });

        var orderType = req.OrderType == "Take-Out" ? "Take-Out" : "Dine-In";
        var built = _orders.BuildLines(req.Lines, 100);
        if (built.Error != null) return BadRequest(new { error = built.Error });

        var subtotal = R2(built.Subtotal);
        var discountType = req.Discount == "PWD" ? "PWD" : req.Discount == "Senior" ? "Senior" : "None";
        var discount = discountType == "None" ? 0m : R2(subtotal * 0.20m);
        var fee = req.DeliveryFee.HasValue ? R2(Math.Min(Math.Max(req.DeliveryFee.Value, 0m), 5000m)) : 0m;
        var total = R2(subtotal - discount + fee);

        string method;
        switch (req.PaymentMethod)
        {
            case "GCash": method = "GCash"; break;
            case "Online Bank": method = "Online Bank"; break;
            default: method = "Cash"; break;
        }

        string bank = null;
        if (method == "Online Bank")
        {
            bank = Fmt.Clip(req.BankName, 60);
            if (string.IsNullOrWhiteSpace(bank)) return BadRequest(new { error = "Please enter the bank name." });
        }

        decimal tendered;
        decimal change;
        if (method == "Cash")
        {
            tendered = R2(req.CashReceived ?? 0m);
            if (tendered < total) return BadRequest(new { error = "Cash received is less than the total." });
            if (tendered > 1000000m) return BadRequest(new { error = "Cash received is too large." });
            change = R2(tendered - total);
        }
        else
        {
            tendered = total;
            change = 0m;
        }

        var now = AppClock.Now;
        var order = new Order
        {
            OrderDate = now,
            OrderType = orderType,
            DiscountType = discountType,
            DiscountAmount = discount,
            DeliveryFee = fee,
            PaymentMethod = method,
            BankName = bank,
            IsTest = built.Lines.Any(l => l.Product.IsTest),
            TotalAmount = total,
            TotalCost = R2(built.Cost),
            CashTendered = tendered,
            ChangeAmount = change,
            CashierID = User.UserId() > 0 ? (int?)User.UserId() : null,
            Status = OrderStatus.Completed,
            Source = "POS",
            StatusUpdatedAt = now
        };

        var err = _orders.CreateOrder(order, built.Lines, "CND-");
        if (err != null) return BadRequest(new { error = err });

        var receipt = new
        {
            shop = "Chicks N' Drip",
            orderNumber = order.OrderNumber,
            date = now.ToString("yyyy-MM-dd HH:mm"),
            cashier = User.Identity.Name,
            orderType,
            lines = built.Lines.Select(l => new
            {
                qty = l.Quantity,
                name = l.Product.Label,
                size = l.Size != null ? l.Size.Label : null,
                unitPrice = l.UnitPrice,
                subtotal = R2(l.UnitPrice * l.Quantity)
            }).ToList(),
            subtotal,
            discountType,
            discount,
            deliveryFee = fee,
            total,
            paymentMethod = method,
            bankName = bank,
            cash = method == "Cash" ? (decimal?)tendered : null,
            change = method == "Cash" ? (decimal?)change : null,
            isTest = order.IsTest
        };
        return Json(new { ok = true, receipt });
    }

    // ------------------------------------------------------------ online orders queue
    [HttpGet]
    public IActionResult OnlineOrders(string view)
    {
        var active = _db.Orders.AsNoTracking()
            .Where(o => o.Source == "Online" && o.Status == OrderStatus.Pending)
            .Select(o => o.FulfillmentStatus).ToList();
        var counts = new
        {
            waiting = active.Count(s => s == Fulfillment.Waiting),
            preparing = active.Count(s => s == Fulfillment.Preparing),
            onTheWay = active.Count(s => s == Fulfillment.OnTheWay)
        };

        var latestId = _db.Orders.Where(o => o.Source == "Online").Max(o => (int?)o.OrderID) ?? 0;

        if (view != "active" && view != "done")
            return Json(new { counts, latestId, orders = new List<object>() });

        IQueryable<Order> q = _db.Orders.AsNoTracking().Include(o => o.Items).ThenInclude(i => i.Product)
            .Where(o => o.Source == "Online");
        List<Order> list;
        if (view == "active")
        {
            list = q.Where(o => o.Status == OrderStatus.Pending).OrderBy(o => o.OrderDate).ToList();
        }
        else
        {
            var today = AppClock.Today;
            list = q.Where(o => (o.Status == OrderStatus.Completed || o.Status == OrderStatus.Cancelled)
                                && o.StatusUpdatedAt != null && o.StatusUpdatedAt >= today)
                .OrderByDescending(o => o.StatusUpdatedAt).ToList();
        }

        var now = AppClock.Now;
        var orders = list.Select(o => new
        {
            id = o.OrderID,
            number = o.OrderNumber,
            createdAt = o.OrderDate.ToString("yyyy-MM-dd HH:mm"),
            minutesAgo = (int)Math.Max(0, (now - o.OrderDate).TotalMinutes),
            isTest = o.IsTest,
            status = o.Status,
            fulfillment = o.FulfillmentStatus,
            customerName = o.CustomerName,
            phone = o.CustomerPhone,
            address = o.DeliveryAddress,
            notes = o.CustomerNotes,
            items = o.Items.Select(i => new { qty = i.Quantity, name = i.Product.Label, size = i.VariantLabel }).ToList(),
            deliveryFee = o.DeliveryFee,
            total = o.TotalAmount,
            paymentMethod = o.PaymentMethod,
            cashTendered = o.CashTendered,
            change = o.ChangeAmount,
            reference = o.PaymentReference,
            bankName = o.BankName,
            receipt = o.ReceiptPath
        }).ToList();

        return Json(new { counts, latestId, orders });
    }

    [HttpPost]
    public IActionResult SetOnlineStatus([FromBody] StatusReq req)
    {
        if (req == null) return BadRequest(new { error = "Invalid request." });
        var allowed = new[] { Fulfillment.Waiting, Fulfillment.Preparing, Fulfillment.OnTheWay, Fulfillment.Delivered, Fulfillment.Cancelled };
        if (Array.IndexOf(allowed, req.Status) < 0) return BadRequest(new { error = "Unknown status." });

        var order = _db.Orders.Include(o => o.Items).FirstOrDefault(o => o.OrderID == req.OrderId && o.Source == "Online");
        if (order == null) return NotFound(new { error = "Order not found." });
        if (order.Status != OrderStatus.Pending) return BadRequest(new { error = "This order is already finished and cannot be changed." });

        var now = AppClock.Now;
        var uid = User.UserId();
        int? staff = uid > 0 ? (int?)uid : null;
        var id = order.OrderID;

        if (req.Status == Fulfillment.Delivered || req.Status == Fulfillment.Cancelled)
        {
            var newStatus = req.Status == Fulfillment.Delivered ? OrderStatus.Completed : OrderStatus.Cancelled;
            var fulfillment = req.Status;
            using var tx = _db.Database.BeginTransaction();
            var rows = _db.Orders.Where(o => o.OrderID == id && o.Status == OrderStatus.Pending)
                .ExecuteUpdate(s => s
                    .SetProperty(o => o.Status, newStatus)
                    .SetProperty(o => o.FulfillmentStatus, fulfillment)
                    .SetProperty(o => o.StatusUpdatedAt, (DateTime?)now)
                    .SetProperty(o => o.CashierID, staff));
            if (rows == 0)
            {
                tx.Rollback();
                return BadRequest(new { error = "This order was already updated by someone else." });
            }
            if (newStatus == OrderStatus.Cancelled)
            {
                _orders.ReturnStock(order, now);
                _db.SaveChanges();
            }
            tx.Commit();
            return Json(new { ok = true });
        }

        order.FulfillmentStatus = req.Status;
        order.StatusUpdatedAt = now;
        order.CashierID = staff;
        _db.SaveChanges();
        return Json(new { ok = true });
    }

    // ------------------------------------------------------------ web push
    [HttpGet]
    public IActionResult PushKey()
    {
        var v = _settings.GetVapid();
        return Json(new { key = v.publicKey });
    }

    [HttpPost]
    public IActionResult Subscribe([FromBody] PushSubReq req)
    {
        if (req == null || req.Keys == null || string.IsNullOrWhiteSpace(req.Endpoint)
            || string.IsNullOrWhiteSpace(req.Keys.P256dh) || string.IsNullOrWhiteSpace(req.Keys.Auth))
            return BadRequest(new { error = "Invalid subscription." });
        if (req.Endpoint.Length > 1000 || req.Keys.P256dh.Length > 200 || req.Keys.Auth.Length > 100
            || !req.Endpoint.StartsWith("https://"))
            return BadRequest(new { error = "Invalid subscription." });

        var uid = User.UserId();
        var existing = _db.DeviceSubscriptions.FirstOrDefault(d => d.Endpoint == req.Endpoint);
        if (existing == null)
        {
            _db.DeviceSubscriptions.Add(new DeviceSubscription
            {
                Endpoint = req.Endpoint,
                P256dh = req.Keys.P256dh,
                Auth = req.Keys.Auth,
                UserID = uid > 0 ? (int?)uid : null,
                CreatedAt = AppClock.Now
            });
        }
        else
        {
            existing.P256dh = req.Keys.P256dh;
            existing.Auth = req.Keys.Auth;
            existing.UserID = uid > 0 ? (int?)uid : null;
        }
        _db.SaveChanges();
        return Json(new { ok = true });
    }

    [HttpPost]
    public IActionResult Unsubscribe([FromBody] PushSubReq req)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.Endpoint)) return BadRequest(new { error = "Invalid request." });
        var ep = req.Endpoint;
        _db.DeviceSubscriptions.Where(d => d.Endpoint == ep).ExecuteDelete();
        return Json(new { ok = true });
    }
}
