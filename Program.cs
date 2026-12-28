using System.Globalization;
using System.Text.Json;
using System.Threading.RateLimiting;
using ChicksNDrip.Data;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Npgsql;
using Supabase.Extensions.DependencyInjection;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- database
static string BuildNpgsqlConnectionString(string url)
{
    var uri = new Uri(url);
    var userInfo = uri.UserInfo ?? "";
    var idx = userInfo.IndexOf(':');
    var user = idx >= 0 ? userInfo.Substring(0, idx) : userInfo;
    var pass = idx >= 0 ? userInfo.Substring(idx + 1) : "";
    var port = uri.Port > 0 ? uri.Port : 5432;
    var db = uri.AbsolutePath.Trim('/');
    if (string.IsNullOrWhiteSpace(db)) db = "postgres";
    var pgbouncer = uri.Query != null && uri.Query.IndexOf("pgbouncer=true", StringComparison.OrdinalIgnoreCase) >= 0;

    var csb = new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = port,
        Username = Uri.UnescapeDataString(user),
        Password = Uri.UnescapeDataString(pass),
        Database = Uri.UnescapeDataString(db),
        MaxPoolSize = 10,
        NoResetOnClose = port == 6543 || pgbouncer
    };
    if (uri.Host.IndexOf("supabase", StringComparison.OrdinalIgnoreCase) >= 0) csb.SslMode = SslMode.Require;
    return csb.ConnectionString;
}

var databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
if (!string.IsNullOrWhiteSpace(databaseUrl))
{
    var cs = BuildNpgsqlConnectionString(databaseUrl.Trim());
    builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs));
}
else
{
    var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";
    if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase) || provider.Equals("Npgsql", StringComparison.OrdinalIgnoreCase))
    {
        var cs = builder.Configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(cs)) throw new InvalidOperationException("ConnectionStrings:Default is required for the Postgres provider.");
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs));
    }
    else
    {
        var dataDir = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        var cs = "Data Source=" + Path.Combine(dataDir, "chicksndrip.db");
        builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(cs));
    }
}

// ---------------------------------------------------------------- web stack
builder.Services.AddControllersWithViews(o => { o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()); })
    .AddJsonOptions(o => { o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase; });

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 12 * 1024 * 1024;
});

builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "X-CSRF-Token";
    o.Cookie.Name = "cnd.af";
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddDataProtection()
    .SetApplicationName("ChicksNDrip")
    .PersistKeysToDbContext<AppDbContext>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Index";
        o.AccessDeniedPath = "/Account/Index";
        o.Cookie.Name = "cnd.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.SlidingExpiration = true;
        o.ExpireTimeSpan = TimeSpan.FromDays(14);
        o.Events.OnRedirectToLogin = ctx =>
        {
            if (ctx.Request.Headers["X-Requested-With"] == "fetch") ctx.Response.StatusCode = 401;
            else ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
        o.Events.OnRedirectToAccessDenied = ctx =>
        {
            if (ctx.Request.Headers["X-Requested-With"] == "fetch") ctx.Response.StatusCode = 403;
            else ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("place-order", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress != null ? ctx.Connection.RemoteIpAddress.ToString() : "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    o.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(new { error = "Too many orders from this device. Please wait a few minutes and try again." }, token);
    };
});

// ---------------------------------------------------------------- app services
var uploadDir = Environment.GetEnvironmentVariable("UPLOAD_PATH");
if (string.IsNullOrWhiteSpace(uploadDir))
{
    var webRoot = builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
    uploadDir = Path.Combine(webRoot, "uploads", "products");
}
uploadDir = Path.GetFullPath(uploadDir.Trim(), builder.Environment.ContentRootPath);
Directory.CreateDirectory(uploadDir);

builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddSingleton<PushService>();
builder.Services.AddSingleton<IImageStore>(sp =>
{
    var local = new LocalImageStore(uploadDir);
    var sbUrl = Environment.GetEnvironmentVariable("SUPABASE_URL");
    var sbKey = Environment.GetEnvironmentVariable("SUPABASE_SERVICE_KEY");
    if (!string.IsNullOrWhiteSpace(sbUrl) && !string.IsNullOrWhiteSpace(sbKey))
    {
        var bucket = Environment.GetEnvironmentVariable("SUPABASE_BUCKET");
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("SupabaseImageStore");
        return (IImageStore)new SupabaseImageStore(sbUrl.Trim(), sbKey.Trim(), bucket, local, log);
    }
    return (IImageStore)local;
});
builder.Services.AddSingleton(sp =>
{
    var webRoot = builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
    var paymentsDir = Path.GetFullPath(Path.Combine(webRoot, "uploads", "payments"), builder.Environment.ContentRootPath);
    return new PaymentFiles(paymentsDir, sp.GetRequiredService<IImageStore>());
});

var supabaseUrl = builder.Configuration["Supabase:Url"]
    ?? Environment.GetEnvironmentVariable("SUPABASE_URL");
var supabaseKey = builder.Configuration["Supabase:Key"]
    ?? Environment.GetEnvironmentVariable("SUPABASE_SERVICE_KEY")
    ?? Environment.GetEnvironmentVariable("SUPABASE_ANON_KEY");

if (!string.IsNullOrWhiteSpace(supabaseUrl) && !string.IsNullOrWhiteSpace(supabaseKey))
{
    builder.Services.AddSupabase(supabaseUrl.Trim(), supabaseKey.Trim());
}

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment()) app.UseDeveloperExceptionPage();
else app.UseExceptionHandler("/error");

var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadDir),
    RequestPath = "/uploads/products",
    ContentTypeProvider = contentTypes
});

app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture),
    SupportedCultures = new List<CultureInfo> { CultureInfo.InvariantCulture },
    SupportedUICultures = new List<CultureInfo> { CultureInfo.InvariantCulture }
});

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Text("ok", "text/plain")).AllowAnonymous();
app.MapGet("/error", () => Results.Content(
    "<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Something went wrong</title></head>" +
    "<body style=\"font-family:Inter,Arial,sans-serif;background:#FFFBEA;padding:40px;text-align:center\"><h1>Something went wrong</h1>" +
    "<p>Please go back and try again.</p><p><a href=\"/\">Back to home</a></p></body></html>", "text/html", System.Text.Encoding.UTF8)).AllowAnonymous();

app.MapGet("/todos", async (Supabase.Client supabase) =>
{
    await supabase.InitializeAsync();
    var response = await supabase.From<Todo>().Get();
    return Results.Ok(response.Models);
});

app.MapControllerRoute(name: "default", pattern: "{controller=Account}/{action=Index}/{id?}");

await DbInitializer.InitializeAsync(app.Services, app.Logger);

app.Run();