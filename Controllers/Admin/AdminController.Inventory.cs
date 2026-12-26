using System.Text.RegularExpressions;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public partial class AdminController
{
    public static readonly string[] ExpenseCategories =
    {
        "Ingredients Restock", "LPG", "Electricity", "Water", "Staff Daily Wage", "Packaging", "Miscellaneous"
    };

    // ------------------------------------------------------------ inventory
    [HttpGet]
    public IActionResult Inventory()
    {
        var products = _catalog.ProductsFull().AsNoTracking().ToList()
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Flavor ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        var pools = _db.StockPools.AsNoTracking().OrderBy(p => p.Name).ToList();

        var tracked = products.Where(p => p.IsActive).ToList();
        var low = tracked.Count(p => CatalogService.Left(p) >= 1 && CatalogService.LowThreshold(p) > 0 && CatalogService.AvailablePieces(p) <= CatalogService.LowThreshold(p));
        var outCount = tracked.Count(p => CatalogService.Left(p) < 1);

        var vm = new InventoryVm
        {
            Tracked = tracked.Count,
            Low = low,
            Out = outCount,
            Pools = pools.Select(pl => new PoolRowVm { Pool = pl, Products = products.Where(p => p.StockPoolID == pl.StockPoolID).ToList() }).ToList(),
            Products = products,
            ProductLogs = _db.InventoryLogs.AsNoTracking().OrderByDescending(l => l.DateLogged).ThenByDescending(l => l.LogID).Take(20).ToList(),
            PoolLogs = _db.StockPoolLogs.AsNoTracking().Include(l => l.StockPool).OrderByDescending(l => l.DateLogged).ThenByDescending(l => l.StockPoolLogID).Take(20).ToList()
        };
        var ids = vm.ProductLogs.Select(l => l.ProductID).Concat(vm.PoolLogs.Where(l => l.ProductID != null).Select(l => l.ProductID.Value)).Distinct().ToList();
        vm.ProductNames = products.Where(p => ids.Contains(p.ProductID)).ToDictionary(p => p.ProductID, p => p.Label);
        return View(vm);
    }

    [HttpPost]
    public IActionResult StockIn(int productId, int quantity, decimal unitCost, bool setCost)
    {
        var p = _db.Products.FirstOrDefault(x => x.ProductID == productId);
        if (p == null) { Err("Product not found."); return RedirectToAction("Inventory"); }
        if (p.StockPoolID != null) { Err("This product uses shared stock. Add stock to the shared pool instead."); return RedirectToAction("Inventory"); }
        if (quantity < 1 || quantity > 1000000) { Err("Quantity must be 1 or more."); return RedirectToAction("Inventory"); }
        if (unitCost < 0 || unitCost > 1000000m) { Err("Unit cost is not valid."); return RedirectToAction("Inventory"); }

        var now = AppClock.Now;
        var pid = p.ProductID;
        using var tx = _db.Database.BeginTransaction();
        _db.Products.Where(x => x.ProductID == pid).ExecuteUpdate(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity + quantity));
        _db.InventoryLogs.Add(new InventoryLog
        {
            ProductID = pid,
            ActionType = "StockIn",
            QuantityChanged = quantity,
            UnitCost = R2(unitCost),
            DateLogged = now
        });
        if (setCost) p.CostPrice = R2(unitCost);
        _db.SaveChanges();
        tx.Commit();
        Ok("Added " + quantity + " to " + p.Label + ".");
        return RedirectToAction("Inventory");
    }

    [HttpPost]
    public IActionResult SavePool(int id, string name, string unit, int quantity, int lowStockThreshold, bool isTest)
    {
        name = Fmt.Clip(name, 80);
        unit = Fmt.Clip(unit, 20);
        if (string.IsNullOrWhiteSpace(unit)) unit = "pcs";
        if (string.IsNullOrWhiteSpace(name)) { Err("Shared stock name is required."); return RedirectToAction("Inventory"); }
        if (quantity < 0 || quantity > 10000000) { Err("Quantity must be 0 or more."); return RedirectToAction("Inventory"); }
        if (lowStockThreshold < 0 || lowStockThreshold > 10000000) lowStockThreshold = 0;

        var now = AppClock.Now;
        if (id > 0)
        {
            var pool = _db.StockPools.FirstOrDefault(x => x.StockPoolID == id);
            if (pool == null) { Err("Shared stock not found."); return RedirectToAction("Inventory"); }
            var diff = quantity - pool.Quantity;
            pool.Name = name;
            pool.Unit = unit;
            pool.LowStockThreshold = lowStockThreshold;
            pool.IsTest = isTest;
            pool.Quantity = quantity;
            if (diff != 0)
            {
                _db.StockPoolLogs.Add(new StockPoolLog { StockPoolID = pool.StockPoolID, ActionType = "Adjust", QuantityChanged = diff, DateLogged = now });
            }
            _db.SaveChanges();
        }
        else
        {
            var pool = new StockPool { Name = name, Unit = unit, Quantity = quantity, LowStockThreshold = lowStockThreshold, IsTest = isTest };
            _db.StockPools.Add(pool);
            _db.SaveChanges();
            if (quantity > 0)
            {
                _db.StockPoolLogs.Add(new StockPoolLog { StockPoolID = pool.StockPoolID, ActionType = "StockIn", QuantityChanged = quantity, DateLogged = now });
                _db.SaveChanges();
            }
        }
        Ok("Shared stock saved.");
        return RedirectToAction("Inventory");
    }

    [HttpPost]
    public IActionResult PoolStockIn(int poolId, int quantity)
    {
        if (quantity < 1 || quantity > 10000000) { Err("Quantity must be 1 or more."); return RedirectToAction("Inventory"); }
        var now = AppClock.Now;
        using var tx = _db.Database.BeginTransaction();
        var rows = _db.StockPools.Where(x => x.StockPoolID == poolId)
            .ExecuteUpdate(s => s.SetProperty(x => x.Quantity, x => x.Quantity + quantity));
        if (rows == 0) { tx.Rollback(); Err("Shared stock not found."); return RedirectToAction("Inventory"); }
        _db.StockPoolLogs.Add(new StockPoolLog { StockPoolID = poolId, ActionType = "StockIn", QuantityChanged = quantity, DateLogged = now });
        _db.SaveChanges();
        tx.Commit();
        Ok("Added " + quantity + " to the shared stock.");
        return RedirectToAction("Inventory");
    }

    // ------------------------------------------------------------ expenses
    [HttpGet]
    public IActionResult Expenses(string fromDate, string toDate)
    {
        var today = AppClock.Today;
        var from = ParseDate(fromDate, new DateTime(today.Year, today.Month, 1));
        var to = ParseDate(toDate, today);
        if (to < from) { var t = from; from = to; to = t; }
        var toEx = to.AddDays(1);
        var list = _db.Expenses.AsNoTracking().Where(e => e.ExpenseDate >= from && e.ExpenseDate < toEx)
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.ExpenseID).ToList();
        ViewBag.From = from.ToString("yyyy-MM-dd");
        ViewBag.To = to.ToString("yyyy-MM-dd");
        ViewBag.Today = today.ToString("yyyy-MM-dd");
        ViewBag.Total = list.Sum(e => e.Amount);
        ViewBag.Categories = ExpenseCategories;
        return View(list);
    }

    [HttpPost]
    public IActionResult AddExpense(string date, string category, string description, decimal amount, bool isTest)
    {
        if (Array.IndexOf(ExpenseCategories, category) < 0) { Err("Please choose an expense category."); return RedirectToAction("Expenses"); }
        if (amount <= 0 || amount > 10000000m) { Err("Amount must be greater than 0."); return RedirectToAction("Expenses"); }
        var d = ParseDate(date, AppClock.Today);
        description = Fmt.Clip(description, 250);
        _db.Expenses.Add(new Expense
        {
            ExpenseDate = d,
            Category = category,
            Description = string.IsNullOrWhiteSpace(description) ? null : description,
            Amount = R2(amount),
            IsTest = isTest
        });
        _db.SaveChanges();
        Ok("Expense added.");
        return RedirectToAction("Expenses");
    }

    // ------------------------------------------------------------ users
    [HttpGet]
    public IActionResult Users()
    {
        var users = _db.Users.AsNoTracking().OrderBy(u => u.Role).ThenBy(u => u.Username).ToList();
        ViewBag.Handled = _db.Orders.Where(o => o.CashierID != null).GroupBy(o => o.CashierID.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToList().ToDictionary(x => x.Key, x => x.Count);
        return View(users);
    }

    [HttpPost]
    public IActionResult AddUser(string username, string password, string role)
    {
        username = (username ?? "").Trim();
        if (!Regex.IsMatch(username, @"^[A-Za-z0-9._-]{3,50}$")) { Err("Username must be 3-50 characters: letters, numbers, dot, underscore or dash."); return RedirectToAction("Users"); }
        if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 100) { Err("Password must be at least 8 characters."); return RedirectToAction("Users"); }
        if (role != Roles.Admin && role != Roles.Cashier) { Err("Please choose a role."); return RedirectToAction("Users"); }
        if (_db.Users.Any(u => u.Username == username)) { Err("That username is already taken."); return RedirectToAction("Users"); }

        _db.Users.Add(new User { Username = username, PasswordHash = PasswordHasher.Hash(password), Role = role });
        _db.SaveChanges();
        Ok("Account " + username + " was created.");
        return RedirectToAction("Users");
    }
}
