using ChicksNDrip.Data;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Services;

public class Totals
{
    public int Orders { get; set; }
    public decimal Sales { get; set; }
    public decimal Delivery { get; set; }
    public decimal Cogs { get; set; }
    public decimal Expenses { get; set; }
    public decimal Collected { get { return Sales + Delivery; } }
    public decimal Profit { get { return Sales - Cogs - Expenses; } }
    public decimal CogsPlusExpenses { get { return Cogs + Expenses; } }
}

public class PayBreakdown
{
    public decimal Cash { get; set; }
    public decimal GCash { get; set; }
    public decimal Banks { get; set; }
    public decimal Delivery { get; set; }
    public decimal Total { get { return Cash + GCash + Banks; } }
    public List<KeyValuePair<string, decimal>> BankList { get; set; } = new List<KeyValuePair<string, decimal>>();
}

public class DayRow
{
    public string Label { get; set; }
    public int Orders { get; set; }
    public decimal Sales { get; set; }
    public decimal Delivery { get; set; }
    public decimal Cogs { get; set; }
    public decimal Expenses { get; set; }
    public decimal Profit { get { return Sales - Cogs - Expenses; } }
}

public class BestSeller
{
    public string Name { get; set; }
    public int Quantity { get; set; }
    public decimal Revenue { get; set; }
}

public class OnlineCounts
{
    public int Waiting { get; set; }
    public int Preparing { get; set; }
    public int OnTheWay { get; set; }
    public int Delivered { get; set; }
    public int Cancelled { get; set; }
    public decimal OnlineSales { get; set; }
}

public class RangeInfo
{
    public string Key { get; set; }
    public string Label { get; set; }
    public DateTime From { get; set; }
    /// <summary>Inclusive last day.</summary>
    public DateTime To { get; set; }
    public DateTime ToExclusive { get { return To.Date.AddDays(1); } }
}

public class ReportData
{
    public RangeInfo Range { get; set; }
    public Totals Overall { get; set; }
    public Totals Period { get; set; }
    public bool ByMonth { get; set; }
    public List<DayRow> Rows { get; set; }
    public PayBreakdown Pay { get; set; }
    public List<BestSeller> Best { get; set; }
    public OnlineCounts Online { get; set; }
}

public class ReportService
{
    public static readonly DateTime Epoch = new DateTime(2000, 1, 1);
    public static readonly DateTime Far = new DateTime(2100, 1, 1);

    private readonly AppDbContext _db;

    public ReportService(AppDbContext db)
    {
        _db = db;
    }

    public static RangeInfo Resolve(string range, string fromDate, string toDate)
    {
        var today = AppClock.Today;
        var key = (range ?? "month").ToLowerInvariant();
        var dow = ((int)today.DayOfWeek + 6) % 7; // Monday = 0
        var weekStart = today.AddDays(-dow);
        var monthStart = new DateTime(today.Year, today.Month, 1);
        switch (key)
        {
            case "today": return new RangeInfo { Key = key, Label = "Today", From = today, To = today };
            case "yesterday": return new RangeInfo { Key = key, Label = "Yesterday", From = today.AddDays(-1), To = today.AddDays(-1) };
            case "week": return new RangeInfo { Key = key, Label = "This week", From = weekStart, To = today };
            case "lastweek": return new RangeInfo { Key = key, Label = "Last week", From = weekStart.AddDays(-7), To = weekStart.AddDays(-1) };
            case "lastmonth": return new RangeInfo { Key = key, Label = "Last month", From = monthStart.AddMonths(-1), To = monthStart.AddDays(-1) };
            case "year": return new RangeInfo { Key = key, Label = "This year", From = new DateTime(today.Year, 1, 1), To = today };
            case "all": return new RangeInfo { Key = key, Label = "All time", From = Epoch, To = today };
            case "custom":
                if (DateTime.TryParse(fromDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f)
                    && DateTime.TryParse(toDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t))
                {
                    f = f.Date; t = t.Date;
                    if (t < f) { var x = f; f = t; t = x; }
                    return new RangeInfo { Key = key, Label = f.ToString("yyyy-MM-dd") + " to " + t.ToString("yyyy-MM-dd"), From = f, To = t };
                }
                return new RangeInfo { Key = "month", Label = "This month", From = monthStart, To = today };
            default: return new RangeInfo { Key = "month", Label = "This month", From = monthStart, To = today };
        }
    }

    private sealed class OrderLite
    {
        public DateTime OrderDate { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal DeliveryFee { get; set; }
        public decimal TotalCost { get; set; }
        public string PaymentMethod { get; set; }
        public string BankName { get; set; }
        public string Source { get; set; }
    }

    private List<OrderLite> CompletedOrders(DateTime from, DateTime toExclusive)
    {
        return _db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Completed && o.OrderDate >= from && o.OrderDate < toExclusive)
            .Select(o => new OrderLite
            {
                OrderDate = o.OrderDate,
                TotalAmount = o.TotalAmount,
                DeliveryFee = o.DeliveryFee,
                TotalCost = o.TotalCost,
                PaymentMethod = o.PaymentMethod,
                BankName = o.BankName,
                Source = o.Source
            }).ToList();
    }

    private List<KeyValuePair<DateTime, decimal>> ExpenseRows(DateTime from, DateTime toExclusive)
    {
        return _db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= from && e.ExpenseDate < toExclusive)
            .Select(e => new { e.ExpenseDate, e.Amount }).ToList()
            .Select(e => new KeyValuePair<DateTime, decimal>(e.ExpenseDate, e.Amount)).ToList();
    }

    public Totals Compute(DateTime from, DateTime toExclusive)
    {
        var orders = CompletedOrders(from, toExclusive);
        var exp = ExpenseRows(from, toExclusive);
        return MakeTotals(orders, exp);
    }

    private static Totals MakeTotals(List<OrderLite> orders, List<KeyValuePair<DateTime, decimal>> exp)
    {
        return new Totals
        {
            Orders = orders.Count,
            Sales = orders.Sum(o => o.TotalAmount - o.DeliveryFee),
            Delivery = orders.Sum(o => o.DeliveryFee),
            Cogs = orders.Sum(o => o.TotalCost),
            Expenses = exp.Sum(e => e.Value)
        };
    }

    public decimal OnlineSalesOverall()
    {
        var orders = CompletedOrders(Epoch, Far).Where(o => o.Source == "Online");
        return orders.Sum(o => o.TotalAmount - o.DeliveryFee);
    }

    public PayBreakdown Payments(DateTime from, DateTime toExclusive)
    {
        return MakePay(CompletedOrders(from, toExclusive));
    }

    private static PayBreakdown MakePay(List<OrderLite> orders)
    {
        var pay = new PayBreakdown();
        pay.Cash = orders.Where(o => o.PaymentMethod == "Cash").Sum(o => o.TotalAmount);
        pay.GCash = orders.Where(o => o.PaymentMethod == "GCash").Sum(o => o.TotalAmount);
        var banks = orders.Where(o => o.PaymentMethod == "Online Bank").ToList();
        pay.Banks = banks.Sum(o => o.TotalAmount);
        pay.Delivery = orders.Sum(o => o.DeliveryFee);
        pay.BankList = banks
            .GroupBy(o => string.IsNullOrWhiteSpace(o.BankName) ? "UNSPECIFIED" : o.BankName.Trim().ToUpperInvariant())
            .Select(g => new KeyValuePair<string, decimal>(g.Key, g.Sum(o => o.TotalAmount)))
            .OrderByDescending(k => k.Value).ToList();
        return pay;
    }

    public OnlineCounts OnlineCountsFor(DateTime from, DateTime toExclusive)
    {
        var rows = _db.Orders.AsNoTracking()
            .Where(o => o.Source == "Online" && o.OrderDate >= from && o.OrderDate < toExclusive)
            .Select(o => new { o.FulfillmentStatus, o.Status, o.TotalAmount, o.DeliveryFee }).ToList();
        return new OnlineCounts
        {
            Waiting = rows.Count(r => r.FulfillmentStatus == Fulfillment.Waiting),
            Preparing = rows.Count(r => r.FulfillmentStatus == Fulfillment.Preparing),
            OnTheWay = rows.Count(r => r.FulfillmentStatus == Fulfillment.OnTheWay),
            Delivered = rows.Count(r => r.FulfillmentStatus == Fulfillment.Delivered),
            Cancelled = rows.Count(r => r.FulfillmentStatus == Fulfillment.Cancelled),
            OnlineSales = rows.Where(r => r.Status == OrderStatus.Completed).Sum(r => r.TotalAmount - r.DeliveryFee)
        };
    }

    public List<BestSeller> BestSellers(DateTime from, DateTime toExclusive, int take)
    {
        var rows = _db.OrderItems.AsNoTracking()
            .Where(i => i.Order.Status == OrderStatus.Completed && i.Order.OrderDate >= from && i.Order.OrderDate < toExclusive)
            .Select(i => new { i.ProductID, i.Product.Name, i.Product.Flavor, i.Quantity, i.Subtotal }).ToList();
        return rows.GroupBy(r => r.ProductID)
            .Select(g =>
            {
                var f = g.First();
                return new BestSeller
                {
                    Name = string.IsNullOrWhiteSpace(f.Flavor) ? f.Name : f.Name + " - " + f.Flavor,
                    Quantity = g.Sum(r => r.Quantity),
                    Revenue = g.Sum(r => r.Subtotal)
                };
            })
            .OrderByDescending(b => b.Quantity).ThenByDescending(b => b.Revenue)
            .Take(take).ToList();
    }

    public ReportData Build(RangeInfo range)
    {
        var from = range.From;
        var toEx = range.ToExclusive;
        var orders = CompletedOrders(from, toEx);
        var exp = ExpenseRows(from, toEx);
        var dayCount = (range.To.Date - range.From.Date).TotalDays + 1;
        var byMonth = dayCount > 62;

        Func<DateTime, string> keyOf = d => byMonth ? d.ToString("yyyy-MM") : d.ToString("yyyy-MM-dd");
        var rows = new Dictionary<string, DayRow>();
        foreach (var o in orders)
        {
            var k = keyOf(o.OrderDate);
            if (!rows.ContainsKey(k)) rows[k] = new DayRow { Label = k };
            var r = rows[k];
            r.Orders++;
            r.Sales += o.TotalAmount - o.DeliveryFee;
            r.Delivery += o.DeliveryFee;
            r.Cogs += o.TotalCost;
        }
        foreach (var e in exp)
        {
            var k = keyOf(e.Key);
            if (!rows.ContainsKey(k)) rows[k] = new DayRow { Label = k };
            rows[k].Expenses += e.Value;
        }

        return new ReportData
        {
            Range = range,
            Overall = Compute(Epoch, Far),
            Period = MakeTotals(orders, exp),
            ByMonth = byMonth,
            Rows = rows.Values.OrderByDescending(r => r.Label).ToList(),
            Pay = MakePay(orders),
            Best = BestSellers(from, toEx, 10),
            Online = OnlineCountsFor(from, toEx)
        };
    }
}
