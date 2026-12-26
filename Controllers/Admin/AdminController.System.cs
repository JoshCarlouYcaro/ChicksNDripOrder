using System.Globalization;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public partial class AdminController
{
    // ------------------------------------------------------------ audit logs
    [HttpGet]
    public IActionResult AuditLogs(string q, string table, string user, string fromDate, string toDate, int page = 1)
    {
        IQueryable<AuditLog> query = _db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var ql = q.Trim().ToLowerInvariant();
            query = query.Where(a => a.RecordID.ToLower().Contains(ql)
                                     || (a.OldValues != null && a.OldValues.ToLower().Contains(ql))
                                     || (a.Reason != null && a.Reason.ToLower().Contains(ql))
                                     || (a.PerformedBy != null && a.PerformedBy.ToLower().Contains(ql)));
        }
        if (!string.IsNullOrWhiteSpace(table)) query = query.Where(a => a.TableName == table);
        if (!string.IsNullOrWhiteSpace(user))
        {
            var ul = user.Trim().ToLowerInvariant();
            query = query.Where(a => a.PerformedBy != null && a.PerformedBy.ToLower().Contains(ul));
        }
        if (!string.IsNullOrWhiteSpace(fromDate))
        {
            var f = ParseDate(fromDate, ReportService.Epoch);
            query = query.Where(a => a.Timestamp >= f);
        }
        if (!string.IsNullOrWhiteSpace(toDate))
        {
            var t = ParseDate(toDate, ReportService.Far).AddDays(1);
            query = query.Where(a => a.Timestamp < t);
        }

        const int pageSize = 50;
        var total = query.Count();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        if (page < 1) page = 1;
        if (page > totalPages) page = totalPages;

        var vm = new AuditVm
        {
            Rows = query.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.AuditLogID).Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            Tables = _db.AuditLogs.Select(a => a.TableName).Distinct().OrderBy(t => t).ToList(),
            Q = q,
            Table = table,
            User = user,
            From = fromDate,
            To = toDate,
            Page = page,
            TotalPages = totalPages,
            Total = total
        };
        return View(vm);
    }

    // ------------------------------------------------------------ settings
    [HttpGet]
    public IActionResult Settings()
    {
        ViewBag.Online = _settings.OnlineEnabled;
        ViewBag.Fee = _settings.DeliveryFee.ToString("0.##", CultureInfo.InvariantCulture);
        ViewBag.Devices = _db.DeviceSubscriptions.Count();
        ViewBag.StorageMode = _images.Mode;
        ViewBag.WrongKey = _images.WrongKey;
        ViewBag.OrderLink = Request.Scheme + "://" + Request.Host + "/Order";
        return View();
    }

    [HttpPost]
    public IActionResult SaveSettings(bool onlineEnabled, decimal deliveryFee)
    {
        if (deliveryFee < 0 || deliveryFee > 5000m) { Err("Delivery fee must be between 0 and 5,000."); return RedirectToAction("Settings"); }
        _settings.Set(SettingsService.OnlineEnabledKey, onlineEnabled ? "true" : "false");
        _settings.Set(SettingsService.DeliveryFeeKey, R2(deliveryFee).ToString(CultureInfo.InvariantCulture));
        Ok("Settings saved.");
        return RedirectToAction("Settings");
    }

    [HttpPost]
    public async Task<IActionResult> TestPush()
    {
        var devices = _db.DeviceSubscriptions.Count();
        if (devices == 0)
        {
            Err("No devices are registered yet. Open the POS Online orders tab on a phone or tablet and tap the bell button.");
            return RedirectToAction("Settings");
        }
        var sent = await _push.SendAllAsync("Test alert", "This is a test alert from Chicks N' Drip.");
        if (sent > 0) Ok("Test alert sent to " + sent + " device(s).");
        else Err("The test alert could not be delivered. Registered devices may be offline or expired.");
        return RedirectToAction("Settings");
    }

    // ------------------------------------------------------------ test data
    [HttpGet]
    public IActionResult TestData()
    {
        ViewBag.Categories = _db.Categories.Count(c => c.IsTest);
        ViewBag.Products = _db.Products.Count(p => p.IsTest);
        ViewBag.Pools = _db.StockPools.Count(p => p.IsTest);
        ViewBag.Expenses = _db.Expenses.Count(e => e.IsTest);
        ViewBag.Orders = _db.Orders.Count(o => o.IsTest || o.Items.Any(i => i.Product.IsTest));
        return View();
    }

    [HttpPost]
    public IActionResult LoadTestData()
    {
        if (_db.Categories.Any(c => c.IsTest && c.CategoryName == "TEST - Chicken Meals"))
        {
            Err("Sample test data is already loaded.");
            return RedirectToAction("TestData");
        }
        var now = AppClock.Now;
        using var tx = _db.Database.BeginTransaction();

        var cat = new Category { CategoryName = "TEST - Chicken Meals", DisplayOrder = 900, IsActive = true, IsTest = true };
        _db.Categories.Add(cat);
        var pool = new StockPool { Name = "TEST Chicken", Unit = "pcs", Quantity = 150, LowStockThreshold = 20, IsTest = true };
        _db.StockPools.Add(pool);
        _db.SaveChanges();

        _db.StockPoolLogs.Add(new StockPoolLog { StockPoolID = pool.StockPoolID, ActionType = "StockIn", QuantityChanged = 150, DateLogged = now });

        var flavors = new[] { "Original", "Honey Butter", "Garlic Parmesan" };
        for (var i = 0; i < flavors.Length; i++)
        {
            _db.Products.Add(new Product
            {
                CategoryID = cat.CategoryID,
                Name = "Chicken Meal",
                Flavor = flavors[i],
                SellingPrice = 95m + i * 10m,
                CostPrice = 45m,
                StockPoolID = pool.StockPoolID,
                PoolUnits = 1,
                LowStockThreshold = 0,
                IsActive = true,
                IsAvailable = true,
                IsTest = true
            });
        }
        var rice = new Product
        {
            CategoryID = cat.CategoryID,
            Name = "Extra Rice",
            SellingPrice = 20m,
            CostPrice = 8m,
            StockQuantity = 100,
            LowStockThreshold = 10,
            PoolUnits = 1,
            IsActive = true,
            IsAvailable = true,
            IsTest = true
        };
        _db.Products.Add(rice);
        _db.SaveChanges();
        _db.InventoryLogs.Add(new InventoryLog { ProductID = rice.ProductID, ActionType = "StockIn", QuantityChanged = 100, UnitCost = 8m, DateLogged = now });
        _db.SaveChanges();
        tx.Commit();
        Ok("Sample test data loaded. It is flagged TEST and can be cleared at any time.");
        return RedirectToAction("TestData");
    }

    [HttpPost]
    public async Task<IActionResult> ClearTestData(string confirm, string reason)
    {
        if (confirm != "REMOVE") { Err("Type REMOVE (capital letters) to confirm."); return RedirectToAction("TestData"); }
        var now = AppClock.Now;
        var imagePaths = new List<string>();
        object summaryDetails;

        using (var tx = _db.Database.BeginTransaction())
        {
            var testProductIds = _db.Products.Where(p => p.IsTest).Select(p => p.ProductID).ToList();
            var orderIds = _db.Orders.Where(o => o.IsTest || o.Items.Any(i => testProductIds.Contains(i.ProductID)))
                .Select(o => o.OrderID).ToList();

            var orders = _db.Orders.Include(o => o.Items).Where(o => orderIds.Contains(o.OrderID)).ToList();
            foreach (var o in orders)
            {
                if (o.Status == OrderStatus.Completed || o.Status == OrderStatus.Pending) _orders.ReturnStock(o, now);
            }
            _db.SaveChanges();

            var testPoolIds = _db.StockPools.Where(p => p.IsTest).Select(p => p.StockPoolID).ToList();
            var testCatIds = _db.Categories.Where(c => c.IsTest).Select(c => c.CategoryID).ToList();
            imagePaths = _db.Products.Where(p => p.IsTest && p.ImagePath != null).Select(p => p.ImagePath).ToList();

            var counts = new
            {
                orders = orderIds.Count,
                products = testProductIds.Count,
                pools = testPoolIds.Count,
                categories = testCatIds.Count,
                expenses = _db.Expenses.Count(e => e.IsTest)
            };

            // Audit row first, in the same transaction as the deletes.
            _db.AuditLogs.Add(Audit.Make("TestData", "all", "CLEAR_TEST", new
            {
                summary = "Cleared test data: " + counts.orders + " orders, " + counts.products + " products, " + counts.pools + " shared stocks, "
                          + counts.categories + " categories, " + counts.expenses + " expenses",
                counts
            }, User.AuditName(), reason));
            _db.SaveChanges();

            _db.InventoryLogs.Where(l => l.OrderID != null && orderIds.Contains(l.OrderID.Value)).ExecuteDelete();
            _db.StockPoolLogs.Where(l => l.OrderID != null && orderIds.Contains(l.OrderID.Value)).ExecuteDelete();
            _db.Orders.Where(o => orderIds.Contains(o.OrderID)).ExecuteDelete();

            _db.InventoryLogs.Where(l => testProductIds.Contains(l.ProductID)).ExecuteDelete();
            _db.StockPoolLogs.Where(l => (l.ProductID != null && testProductIds.Contains(l.ProductID.Value)) || testPoolIds.Contains(l.StockPoolID)).ExecuteDelete();
            _db.Products.Where(p => testProductIds.Contains(p.ProductID)).ExecuteDelete();
            _db.StockPools.Where(p => testPoolIds.Contains(p.StockPoolID) && !_db.Products.Any(x => x.StockPoolID == p.StockPoolID)).ExecuteDelete();
            _db.Expenses.Where(e => e.IsTest).ExecuteDelete();

            var emptyTestCats = _db.Categories.Where(c => c.IsTest && !c.Products.Any()).Select(c => c.CategoryID).ToList();
            _db.SubCategories.Where(s => emptyTestCats.Contains(s.CategoryID)).ExecuteDelete();
            _db.Categories.Where(c => emptyTestCats.Contains(c.CategoryID)).ExecuteDelete();

            summaryDetails = counts;
            tx.Commit();
        }

        foreach (var path in imagePaths) await _images.DeleteAsync(path);
        Ok("Test data cleared.");
        return RedirectToAction("TestData");
    }

    [HttpPost]
    public async Task<IActionResult> WipeAll(string confirm, string reason)
    {
        if (confirm != "RESET") { Err("Type RESET (capital letters) to confirm."); return RedirectToAction("TestData"); }
        List<string> imagePaths;

        using (var tx = _db.Database.BeginTransaction())
        {
            imagePaths = _db.Products.Where(p => p.ImagePath != null).Select(p => p.ImagePath).ToList();
            var counts = new
            {
                orders = _db.Orders.Count(),
                products = _db.Products.Count(),
                categories = _db.Categories.Count(),
                pools = _db.StockPools.Count(),
                expenses = _db.Expenses.Count()
            };
            _db.AuditLogs.Add(Audit.Make("AllData", "all", "WIPE_ALL", new
            {
                summary = "Wiped all data: " + counts.orders + " orders, " + counts.products + " products, " + counts.categories + " categories, "
                          + counts.pools + " shared stocks, " + counts.expenses + " expenses",
                counts
            }, User.AuditName(), reason));
            _db.SaveChanges();

            _db.Orders.ExecuteDelete();
            _db.InventoryLogs.ExecuteDelete();
            _db.StockPoolLogs.ExecuteDelete();
            _db.ProductVariantOptions.ExecuteDelete();
            _db.Products.ExecuteDelete();
            _db.StockPools.ExecuteDelete();
            _db.SubCategories.ExecuteDelete();
            _db.Categories.ExecuteDelete();
            _db.OptionGroupItems.ExecuteDelete();
            _db.OptionGroups.ExecuteDelete();
            _db.Expenses.ExecuteDelete();
            tx.Commit();
        }

        foreach (var path in imagePaths) await _images.DeleteAsync(path);
        Ok("All data was wiped. Users, settings and devices were kept.");
        return RedirectToAction("TestData");
    }
}
