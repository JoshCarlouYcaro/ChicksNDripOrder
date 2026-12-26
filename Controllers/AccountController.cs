using System.Security.Claims;
using ChicksNDrip.Data;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace ChicksNDrip.Controllers;

public class AccountController : Controller
{
    private readonly AppDbContext _db;

    public AccountController(AppDbContext db)
    {
        _db = db;
    }

    private IActionResult HomeFor(ClaimsPrincipal user)
    {
        if (user.IsInRole(Roles.Admin)) return Redirect("/Admin/Dashboard");
        return Redirect("/Pos");
    }

    [HttpGet]
    public IActionResult Index(string returnUrl)
    {
        if (User.Identity != null && User.Identity.IsAuthenticated) return HomeFor(User);
        ViewBag.ReturnUrl = returnUrl;
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Index(string username, string password, bool keep, string returnUrl)
    {
        username = (username ?? "").Trim();
        var user = _db.Users.FirstOrDefault(u => u.Username == username);
        if (user == null || !PasswordHasher.Verify(password ?? "", user.PasswordHash))
        {
            await Task.Delay(400);
            ViewBag.Error = "Wrong username or password.";
            ViewBag.ReturnUrl = returnUrl;
            ViewBag.Username = username;
            return View();
        }

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("uid", user.UserID.ToString())
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        var props = new AuthenticationProperties { IsPersistent = keep };
        if (keep) props.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, props);

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return HomeFor(principal);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Redirect("/");
    }
}
