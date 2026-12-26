using ChicksNDrip.Services;

namespace ChicksNDrip.Models;

public class DashboardVm
{
    public Totals Overall { get; set; }
    public decimal OnlineOverall { get; set; }
    public Totals Today { get; set; }
    public PayBreakdown TodayPay { get; set; }
    public OnlineCounts TodayOnline { get; set; }
    public List<Order> Latest { get; set; }
    public int TestCount { get; set; }
    public int InProgress { get; set; }
}

public class RecordTotals
{
    public int Count { get; set; }
    public int Completed { get; set; }
    public decimal Sales { get; set; }
    public decimal Delivery { get; set; }
    public decimal Collected { get { return Sales + Delivery; } }
}

public class RecordsVm
{
    public RangeInfo Range { get; set; }
    public string Q { get; set; }
    public string Source { get; set; }
    public string Status { get; set; }
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public List<Order> Rows { get; set; }
    public RecordTotals Sums { get; set; }
    public Totals Overall { get; set; }
}

public class ProductRowVm
{
    public Product P { get; set; }
    public int Stock { get; set; }
    public string StockText { get; set; }
    public string Status { get; set; }
}

public class ProductFormVm
{
    public Product P { get; set; }
    public List<Category> Categories { get; set; }
    public List<SubCategory> SubCategories { get; set; }
    public List<StockPool> Pools { get; set; }
    public List<OptionGroup> Groups { get; set; }
    public bool IsNew { get; set; }
    public string Error { get; set; }
}

public class PoolRowVm
{
    public StockPool Pool { get; set; }
    public List<Product> Products { get; set; }
}

public class InventoryVm
{
    public int Tracked { get; set; }
    public int Low { get; set; }
    public int Out { get; set; }
    public List<PoolRowVm> Pools { get; set; }
    public List<Product> Products { get; set; }
    public List<InventoryLog> ProductLogs { get; set; }
    public List<StockPoolLog> PoolLogs { get; set; }
    public Dictionary<int, string> ProductNames { get; set; }
}

public class AuditVm
{
    public List<AuditLog> Rows { get; set; }
    public List<string> Tables { get; set; }
    public string Q { get; set; }
    public string Table { get; set; }
    public string User { get; set; }
    public string From { get; set; }
    public string To { get; set; }
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public int Total { get; set; }
}
