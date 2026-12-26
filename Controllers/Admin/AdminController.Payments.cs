using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

public partial class AdminController
{
    [HttpGet]
    public IActionResult Payments()
    {
        var list = _db.PaymentAccounts.AsNoTracking()
            .OrderByDescending(a => a.IsActive).ThenBy(a => a.Kind).ThenBy(a => a.Label).ThenBy(a => a.PaymentAccountID).ToList();
        return View(list);
    }

    [HttpPost]
    public async Task<IActionResult> SavePaymentAccount(int id, string kind, string label, string accountName, string accountNumber,
        bool isActive, bool removeQr, IFormFile qr)
    {
        kind = kind == "Online Bank" ? "Online Bank" : "GCash";
        label = Fmt.Clip(label, 60);
        if (kind == "GCash" && string.IsNullOrWhiteSpace(label)) label = "GCash";
        accountName = Fmt.Clip(accountName, 80);
        accountNumber = Fmt.Clip(accountNumber, 60);

        if (string.IsNullOrWhiteSpace(label)) { Err("Please enter the bank name."); return RedirectToAction("Payments"); }
        if (string.IsNullOrWhiteSpace(accountNumber)) { Err("Please enter the account or mobile number."); return RedirectToAction("Payments"); }

        PaymentAccount a = null;
        if (id > 0)
        {
            a = _db.PaymentAccounts.FirstOrDefault(x => x.PaymentAccountID == id);
            if (a == null) { Err("Payment account not found."); return RedirectToAction("Payments"); }
        }

        var error = ImageValidator.Check(qr, out var ext);
        if (error != null) { Err(error); return RedirectToAction("Payments"); }

        string newQr = null;
        if (qr != null && qr.Length > 0)
        {
            try { newQr = await _payFiles.SaveAsync(qr, ext, "qr-"); }
            catch (IOException) { Err("The QR image could not be saved. Please try again."); return RedirectToAction("Payments"); }
        }

        string oldQr = null;
        if (a == null)
        {
            a = new PaymentAccount { CreatedAt = AppClock.Now };
            _db.PaymentAccounts.Add(a);
        }
        else if (newQr != null || removeQr)
        {
            oldQr = a.QrPath;
        }

        a.Kind = kind;
        a.Label = label;
        a.AccountName = string.IsNullOrWhiteSpace(accountName) ? null : accountName;
        a.AccountNumber = accountNumber;
        a.IsActive = isActive;
        if (newQr != null) a.QrPath = newQr;
        else if (removeQr) a.QrPath = null;

        _db.SaveChanges();
        if (!string.IsNullOrEmpty(oldQr)) _payFiles.Delete(oldQr);
        Ok("Payment account saved.");
        return RedirectToAction("Payments");
    }

    [HttpPost]
    public IActionResult TogglePaymentAccount(int id)
    {
        var a = _db.PaymentAccounts.FirstOrDefault(x => x.PaymentAccountID == id);
        if (a == null) { Err("Payment account not found."); return RedirectToAction("Payments"); }
        a.IsActive = !a.IsActive;
        _db.SaveChanges();
        Ok(a.Label + (a.IsActive ? " is now shown to customers." : " is now hidden from customers."));
        return RedirectToAction("Payments");
    }

    private RemoveResult RemovePaymentAccount(int id, string reason, string by)
    {
        var a = _db.PaymentAccounts.FirstOrDefault(x => x.PaymentAccountID == id);
        if (a == null) return Fail("Payment account not found.");
        var details = new
        {
            summary = "Payment account " + a.Kind + " " + a.Label + " " + a.AccountNumber,
            kind = a.Kind,
            label = a.Label,
            accountName = a.AccountName,
            accountNumber = a.AccountNumber,
            isActive = a.IsActive
        };
        using var tx = _db.Database.BeginTransaction();
        _db.AuditLogs.Add(Audit.Make("PaymentAccounts", id.ToString(), "DELETE", details, by, reason));
        _db.SaveChanges();
        _db.PaymentAccounts.Where(x => x.PaymentAccountID == id).ExecuteDelete();
        tx.Commit();
        return Done("Payment account " + a.Label + " was removed. Past orders keep their payment details.", a.QrPath);
    }
}
