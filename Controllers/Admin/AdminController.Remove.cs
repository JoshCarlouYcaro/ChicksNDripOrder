using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public partial class AdminController
{
    private sealed class RemoveResult
    {
        public string Error { get; set; }
        public string Message { get; set; }
        public string Image { get; set; }
    }

    private static RemoveResult Fail(string error)
    {
        return new RemoveResult { Error = error };
    }

    private static RemoveResult Done(string message, string image = null)
    {
        return new RemoveResult { Message = message, Image = image };
    }

    /// <summary>
    /// Single safe-delete endpoint. The server only proceeds when confirm is exactly "REMOVE". Every delete writes an
    /// AuditLog row in the same database transaction, so a record can never be deleted without an audit row.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Remove(string kind, int id, string confirm, string reason, string returnUrl)
    {
        if (!string.Equals(confirm, "REMOVE", StringComparison.Ordinal))
        {
            Err("Nothing was deleted. You must type REMOVE (capital letters) to confirm.");
            return Back(returnUrl, "Dashboard");
        }

        var by = User.AuditName();
        RemoveResult r;
        switch ((kind ?? "").ToLowerInvariant())
        {
            case "order": r = RemoveOrder(id, reason, by); break;
            case "product": r = RemoveProduct(id, reason, by); break;
            case "category": r = RemoveCategory(id, reason, by); break;
            case "expense": r = RemoveExpense(id, reason, by); break;
            case "user": r = RemoveUser(id, reason, by); break;
            case "pool": r = RemovePool(id, reason, by); break;
            case "subcategory": r = RemoveSubCategory(id, reason, by); break;
            case "optiongroup": r = RemoveOptionGroup(id, reason, by); break;
            case "optionitem": r = RemoveOptionItem(id, reason, by); break;
            case "productoption": r = RemoveProductOption(id, reason, by); break;
            case "paymentaccount": r = RemovePaymentAccount(id, reason, by); break;
            default: r = Fail("Unknown item type."); break;
        }

        if (r.Error != null) { Err(r.Error); return Back(returnUrl, "Dashboard"); }
        if (!string.IsNullOrEmpty(r.Image))
        {
            if (r.Image.StartsWith(PaymentFiles.UrlPrefix)) _payFiles.Delete(r.Image);
            else await _images.DeleteAsync(r.Image);
        }
        Ok(r.Message);
        return Back(returnUrl, "Dashboard");
    }

    private RemoveResult RemoveOrder(int id, string reason, string by)
    {
        var o = _db.Orders.Include(x => x.Items).ThenInclude(i => i.Product).FirstOrDefault(x => x.OrderID == id);
        if (o == null) return Fail("Order not found.");
        var now = AppClock.Now;
        var details = new
        {
            summary = "Order " + o.OrderNumber + " (" + o.Status + ", " + Fmt.Money(o.TotalAmount) + ", " + o.Source + ", " + o.Items.Count + " line(s))",
            orderNumber = o.OrderNumber,
            orderDate = o.OrderDate.ToString("yyyy-MM-dd HH:mm"),
            status = o.Status,
            source = o.Source,
            paymentMethod = o.PaymentMethod,
            bankName = o.BankName,
            receiptPath = o.ReceiptPath,
            total = o.TotalAmount,
            deliveryFee = o.DeliveryFee,
            customer = o.CustomerName,
            items = o.Items.Select(i => new { product = i.Product.Label, size = i.VariantLabel, qty = i.Quantity, unitPrice = i.UnitPrice }).ToList()
        };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("Orders", id.ToString(), "DELETE", details, by, reason));
        if (o.Status == OrderStatus.Completed || o.Status == OrderStatus.Pending) _orders.ReturnStock(o, now);
        _db.SaveChanges();
        _db.InventoryLogs.Where(l => l.OrderID == id).ExecuteDelete();
        _db.StockPoolLogs.Where(l => l.OrderID == id).ExecuteDelete();
        _db.Orders.Where(x => x.OrderID == id).ExecuteDelete();
        tx.Commit();
        return Done("Order " + o.OrderNumber + " was removed" + (o.Status == OrderStatus.Completed || o.Status == OrderStatus.Pending ? " and its stock was returned." : "."), o.ReceiptPath);
    }

    private RemoveResult RemoveProduct(int id, string reason, string by)
    {
        var p = _db.Products.Include(x => x.Category).FirstOrDefault(x => x.ProductID == id);
        if (p == null) return Fail("Product not found.");
        var hasSales = _db.OrderItems.Any(i => i.ProductID == id);
        var details = new
        {
            summary = "Product " + p.Label + " (" + (p.Category != null ? p.Category.CategoryName : "") + ", " + Fmt.Money(p.SellingPrice) + ")",
            name = p.Name,
            flavor = p.Flavor,
            category = p.Category != null ? p.Category.CategoryName : null,
            sellingPrice = p.SellingPrice,
            costPrice = p.CostPrice,
            stockQuantity = p.StockQuantity,
            stockPoolId = p.StockPoolID,
            imagePath = p.ImagePath,
            hadSalesHistory = hasSales
        };

        using var tx = _db.Database.BeginTransaction();
        if (hasSales)
        {
            _db.AuditLogs.Add(Audit.Make("Products", id.ToString(), "DEACTIVATE", details, by, reason));
            p.IsActive = false;
            _db.SaveChanges();
            tx.Commit();
            return Done(p.Label + " has sales history, so it was deactivated instead of deleted.");
        }

        _db.AuditLogs.Add(Audit.Make("Products", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.InventoryLogs.Where(l => l.ProductID == id).ExecuteDelete();
        _db.StockPoolLogs.Where(l => l.ProductID == id).ExecuteDelete();
        _db.ProductVariantOptions.Where(v => v.ProductID == id).ExecuteDelete();
        _db.Products.Where(x => x.ProductID == id).ExecuteDelete();
        tx.Commit();
        return Done("Product " + p.Label + " was removed.", p.ImagePath);
    }

    private RemoveResult RemoveCategory(int id, string reason, string by)
    {
        var c = _db.Categories.Include(x => x.SubCategories).FirstOrDefault(x => x.CategoryID == id);
        if (c == null) return Fail("Category not found.");
        if (_db.Products.Any(p => p.CategoryID == id)) return Fail("This category still has products. Move or remove them first.");
        var details = new
        {
            summary = "Category " + c.CategoryName,
            name = c.CategoryName,
            displayOrder = c.DisplayOrder,
            isActive = c.IsActive,
            subCategories = c.SubCategories.Select(s => s.Name).ToList()
        };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("Categories", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.SubCategories.Where(s => s.CategoryID == id).ExecuteDelete();
        _db.Categories.Where(x => x.CategoryID == id).ExecuteDelete();
        tx.Commit();
        return Done("Category " + c.CategoryName + " was removed.");
    }

    private RemoveResult RemoveExpense(int id, string reason, string by)
    {
        var e = _db.Expenses.FirstOrDefault(x => x.ExpenseID == id);
        if (e == null) return Fail("Expense not found.");
        var details = new
        {
            summary = "Expense " + e.Category + " " + Fmt.Money(e.Amount) + " on " + e.ExpenseDate.ToString("yyyy-MM-dd"),
            date = e.ExpenseDate.ToString("yyyy-MM-dd"),
            category = e.Category,
            description = e.Description,
            amount = e.Amount,
            isTest = e.IsTest
        };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("Expenses", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.Expenses.Where(x => x.ExpenseID == id).ExecuteDelete();
        tx.Commit();
        return Done("Expense removed.");
    }

    private RemoveResult RemoveUser(int id, string reason, string by)
    {
        var u = _db.Users.FirstOrDefault(x => x.UserID == id);
        if (u == null) return Fail("User not found.");
        if (id == User.UserId()) return Fail("You cannot remove your own account.");
        if (u.Role == Roles.Admin && _db.Users.Count(x => x.Role == Roles.Admin) <= 1) return Fail("You cannot remove the last Admin account.");
        if (_db.Orders.Any(o => o.CashierID == id)) return Fail("This user has handled orders and cannot be removed.");
        var details = new { summary = "User " + u.Username + " (" + u.Role + ")", username = u.Username, role = u.Role };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("Users", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.DeviceSubscriptions.Where(d => d.UserID == id).ExecuteDelete();
        _db.Users.Where(x => x.UserID == id).ExecuteDelete();
        tx.Commit();
        return Done("User " + u.Username + " was removed.");
    }

    private RemoveResult RemovePool(int id, string reason, string by)
    {
        var p = _db.StockPools.FirstOrDefault(x => x.StockPoolID == id);
        if (p == null) return Fail("Shared stock not found.");
        if (_db.Products.Any(x => x.StockPoolID == id)) return Fail("Products still use this shared stock. Change their stock source first.");
        var details = new { summary = "Shared stock " + p.Name + " (" + p.Quantity + " " + p.Unit + ")", name = p.Name, quantity = p.Quantity, unit = p.Unit, lowStockThreshold = p.LowStockThreshold };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("StockPools", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.StockPoolLogs.Where(l => l.StockPoolID == id).ExecuteDelete();
        _db.StockPools.Where(x => x.StockPoolID == id).ExecuteDelete();
        tx.Commit();
        return Done("Shared stock " + p.Name + " was removed.");
    }

    private RemoveResult RemoveSubCategory(int id, string reason, string by)
    {
        var s = _db.SubCategories.FirstOrDefault(x => x.SubCategoryID == id);
        if (s == null) return Fail("Sub-category not found.");
        var affected = _db.Products.Count(p => p.SubCategoryID == id);
        var details = new { summary = "Sub-category " + s.Name + " (" + affected + " product(s) lose the label)", name = s.Name, categoryId = s.CategoryID, productsAffected = affected };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("SubCategories", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.Products.Where(p => p.SubCategoryID == id).ExecuteUpdate(x => x.SetProperty(p => p.SubCategoryID, (int?)null));
        _db.SubCategories.Where(x => x.SubCategoryID == id).ExecuteDelete();
        tx.Commit();
        return Done("Sub-category " + s.Name + " was removed.");
    }

    private RemoveResult RemoveOptionGroup(int id, string reason, string by)
    {
        var g = _db.OptionGroups.Include(x => x.Items).FirstOrDefault(x => x.OptionGroupID == id);
        if (g == null) return Fail("Size list not found.");
        if (_db.Products.Any(p => p.OptionGroupID == id)) return Fail("Products still use this size list. Change them first.");
        var details = new
        {
            summary = "Size list " + g.Name + " (" + g.Items.Count + " size(s))",
            name = g.Name,
            sizes = g.Items.Select(i => new { i.Label, i.Price, pieces = i.PoolUnits }).ToList()
        };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("OptionGroups", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.OptionGroupItems.Where(i => i.OptionGroupID == id).ExecuteDelete();
        _db.OptionGroups.Where(x => x.OptionGroupID == id).ExecuteDelete();
        tx.Commit();
        return Done("Size list " + g.Name + " was removed.");
    }

    private RemoveResult RemoveOptionItem(int id, string reason, string by)
    {
        var i = _db.OptionGroupItems.FirstOrDefault(x => x.OptionGroupItemID == id);
        if (i == null) return Fail("Size not found.");
        var details = new { summary = "Size " + i.Label + " (" + Fmt.Money(i.Price) + ", " + i.PoolUnits + " pc)", label = i.Label, price = i.Price, pieces = i.PoolUnits, groupId = i.OptionGroupID };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("OptionGroupItems", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.OptionGroupItems.Where(x => x.OptionGroupItemID == id).ExecuteDelete();
        tx.Commit();
        return Done("Size " + i.Label + " was removed.");
    }

    private RemoveResult RemoveProductOption(int id, string reason, string by)
    {
        var o = _db.ProductVariantOptions.FirstOrDefault(x => x.ProductVariantOptionID == id);
        if (o == null) return Fail("Size not found.");
        var details = new { summary = "Product size " + o.Label + " (" + Fmt.Money(o.Price) + ", " + o.PoolUnits + " pc)", label = o.Label, price = o.Price, pieces = o.PoolUnits, productId = o.ProductID };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("ProductVariantOptions", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.ProductVariantOptions.Where(x => x.ProductVariantOptionID == id).ExecuteDelete();
        tx.Commit();
        return Done("Size " + o.Label + " was removed.");
    }
}
