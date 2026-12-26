using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public partial class AdminController
{
    [HttpGet]
    public IActionResult Dashboard()
    {
        var today = AppClock.Today;
        var tomorrow = today.AddDays(1);

        var vm = new DashboardVm
        {
            Overall = _reports.Compute(ReportService.Epoch, ReportService.Far),
            OnlineOverall = _reports.OnlineSalesOverall(),
            Today = _reports.Compute(today, tomorrow),
            TodayPay = _reports.Payments(today, tomorrow),
            TodayOnline = _reports.OnlineCountsFor(today, tomorrow),
            Latest = _db.Orders.AsNoTracking().OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.OrderID).Take(8).ToList(),
            InProgress = _db.Orders.Count(o => o.Source == "Online" && o.Status == OrderStatus.Pending),
            TestCount = _db.Products.Count(p => p.IsTest) + _db.Categories.Count(c => c.IsTest)
                        + _db.StockPools.Count(p => p.IsTest) + _db.Expenses.Count(e => e.IsTest) + _db.Orders.Count(o => o.IsTest)
        };
        return View(vm);
    }

    [HttpGet]
    public IActionResult Reports(string range, string fromDate, string toDate)
    {
        var info = ReportService.Resolve(range ?? "today", fromDate, toDate);
        ViewBag.FromDate = info.From == ReportService.Epoch ? "" : info.From.ToString("yyyy-MM-dd");
        ViewBag.ToDate = info.To.ToString("yyyy-MM-dd");
        return View(_reports.Build(info));
    }

    [HttpGet]
    public IActionResult Records(string range, string fromDate, string toDate, string q, string source, string status, int page = 1)
    {
        var info = ReportService.Resolve(range ?? "month", fromDate, toDate);
        var from = info.From;
        var toEx = info.ToExclusive;

        IQueryable<Order> query = _db.Orders.AsNoTracking().Where(o => o.OrderDate >= from && o.OrderDate < toEx);
        if (source == "POS" || source == "Online") query = query.Where(o => o.Source == source);
        if (status == "Completed" || status == "Pending" || status == "Cancelled" || status == "Voided")
            query = query.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var ql = q.Trim().ToLowerInvariant();
            query = query.Where(o => o.OrderNumber.ToLower().Contains(ql)
                                     || (o.CustomerName != null && o.CustomerName.ToLower().Contains(ql))
                                     || (o.CustomerPhone != null && o.CustomerPhone.ToLower().Contains(ql)));
        }

        var lite = query.Select(o => new { o.Status, o.TotalAmount, o.DeliveryFee }).ToList();
        var completed = lite.Where(o => o.Status == OrderStatus.Completed).ToList();
        var sums = new RecordTotals
        {
            Count = lite.Count,
            Completed = completed.Count,
            Sales = completed.Sum(o => o.TotalAmount - o.DeliveryFee),
            Delivery = completed.Sum(o => o.DeliveryFee)
        };

        const int pageSize = 40;
        var totalPages = Math.Max(1, (int)Math.Ceiling(lite.Count / (double)pageSize));
        if (page < 1) page = 1;
        if (page > totalPages) page = totalPages;

        var rows = query.Include(o => o.Items).ThenInclude(i => i.Product)
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.OrderID)
            .Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var vm = new RecordsVm
        {
            Range = info,
            Q = q,
            Source = source,
            Status = status,
            Page = page,
            TotalPages = totalPages,
            Rows = rows,
            Sums = sums,
            Overall = _reports.Compute(ReportService.Epoch, ReportService.Far)
        };
        ViewBag.FromDate = info.From == ReportService.Epoch ? "" : info.From.ToString("yyyy-MM-dd");
        ViewBag.ToDate = info.To.ToString("yyyy-MM-dd");
        return View(vm);
    }

    [HttpPost]
    public IActionResult Void(int id, string returnUrl)
    {
        var order = _db.Orders.Include(o => o.Items).FirstOrDefault(o => o.OrderID == id);
        if (order == null) { Err("Order not found."); return Back(returnUrl, "Records"); }
        if (order.Status != OrderStatus.Completed && order.Status != OrderStatus.Pending)
        {
            Err("Only completed or pending orders can be voided.");
            return Back(returnUrl, "Records");
        }

        var now = AppClock.Now;
        var oldStatus = order.Status;
        using var tx = _db.Database.BeginTransaction();
        var rows = _db.Orders.Where(o => o.OrderID == id && o.Status == oldStatus)
            .ExecuteUpdate(s => s.SetProperty(o => o.Status, OrderStatus.Voided).SetProperty(o => o.StatusUpdatedAt, (DateTime?)now));
        if (rows == 0)
        {
            tx.Rollback();
            Err("This order was already changed.");
            return Back(returnUrl, "Records");
        }
        _orders.ReturnStock(order, now);
        _db.SaveChanges();
        tx.Commit();
        Ok("Order " + order.OrderNumber + " was voided and its stock was returned.");
        return Back(returnUrl, "Records");
    }
}
