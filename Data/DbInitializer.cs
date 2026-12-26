using System.Data.Common;
using System.Text.RegularExpressions;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Data;

public static class DbInitializer
{
    private static readonly string[] AllTables =
    {
        "Users", "Categories", "SubCategories", "StockPools", "StockPoolLogs", "OptionGroups", "OptionGroupItems",
        "Products", "ProductVariantOptions", "Orders", "OrderItems", "InventoryLogs", "Expenses", "AppSettings",
        "DeviceSubscriptions", "AuditLogs", "DataProtectionKeys", "PaymentAccounts"
    };

    /// <summary>Retries up to 6 times, 4 s apart, so a sleeping database has time to wake up.</summary>
    public static async Task InitializeAsync(IServiceProvider services, ILogger log)
    {
        const int attempts = 6;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Run(db, log);
                log.LogInformation("Database ready ({Provider}).", db.Database.ProviderName);
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Database initialization attempt {Attempt}/{Max} failed", attempt, attempts);
                if (attempt == attempts) throw;
                await Task.Delay(TimeSpan.FromSeconds(4));
            }
        }
    }

    private static void Run(AppDbContext db, ILogger log)
    {
        var failed = new List<string>();
        var statements = BuildCreateStatements(db);

        if (db.IsNpgsql)
        {
            // EnsureCreated does nothing on a Supabase project (it always has tables), so run the script ourselves.
            foreach (var s in statements) TryExec(db, s, failed, log);
            RunPostgresUpgrades(db);
            foreach (var s in failed.ToList())
            {
                try { Exec(db, s); failed.Remove(s); }
                catch (Exception ex) { log.LogWarning("Schema statement still failing: {Msg}", ex.Message); }
            }
            EnableRowLevelSecurity(db, log);
        }
        else
        {
            db.Database.EnsureCreated();
            foreach (var s in statements) TryExec(db, s, failed, log);
            RunSqliteUpgrades(db);
            foreach (var s in failed.ToList())
            {
                try { Exec(db, s); failed.Remove(s); }
                catch (Exception ex) { log.LogWarning("Schema statement still failing: {Msg}", ex.Message); }
            }
        }

        SeedUsers(db, log);
        db.Database.CloseConnection();
    }

    private static List<string> BuildCreateStatements(AppDbContext db)
    {
        var script = db.Database.GenerateCreateScript();
        var parts = Regex.Split(script, @";\s*\r?\n");
        var list = new List<string>();
        foreach (var raw in parts)
        {
            var lines = raw.Split('\n').Where(l => !l.TrimStart().StartsWith("--"));
            var stmt = string.Join("\n", lines).Trim().TrimEnd(';').Trim();
            if (stmt.Length == 0) continue;
            stmt = Regex.Replace(stmt, @"^CREATE TABLE\s+(?!IF NOT EXISTS)", "CREATE TABLE IF NOT EXISTS ", RegexOptions.IgnoreCase);
            stmt = Regex.Replace(stmt, @"^CREATE\s+(UNIQUE\s+)?INDEX\s+(?!IF NOT EXISTS)", m => "CREATE " + m.Groups[1].Value + "INDEX IF NOT EXISTS ", RegexOptions.IgnoreCase);
            list.Add(stmt);
        }
        return list;
    }

    private static void Exec(AppDbContext db, string sql)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object Scalar(AppDbContext db, string sql)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void TryExec(AppDbContext db, string sql, List<string> failed, ILogger log)
    {
        try { Exec(db, sql); }
        catch (Exception ex)
        {
            failed.Add(sql);
            log.LogDebug("Schema statement deferred: {Msg}", ex.Message);
        }
    }

    private static void RunPostgresUpgrades(AppDbContext db)
    {
        var sql = new[]
        {
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"StockPoolID\" integer NULL",
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"PoolUnits\" integer NOT NULL DEFAULT 1",
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"SubCategoryID\" integer NULL",
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"OptionGroupID\" integer NULL",
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"OverrideOptions\" boolean NOT NULL DEFAULT false",
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"IsAvailable\" boolean NOT NULL DEFAULT true",
            "ALTER TABLE \"Products\" ADD COLUMN IF NOT EXISTS \"ImagePath\" character varying(500) NULL",
            "ALTER TABLE \"OrderItems\" ADD COLUMN IF NOT EXISTS \"StockPoolID\" integer NULL",
            "ALTER TABLE \"OrderItems\" ADD COLUMN IF NOT EXISTS \"PoolPieces\" integer NOT NULL DEFAULT 0",
            "ALTER TABLE \"OrderItems\" ADD COLUMN IF NOT EXISTS \"VariantOptionId\" integer NULL",
            "ALTER TABLE \"OrderItems\" ADD COLUMN IF NOT EXISTS \"VariantLabel\" character varying(60) NULL",
            "ALTER TABLE \"Orders\" ADD COLUMN IF NOT EXISTS \"ReceiptPath\" character varying(500) NULL"
        };
        foreach (var s in sql) Exec(db, s);
    }

    private static bool SqliteColumnExists(AppDbContext db, string table, string column)
    {
        var r = Scalar(db, "SELECT COUNT(*) FROM pragma_table_info('" + table + "') WHERE name = '" + column + "'");
        return Convert.ToInt32(r) > 0;
    }

    private static void SqliteAddColumn(AppDbContext db, string table, string column, string definition)
    {
        if (!SqliteColumnExists(db, table, column))
            Exec(db, "ALTER TABLE \"" + table + "\" ADD COLUMN \"" + column + "\" " + definition);
    }

    private static void RunSqliteUpgrades(AppDbContext db)
    {
        SqliteAddColumn(db, "Products", "StockPoolID", "INTEGER NULL");
        SqliteAddColumn(db, "Products", "PoolUnits", "INTEGER NOT NULL DEFAULT 1");
        SqliteAddColumn(db, "Products", "SubCategoryID", "INTEGER NULL");
        SqliteAddColumn(db, "Products", "OptionGroupID", "INTEGER NULL");
        SqliteAddColumn(db, "Products", "OverrideOptions", "INTEGER NOT NULL DEFAULT 0");
        SqliteAddColumn(db, "Products", "IsAvailable", "INTEGER NOT NULL DEFAULT 1");
        SqliteAddColumn(db, "Products", "ImagePath", "TEXT NULL");
        SqliteAddColumn(db, "OrderItems", "StockPoolID", "INTEGER NULL");
        SqliteAddColumn(db, "OrderItems", "PoolPieces", "INTEGER NOT NULL DEFAULT 0");
        SqliteAddColumn(db, "OrderItems", "VariantOptionId", "INTEGER NULL");
        SqliteAddColumn(db, "OrderItems", "VariantLabel", "TEXT NULL");
        SqliteAddColumn(db, "Orders", "ReceiptPath", "TEXT NULL");
    }

    private static void EnableRowLevelSecurity(AppDbContext db, ILogger log)
    {
        foreach (var t in AllTables)
        {
            try { Exec(db, "ALTER TABLE \"" + t + "\" ENABLE ROW LEVEL SECURITY"); }
            catch (Exception ex) { log.LogWarning("RLS for {Table} not enabled: {Msg}", t, ex.Message); }
        }
    }

    private static void SeedUsers(AppDbContext db, ILogger log)
    {
        var adminPw = Environment.GetEnvironmentVariable("ADMIN_PASSWORD");
        var cashierPw = Environment.GetEnvironmentVariable("CASHIER_PASSWORD");
        var usingDefault = false;
        if (string.IsNullOrEmpty(adminPw)) { adminPw = "admin123"; usingDefault = true; }
        if (string.IsNullOrEmpty(cashierPw)) { cashierPw = "cashier123"; usingDefault = true; }

        var created = false;
        if (!db.Users.Any(u => u.Username == "admin"))
        {
            db.Users.Add(new User { Username = "admin", PasswordHash = PasswordHasher.Hash(adminPw), Role = Roles.Admin });
            created = true;
        }
        if (!db.Users.Any(u => u.Username == "cashier"))
        {
            db.Users.Add(new User { Username = "cashier", PasswordHash = PasswordHasher.Hash(cashierPw), Role = Roles.Cashier });
            created = true;
        }
        if (created) db.SaveChanges();
        if (usingDefault)
            log.LogWarning("Default passwords (admin123 / cashier123) are in use. Set ADMIN_PASSWORD and CASHIER_PASSWORD and change them.");
    }
}
