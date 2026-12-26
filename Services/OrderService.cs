using ChicksNDrip.Data;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Services;

public class LineReq
{
    public int ProductId { get; set; }
    public int? VariantOptionId { get; set; }
    public int Quantity { get; set; }
}

public class BuiltLine
{
    public Product Product { get; set; }
    public SizeInfo Size { get; set; }
    public int Quantity { get; set; }
    public int Pieces { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public int? PoolId { get; set; }
}

public class BuildResult
{
    public List<BuiltLine> Lines { get; set; } = new List<BuiltLine>();
    public string Error { get; set; }
    public decimal Subtotal { get { return Lines.Sum(l => l.UnitPrice * l.Quantity); } }
    public decimal Cost { get { return Lines.Sum(l => l.UnitCost * l.Quantity); } }
}

public class OrderService
{
    private readonly AppDbContext _db;
    private readonly CatalogService _catalog;

    public OrderService(AppDbContext db, CatalogService catalog)
    {
        _db = db;
        _catalog = catalog;
    }

    /// <summary>Validates requested lines against the live catalog. Prices, costs and pieces always come from the database.</summary>
    public BuildResult BuildLines(IList<LineReq> reqs, int maxQty)
    {
        var result = new BuildResult();
        if (reqs == null || reqs.Count == 0) { result.Error = "Your order is empty."; return result; }
        if (reqs.Count > 40) { result.Error = "Too many items in one order (maximum 40 lines)."; return result; }

        var ids = reqs.Select(r => r.ProductId).Distinct().ToList();
        var products = _catalog.ProductsFull().Where(p => ids.Contains(p.ProductID)).ToList();

        foreach (var r in reqs)
        {
            if (r.Quantity < 1 || r.Quantity > maxQty) { result.Error = "Quantity must be between 1 and " + maxQty + "."; return result; }
            var p = products.FirstOrDefault(x => x.ProductID == r.ProductId);
            if (p == null || !p.IsActive || p.Category == null || !p.Category.IsActive)
            {
                result.Error = "An item in your order is no longer on the menu.";
                return result;
            }
            if (!p.IsAvailable)
            {
                result.Error = p.Label + " is not available right now.";
                return result;
            }

            var sizes = CatalogService.SizesOf(p);
            SizeInfo size = null;
            if (sizes.Count > 0)
            {
                if (r.VariantOptionId == null || r.VariantOptionId.Value <= 0)
                {
                    result.Error = "Please choose a size for " + p.Label + ".";
                    return result;
                }
                size = sizes.FirstOrDefault(s => s.Id == r.VariantOptionId.Value);
                if (size == null)
                {
                    result.Error = "The selected size for " + p.Label + " is no longer available.";
                    return result;
                }
            }

            var perUnit = CatalogService.PiecesFor(p, size);
            result.Lines.Add(new BuiltLine
            {
                Product = p,
                Size = size,
                Quantity = r.Quantity,
                Pieces = perUnit * r.Quantity,
                UnitPrice = size != null ? size.Price : p.SellingPrice,
                UnitCost = size != null ? p.CostPrice * size.Pieces : p.CostPrice,
                PoolId = p.StockPoolID
            });
        }

        // Friendly stock check (the atomic deduction is the real guard).
        foreach (var g in result.Lines.GroupBy(l => l.PoolId != null ? "p" + l.PoolId : "s" + l.Product.ProductID))
        {
            var first = g.First().Product;
            var need = g.Sum(l => l.Pieces);
            var have = CatalogService.AvailablePieces(first);
            if (need > have)
            {
                result.Error = first.PoolIdLabel() + " does not have enough stock. Only " + have + " pcs left.";
                return result;
            }
        }
        return result;
    }

    /// <summary>Atomic stock deduction. Call inside the order transaction; the caller saves the logs afterwards.</summary>
    public string TryDeduct(List<BuiltLine> lines, int orderId, DateTime now)
    {
        foreach (var g in lines.Where(l => l.PoolId == null).GroupBy(l => l.Product.ProductID).OrderBy(g => g.Key))
        {
            var needed = g.Sum(l => l.Pieces);
            var pid = g.Key;
            var rows = _db.Products
                .Where(p => p.ProductID == pid && p.StockQuantity >= needed)
                .ExecuteUpdate(s => s.SetProperty(p => p.StockQuantity, p => p.StockQuantity - needed));
            if (rows == 0) return "Not enough stock for " + g.First().Product.Label + ".";
            _db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = pid,
                ActionType = "SaleDeduction",
                QuantityChanged = -needed,
                UnitCost = g.First().Product.CostPrice,
                DateLogged = now,
                OrderID = orderId
            });
        }

        foreach (var g in lines.Where(l => l.PoolId != null).GroupBy(l => l.PoolId.Value).OrderBy(g => g.Key))
        {
            var needed = g.Sum(l => l.Pieces);
            var poolId = g.Key;
            var rows = _db.StockPools
                .Where(p => p.StockPoolID == poolId && p.Quantity >= needed)
                .ExecuteUpdate(s => s.SetProperty(p => p.Quantity, p => p.Quantity - needed));
            if (rows == 0) return "Not enough shared stock for " + g.First().Product.Label + ".";
            foreach (var pg in g.GroupBy(l => l.Product.ProductID))
            {
                _db.StockPoolLogs.Add(new StockPoolLog
                {
                    StockPoolID = poolId,
                    ProductID = pg.Key,
                    OrderID = orderId,
                    ActionType = "SaleDeduction",
                    QuantityChanged = -pg.Sum(l => l.Pieces),
                    DateLogged = now
                });
            }
        }
        return null;
    }

    /// <summary>Creates the order and its items and deducts stock in one transaction. Returns an error message or null.</summary>
    public string CreateOrder(Order order, List<BuiltLine> lines, string numberPrefix)
    {
        using var tx = _db.Database.BeginTransaction();
        try
        {
            order.OrderNumber = "PENDING";
            foreach (var l in lines)
            {
                order.Items.Add(new OrderItem
                {
                    ProductID = l.Product.ProductID,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    UnitCost = l.UnitCost,
                    Subtotal = l.UnitPrice * l.Quantity,
                    StockPoolID = l.PoolId,
                    PoolPieces = l.Pieces,
                    VariantOptionId = l.Size != null ? (int?)l.Size.Id : null,
                    VariantLabel = l.Size != null ? l.Size.Label : null
                });
            }
            _db.Orders.Add(order);
            _db.SaveChanges();

            order.OrderNumber = numberPrefix + order.OrderID.ToString("D6");
            var err = TryDeduct(lines, order.OrderID, order.OrderDate);
            if (err != null)
            {
                tx.Rollback();
                _db.ChangeTracker.Clear();
                return err;
            }
            _db.SaveChanges();
            tx.Commit();
            return null;
        }
        catch
        {
            tx.Rollback();
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>Puts back exactly the pieces taken by the order. Order.Items must be loaded. Caller saves and wraps in a transaction.</summary>
    public void ReturnStock(Order order, DateTime now)
    {
        foreach (var it in order.Items)
        {
            var pcs = it.PoolPieces > 0 ? it.PoolPieces : it.Quantity;
            var pid = it.ProductID;
            if (it.StockPoolID != null)
            {
                var poolId = it.StockPoolID.Value;
                var rows = _db.StockPools.Where(p => p.StockPoolID == poolId)
                    .ExecuteUpdate(s => s.SetProperty(p => p.Quantity, p => p.Quantity + pcs));
                if (rows > 0)
                {
                    _db.StockPoolLogs.Add(new StockPoolLog
                    {
                        StockPoolID = poolId,
                        ProductID = pid,
                        OrderID = order.OrderID,
                        ActionType = "VoidReturn",
                        QuantityChanged = pcs,
                        DateLogged = now
                    });
                }
            }
            else
            {
                var rows = _db.Products.Where(p => p.ProductID == pid)
                    .ExecuteUpdate(s => s.SetProperty(p => p.StockQuantity, p => p.StockQuantity + pcs));
                if (rows > 0)
                {
                    _db.InventoryLogs.Add(new InventoryLog
                    {
                        ProductID = pid,
                        ActionType = "VoidReturn",
                        QuantityChanged = pcs,
                        UnitCost = it.UnitCost,
                        DateLogged = now,
                        OrderID = order.OrderID
                    });
                }
            }
        }
    }

    /// <summary>"2 x Chicken Honey Butter (2 pcs)" lines for the records page and order cards.</summary>
    public static string ItemsText(IEnumerable<OrderItem> items)
    {
        return string.Join(", ", items.Select(i =>
            i.Quantity + " x " + i.Product.Label + (string.IsNullOrEmpty(i.VariantLabel) ? "" : " (" + i.VariantLabel + ")")));
    }
}

public static class ProductExtensions
{
    /// <summary>Name used in stock error messages (the pool name when the stock is shared).</summary>
    public static string PoolIdLabel(this Product p)
    {
        if (p.StockPoolID != null && p.StockPool != null) return "Shared stock \"" + p.StockPool.Name + "\"";
        return p.Label;
    }
}
