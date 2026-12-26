using ChicksNDrip.Data;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Services;

public class SizeInfo
{
    public int Id { get; set; }
    public string Label { get; set; }
    public decimal Price { get; set; }
    public int Pieces { get; set; }
}

public class CatalogService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;

    public CatalogService(AppDbContext db, SettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    public IQueryable<Product> ProductsFull()
    {
        return _db.Products
            .Include(p => p.Category)
            .Include(p => p.SubCategory)
            .Include(p => p.StockPool)
            .Include(p => p.VariantOptions)
            .Include(p => p.OptionGroup).ThenInclude(g => g.Items);
    }

    /// <summary>A product's sizes: its own rows when OverrideOptions is on, else the active items of its option group, else none.</summary>
    public static List<SizeInfo> SizesOf(Product p)
    {
        if (p.OverrideOptions)
        {
            return p.VariantOptions
                .Where(o => o.IsActive)
                .OrderBy(o => o.DisplayOrder).ThenBy(o => o.ProductVariantOptionID)
                .Select(o => new SizeInfo { Id = o.ProductVariantOptionID, Label = o.Label, Price = o.Price, Pieces = Math.Max(1, o.PoolUnits) })
                .ToList();
        }
        if (p.OptionGroup != null && p.OptionGroup.IsActive)
        {
            return p.OptionGroup.Items
                .Where(i => i.IsActive)
                .OrderBy(i => i.DisplayOrder).ThenBy(i => i.OptionGroupItemID)
                .Select(i => new SizeInfo { Id = i.OptionGroupItemID, Label = i.Label, Price = i.Price, Pieces = Math.Max(1, i.PoolUnits) })
                .ToList();
        }
        return new List<SizeInfo>();
    }

    public static int PiecesFor(Product p, SizeInfo size)
    {
        if (size != null) return Math.Max(1, size.Pieces);
        if (p.StockPoolID != null) return Math.Max(1, p.PoolUnits);
        return 1;
    }

    /// <summary>Stock in pieces: the shared pool when the product has one, otherwise its own stock.</summary>
    public static int AvailablePieces(Product p)
    {
        if (p.StockPoolID != null && p.StockPool != null) return p.StockPool.Quantity;
        return p.StockQuantity;
    }

    public static int LowThreshold(Product p)
    {
        if (p.StockPoolID != null && p.StockPool != null) return p.StockPool.LowStockThreshold;
        return p.LowStockThreshold;
    }

    /// <summary>How many sales of the smallest size can still be made.</summary>
    public static int Left(Product p)
    {
        var sizes = SizesOf(p);
        var per = sizes.Count > 0 ? sizes.Min(s => Math.Max(1, s.Pieces)) : PiecesFor(p, null);
        return Math.Max(0, AvailablePieces(p) / per);
    }

    /// <summary>ok | low | out | na</summary>
    public static string StatusOf(Product p)
    {
        if (!p.IsAvailable) return "na";
        if (Left(p) < 1) return "out";
        var t = LowThreshold(p);
        if (t > 0 && AvailablePieces(p) <= t) return "low";
        return "ok";
    }

    public static string Initials(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "?";
        var words = text.Split(new[] { ' ', '-', '/' }, StringSplitOptions.RemoveEmptyEntries);
        var s = "";
        for (var i = 0; i < words.Length && i < 2; i++) s += char.ToUpperInvariant(words[i][0]);
        return s.Length == 0 ? "?" : s;
    }

    private object ToCard(Product p, bool staff)
    {
        var sizes = SizesOf(p);
        var avail = AvailablePieces(p);
        var status = StatusOf(p);
        var from = sizes.Count > 0 ? sizes.Min(s => s.Price) : p.SellingPrice;
        var initialsSource = string.IsNullOrWhiteSpace(p.Flavor) ? p.Name : p.Flavor;
        return new
        {
            id = p.ProductID,
            name = p.Name,
            flavor = p.Flavor,
            label = p.Label,
            image = p.ImagePath,
            initials = Initials(initialsSource),
            price = from,
            hasOptions = sizes.Count > 0,
            isTest = p.IsTest,
            status,
            left = staff ? (int?)Left(p) : null,
            poolKey = p.StockPoolID ?? -p.ProductID,
            poolQty = staff ? (int?)avail : null,
            pieces = PiecesFor(p, null),
            options = sizes.Select(s => new
            {
                id = s.Id,
                label = s.Label,
                price = s.Price,
                pieces = s.Pieces,
                ok = avail >= s.Pieces,
                max = staff ? (int?)(avail / s.Pieces) : null
            }).ToList()
        };
    }

    /// <summary>Category -> Sub-category sections -> Products, shared by the POS and the customer screen.</summary>
    public object BuildMenu(bool staff)
    {
        var cats = _db.Categories.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList();
        var subs = _db.SubCategories.AsNoTracking().Where(s => s.IsActive).ToList();
        var products = ProductsFull().AsNoTracking().Where(p => p.IsActive && p.Category.IsActive).ToList();
        products = products
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Flavor ?? "", StringComparer.OrdinalIgnoreCase)
            .ToList();

        var catList = new List<object>();
        foreach (var c in cats)
        {
            var cp = products.Where(p => p.CategoryID == c.CategoryID).ToList();
            if (cp.Count == 0) continue;
            var catSubs = subs.Where(s => s.CategoryID == c.CategoryID)
                .OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToList();
            var subIds = catSubs.Select(s => s.SubCategoryID).ToList();

            var sections = new List<object>();
            var direct = cp.Where(p => p.SubCategoryID == null || !subIds.Contains(p.SubCategoryID.Value)).ToList();
            if (direct.Count > 0)
                sections.Add(new { id = (int?)null, name = (string)null, products = direct.Select(p => ToCard(p, staff)).ToList() });
            foreach (var s in catSubs)
            {
                var ps = cp.Where(p => p.SubCategoryID == s.SubCategoryID).ToList();
                if (ps.Count == 0) continue;
                sections.Add(new { id = (int?)s.SubCategoryID, name = s.Name, products = ps.Select(p => ToCard(p, staff)).ToList() });
            }
            catList.Add(new { id = c.CategoryID, name = c.CategoryName, sections });
        }

        return new
        {
            open = _settings.OnlineEnabled,
            deliveryFee = _settings.DeliveryFee,
            payments = _db.PaymentAccounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Kind).ThenBy(a => a.Label).ThenBy(a => a.PaymentAccountID)
                .Select(a => new { id = a.PaymentAccountID, kind = a.Kind, label = a.Label, accountName = a.AccountName, accountNumber = a.AccountNumber, qr = a.QrPath }).ToList(),
            categories = catList
        };
    }
}
