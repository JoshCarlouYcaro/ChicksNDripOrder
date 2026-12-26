using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public class ProductForm
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public int? SubCategoryId { get; set; }
    public string Name { get; set; }
    public string Flavor { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal CostPrice { get; set; }
    public int StockQuantity { get; set; }
    public int LowStockThreshold { get; set; }
    public string StockSource { get; set; }
    public int? StockPoolId { get; set; }
    public int PoolUnits { get; set; }
    public int? OptionGroupId { get; set; }
    public bool OverrideOptions { get; set; }
    public bool IsActive { get; set; }
    public bool IsAvailable { get; set; }
    public bool IsTest { get; set; }
    public IFormFile Image { get; set; }
    public bool RemoveImage { get; set; }
}

public partial class AdminController
{
    // ------------------------------------------------------------ categories and sub-categories
    [HttpGet]
    public IActionResult Categories()
    {
        var cats = _db.Categories.Include(c => c.SubCategories)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList();
        var counts = _db.Products.GroupBy(p => p.CategoryID).Select(g => new { g.Key, Count = g.Count() }).ToList()
            .ToDictionary(x => x.Key, x => x.Count);
        ViewBag.Counts = counts;
        return View(cats);
    }

    [HttpPost]
    public IActionResult SaveCategory(int id, string name, int displayOrder, bool isActive, bool isTest)
    {
        name = Fmt.Clip(name, 80);
        if (string.IsNullOrWhiteSpace(name)) { Err("Category name is required."); return RedirectToAction("Categories"); }
        if (displayOrder < 0 || displayOrder > 9999) displayOrder = 0;

        Category c;
        if (id > 0)
        {
            c = _db.Categories.FirstOrDefault(x => x.CategoryID == id);
            if (c == null) { Err("Category not found."); return RedirectToAction("Categories"); }
        }
        else
        {
            c = new Category();
            _db.Categories.Add(c);
        }
        c.CategoryName = name;
        c.DisplayOrder = displayOrder;
        c.IsActive = isActive;
        c.IsTest = isTest;
        _db.SaveChanges();
        Ok("Category saved.");
        return RedirectToAction("Categories");
    }

    [HttpPost]
    public IActionResult SaveSubCategory(int id, int categoryId, string name, int displayOrder, bool isActive, string returnUrl)
    {
        name = Fmt.Clip(name, 80);
        if (string.IsNullOrWhiteSpace(name)) { Err("Sub-category name is required."); return Back(returnUrl, "Categories"); }
        if (!_db.Categories.Any(c => c.CategoryID == categoryId)) { Err("Category not found."); return Back(returnUrl, "Categories"); }
        if (displayOrder < 0 || displayOrder > 9999) displayOrder = 0;

        SubCategory s;
        if (id > 0)
        {
            s = _db.SubCategories.FirstOrDefault(x => x.SubCategoryID == id);
            if (s == null) { Err("Sub-category not found."); return Back(returnUrl, "Categories"); }
        }
        else
        {
            s = new SubCategory { CategoryID = categoryId };
            _db.SubCategories.Add(s);
        }
        s.Name = name;
        s.DisplayOrder = displayOrder;
        s.IsActive = isActive;
        _db.SaveChanges();
        Ok("Sub-category saved.");
        return Back(returnUrl, "Categories");
    }

    // ------------------------------------------------------------ products
    [HttpGet]
    public IActionResult Products(string q, int? cat)
    {
        var query = _catalog.ProductsFull().AsNoTracking().AsQueryable();
        if (cat.HasValue && cat.Value > 0) query = query.Where(p => p.CategoryID == cat.Value);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var ql = q.Trim().ToLowerInvariant();
            query = query.Where(p => p.Name.ToLower().Contains(ql) || (p.Flavor != null && p.Flavor.ToLower().Contains(ql)));
        }
        var list = query.ToList()
            .OrderBy(p => p.Category.DisplayOrder).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Flavor ?? "", StringComparer.OrdinalIgnoreCase).ToList();

        var rows = list.Select(p =>
        {
            var left = CatalogService.Left(p);
            var avail = CatalogService.AvailablePieces(p);
            var t = CatalogService.LowThreshold(p);
            var state = left < 1 ? "out" : (t > 0 && avail <= t ? "low" : "ok");
            string text;
            if (p.StockPoolID != null && p.StockPool != null) text = "Shared: " + p.StockPool.Name + " (" + left + " sellable)";
            else if (CatalogService.SizesOf(p).Count > 0) text = avail + " pcs";
            else text = avail.ToString();
            return new ProductRowVm { P = p, Stock = left, StockText = text, Status = state };
        }).ToList();

        ViewBag.Q = q;
        ViewBag.Cat = cat;
        ViewBag.Categories = _db.Categories.OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList();
        return View(rows);
    }

    private ProductFormVm BuildProductForm(Product p, bool isNew, string error)
    {
        return new ProductFormVm
        {
            P = p,
            IsNew = isNew,
            Error = error,
            Categories = _db.Categories.OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList(),
            SubCategories = _db.SubCategories.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToList(),
            Pools = _db.StockPools.OrderBy(s => s.Name).ToList(),
            Groups = _db.OptionGroups.OrderBy(g => g.Name).ToList()
        };
    }

    [HttpGet]
    public IActionResult ProductEdit(int? id)
    {
        if (id.HasValue && id.Value > 0)
        {
            var p = _db.Products.AsNoTracking().FirstOrDefault(x => x.ProductID == id.Value);
            if (p == null) { Err("Product not found."); return RedirectToAction("Products"); }
            return View(BuildProductForm(p, false, null));
        }
        var np = new Product { IsActive = true, IsAvailable = true, LowStockThreshold = 5, PoolUnits = 1 };
        var firstCat = _db.Categories.OrderBy(c => c.DisplayOrder).Select(c => (int?)c.CategoryID).FirstOrDefault();
        if (firstCat.HasValue) np.CategoryID = firstCat.Value;
        return View(BuildProductForm(np, true, null));
    }

    [HttpPost]
    public async Task<IActionResult> SaveProduct(ProductForm f)
    {
        var isNew = f.Id <= 0;
        Product existing = null;
        if (!isNew)
        {
            existing = _db.Products.FirstOrDefault(p => p.ProductID == f.Id);
            if (existing == null) { Err("Product not found."); return RedirectToAction("Products"); }
        }

        // Snapshot used to redisplay the form when validation fails.
        var echo = new Product
        {
            ProductID = f.Id,
            CategoryID = f.CategoryId,
            SubCategoryID = f.SubCategoryId,
            Name = f.Name,
            Flavor = f.Flavor,
            SellingPrice = f.SellingPrice,
            CostPrice = f.CostPrice,
            StockQuantity = isNew ? f.StockQuantity : existing.StockQuantity,
            LowStockThreshold = f.LowStockThreshold,
            StockPoolID = f.StockSource == "pool" ? f.StockPoolId : null,
            PoolUnits = f.PoolUnits,
            OptionGroupID = f.OptionGroupId,
            OverrideOptions = f.OverrideOptions,
            IsActive = f.IsActive,
            IsAvailable = f.IsAvailable,
            IsTest = f.IsTest,
            ImagePath = isNew ? null : existing.ImagePath
        };

        string error = null;
        var name = Fmt.Clip(f.Name, 100);
        var flavor = Fmt.Clip(f.Flavor, 100);
        if (string.IsNullOrWhiteSpace(flavor)) flavor = null;
        if (string.IsNullOrWhiteSpace(name)) error = "Product name is required.";
        else if (!_db.Categories.Any(c => c.CategoryID == f.CategoryId)) error = "Please choose a category.";
        else if (f.SellingPrice < 0 || f.SellingPrice > 1000000m || f.CostPrice < 0 || f.CostPrice > 1000000m) error = "Prices must be between 0 and 1,000,000.";
        else if (isNew && (f.StockQuantity < 0 || f.StockQuantity > 1000000)) error = "Initial stock must be 0 or more.";
        else if (f.LowStockThreshold < 0 || f.LowStockThreshold > 1000000) error = "Low-stock alert level must be 0 or more.";
        else if (f.StockSource == "pool" && (!f.StockPoolId.HasValue || !_db.StockPools.Any(s => s.StockPoolID == f.StockPoolId.Value))) error = "Please choose a shared stock.";
        else if (f.PoolUnits < 1 || f.PoolUnits > 1000) error = "Pieces used per 1 sold must be between 1 and 1000.";
        else if (f.OptionGroupId.HasValue && !_db.OptionGroups.Any(g => g.OptionGroupID == f.OptionGroupId.Value)) error = "The selected size list does not exist.";

        int? subId = null;
        if (error == null && f.SubCategoryId.HasValue && f.SubCategoryId.Value > 0)
        {
            var ok = _db.SubCategories.Any(s => s.SubCategoryID == f.SubCategoryId.Value && s.CategoryID == f.CategoryId);
            if (ok) subId = f.SubCategoryId.Value;
        }

        string ext = null;
        if (error == null)
        {
            error = ImageValidator.Check(f.Image, out ext);
        }

        if (error != null)
        {
            return View("ProductEdit", BuildProductForm(echo, isNew, error));
        }

        string newImagePath = null;
        if (f.Image != null && f.Image.Length > 0)
        {
            try
            {
                newImagePath = await _images.SaveAsync(f.Image, ext);
            }
            catch (InvalidOperationException ex)
            {
                return View("ProductEdit", BuildProductForm(echo, isNew, ex.Message));
            }
        }

        var now = AppClock.Now;
        var pooled = f.StockSource == "pool";
        string oldImageToDelete = null;

        Product p;
        if (isNew)
        {
            p = new Product();
            _db.Products.Add(p);
        }
        else
        {
            p = existing;
        }

        p.CategoryID = f.CategoryId;
        p.SubCategoryID = subId;
        p.Name = name;
        p.Flavor = flavor;
        p.SellingPrice = R2(f.SellingPrice);
        p.CostPrice = R2(f.CostPrice);
        p.LowStockThreshold = f.LowStockThreshold;
        p.StockPoolID = pooled ? f.StockPoolId : null;
        p.PoolUnits = f.PoolUnits;
        p.OptionGroupID = f.OptionGroupId;
        p.OverrideOptions = f.OverrideOptions;
        p.IsActive = f.IsActive;
        p.IsAvailable = f.IsAvailable;
        p.IsTest = f.IsTest;
        if (isNew) p.StockQuantity = pooled ? 0 : f.StockQuantity;

        if (newImagePath != null)
        {
            if (!isNew && !string.IsNullOrEmpty(p.ImagePath)) oldImageToDelete = p.ImagePath;
            p.ImagePath = newImagePath;
        }
        else if (!isNew && f.RemoveImage && !string.IsNullOrEmpty(p.ImagePath))
        {
            oldImageToDelete = p.ImagePath;
            p.ImagePath = null;
        }

        _db.SaveChanges();

        if (isNew && !pooled && p.StockQuantity > 0)
        {
            _db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = p.ProductID,
                ActionType = "StockIn",
                QuantityChanged = p.StockQuantity,
                UnitCost = p.CostPrice,
                DateLogged = now
            });
            _db.SaveChanges();
        }

        if (oldImageToDelete != null) await _images.DeleteAsync(oldImageToDelete);

        Ok("Product saved.");
        if (f.OverrideOptions && !_db.ProductVariantOptions.Any(o => o.ProductID == p.ProductID))
        {
            Ok("Product saved. It uses its own sizes - add them now.");
            return RedirectToAction("ProductOptions", new { id = p.ProductID });
        }
        return RedirectToAction("Products");
    }

    [HttpPost]
    public IActionResult ToggleAvailable(int id, string returnUrl)
    {
        var p = _db.Products.FirstOrDefault(x => x.ProductID == id);
        if (p == null) { Err("Product not found."); return Back(returnUrl, "Products"); }
        p.IsAvailable = !p.IsAvailable;
        _db.SaveChanges();
        Ok(p.Label + (p.IsAvailable ? " is available again." : " is marked as sold out."));
        return Back(returnUrl, "Products");
    }

    // ------------------------------------------------------------ sizes and options
    [HttpGet]
    public IActionResult Variants()
    {
        var groups = _db.OptionGroups.Include(g => g.Items).OrderBy(g => g.Name).ToList();
        ViewBag.GroupUse = _db.Products.Where(p => p.OptionGroupID != null)
            .GroupBy(p => p.OptionGroupID.Value).Select(g => new { g.Key, Count = g.Count() }).ToList()
            .ToDictionary(x => x.Key, x => x.Count);
        ViewBag.Categories = _db.Categories.Include(c => c.SubCategories)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList();
        ViewBag.SubUse = _db.Products.Where(p => p.SubCategoryID != null)
            .GroupBy(p => p.SubCategoryID.Value).Select(g => new { g.Key, Count = g.Count() }).ToList()
            .ToDictionary(x => x.Key, x => x.Count);
        return View(groups);
    }

    [HttpPost]
    public IActionResult SaveOptionGroup(int id, string name, bool isActive)
    {
        name = Fmt.Clip(name, 80);
        if (string.IsNullOrWhiteSpace(name)) { Err("Size list name is required."); return RedirectToAction("Variants"); }
        OptionGroup g;
        if (id > 0)
        {
            g = _db.OptionGroups.FirstOrDefault(x => x.OptionGroupID == id);
            if (g == null) { Err("Size list not found."); return RedirectToAction("Variants"); }
        }
        else
        {
            g = new OptionGroup();
            _db.OptionGroups.Add(g);
        }
        g.Name = name;
        g.IsActive = isActive;
        _db.SaveChanges();
        Ok("Size list saved.");
        return RedirectToAction("Variants");
    }

    [HttpPost]
    public IActionResult SaveOptionItem(int id, int groupId, string label, decimal price, int poolUnits, int displayOrder, bool isActive)
    {
        label = Fmt.Clip(label, 60);
        if (string.IsNullOrWhiteSpace(label)) { Err("Size label is required."); return RedirectToAction("Variants"); }
        if (price < 0 || price > 1000000m) { Err("Price must be between 0 and 1,000,000."); return RedirectToAction("Variants"); }
        if (poolUnits < 1 || poolUnits > 1000) { Err("Pieces used must be between 1 and 1000."); return RedirectToAction("Variants"); }
        if (!_db.OptionGroups.Any(g => g.OptionGroupID == groupId)) { Err("Size list not found."); return RedirectToAction("Variants"); }

        OptionGroupItem it;
        if (id > 0)
        {
            it = _db.OptionGroupItems.FirstOrDefault(x => x.OptionGroupItemID == id);
            if (it == null) { Err("Size not found."); return RedirectToAction("Variants"); }
        }
        else
        {
            it = new OptionGroupItem { OptionGroupID = groupId };
            _db.OptionGroupItems.Add(it);
        }
        it.Label = label;
        it.Price = R2(price);
        it.PoolUnits = poolUnits;
        it.DisplayOrder = displayOrder;
        it.IsActive = isActive;
        _db.SaveChanges();
        Ok("Size saved.");
        return RedirectToAction("Variants");
    }

    [HttpGet]
    public IActionResult ProductOptions(int id)
    {
        var p = _db.Products.Include(x => x.VariantOptions).Include(x => x.Category).FirstOrDefault(x => x.ProductID == id);
        if (p == null) { Err("Product not found."); return RedirectToAction("Products"); }
        return View(p);
    }

    [HttpPost]
    public IActionResult SaveProductOption(int id, int productId, string label, decimal price, int poolUnits, int displayOrder, bool isActive)
    {
        label = Fmt.Clip(label, 60);
        var back = RedirectToAction("ProductOptions", new { id = productId });
        if (string.IsNullOrWhiteSpace(label)) { Err("Size label is required."); return back; }
        if (price < 0 || price > 1000000m) { Err("Price must be between 0 and 1,000,000."); return back; }
        if (poolUnits < 1 || poolUnits > 1000) { Err("Pieces used must be between 1 and 1000."); return back; }
        if (!_db.Products.Any(p => p.ProductID == productId)) { Err("Product not found."); return RedirectToAction("Products"); }

        ProductVariantOption o;
        if (id > 0)
        {
            o = _db.ProductVariantOptions.FirstOrDefault(x => x.ProductVariantOptionID == id && x.ProductID == productId);
            if (o == null) { Err("Size not found."); return back; }
        }
        else
        {
            o = new ProductVariantOption { ProductID = productId };
            _db.ProductVariantOptions.Add(o);
        }
        o.Label = label;
        o.Price = R2(price);
        o.PoolUnits = poolUnits;
        o.DisplayOrder = displayOrder;
        o.IsActive = isActive;
        _db.SaveChanges();
        Ok("Size saved.");
        return back;
    }
}
