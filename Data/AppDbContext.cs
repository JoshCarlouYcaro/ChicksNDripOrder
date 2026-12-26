using ChicksNDrip.Models;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Data;

public class AppDbContext : DbContext, IDataProtectionKeyContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<SubCategory> SubCategories { get; set; }
    public DbSet<StockPool> StockPools { get; set; }
    public DbSet<StockPoolLog> StockPoolLogs { get; set; }
    public DbSet<OptionGroup> OptionGroups { get; set; }
    public DbSet<OptionGroupItem> OptionGroupItems { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<ProductVariantOption> ProductVariantOptions { get; set; }
    public DbSet<Order> Orders { get; set; }
    public DbSet<PaymentAccount> PaymentAccounts { get; set; }
    public DbSet<OrderItem> OrderItems { get; set; }
    public DbSet<InventoryLog> InventoryLogs { get; set; }
    public DbSet<Expense> Expenses { get; set; }
    public DbSet<AppSetting> AppSettings { get; set; }
    public DbSet<DeviceSubscription> DeviceSubscriptions { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    public bool IsNpgsql => Database.ProviderName != null && Database.ProviderName.Contains("Npgsql");

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.UserID);
            e.Property(x => x.Username).HasMaxLength(50).IsRequired();
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.PasswordHash).IsRequired();
            e.Property(x => x.Role).HasMaxLength(20).IsRequired();
        });

        b.Entity<Category>(e =>
        {
            e.ToTable("Categories");
            e.HasKey(x => x.CategoryID);
            e.Property(x => x.CategoryName).HasMaxLength(80).IsRequired();
        });

        b.Entity<SubCategory>(e =>
        {
            e.ToTable("SubCategories");
            e.HasKey(x => x.SubCategoryID);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasOne(x => x.Category).WithMany(c => c.SubCategories).HasForeignKey(x => x.CategoryID).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StockPool>(e =>
        {
            e.ToTable("StockPools");
            e.HasKey(x => x.StockPoolID);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.Unit).HasMaxLength(20);
        });

        b.Entity<StockPoolLog>(e =>
        {
            e.ToTable("StockPoolLogs");
            e.HasKey(x => x.StockPoolLogID);
            e.Property(x => x.ActionType).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.OrderID);
            e.HasOne(x => x.StockPool).WithMany().HasForeignKey(x => x.StockPoolID).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OptionGroup>(e =>
        {
            e.ToTable("OptionGroups");
            e.HasKey(x => x.OptionGroupID);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
        });

        b.Entity<OptionGroupItem>(e =>
        {
            e.ToTable("OptionGroupItems");
            e.HasKey(x => x.OptionGroupItemID);
            e.Property(x => x.Label).HasMaxLength(60).IsRequired();
            e.Property(x => x.Price).HasColumnType("decimal(18,2)");
            
            e.HasOne(x => x.OptionGroup).WithMany(g => g.Items).HasForeignKey(x => x.OptionGroupID).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Product>(e =>
        {
            e.ToTable("Products");
            e.HasKey(x => x.ProductID);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Flavor).HasMaxLength(100);
            e.Property(x => x.SellingPrice).HasColumnType("decimal(18,2)");
            e.Property(x => x.CostPrice).HasColumnType("decimal(18,2)");
            e.Property(x => x.ImagePath).HasMaxLength(500);
            
            e.Property(x => x.IsAvailable);
            e.Ignore(x => x.Label);
            e.HasOne(x => x.Category).WithMany(c => c.Products).HasForeignKey(x => x.CategoryID).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.StockPool).WithMany().HasForeignKey(x => x.StockPoolID).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.SubCategory).WithMany().HasForeignKey(x => x.SubCategoryID).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OptionGroup).WithMany().HasForeignKey(x => x.OptionGroupID).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProductVariantOption>(e =>
        {
            e.ToTable("ProductVariantOptions");
            e.HasKey(x => x.ProductVariantOptionID);
            e.Property(x => x.Label).HasMaxLength(60).IsRequired();
            e.Property(x => x.Price).HasColumnType("decimal(18,2)");
            
            e.HasOne(x => x.Product).WithMany(p => p.VariantOptions).HasForeignKey(x => x.ProductID).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PaymentAccount>(e =>
        {
            e.ToTable("PaymentAccounts");
            e.HasKey(x => x.PaymentAccountID);
            e.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            e.Property(x => x.Label).HasMaxLength(60).IsRequired();
            e.Property(x => x.AccountName).HasMaxLength(80);
            e.Property(x => x.AccountNumber).HasMaxLength(60);
            e.Property(x => x.QrPath).HasMaxLength(500);
        });

        b.Entity<Order>(e =>
        {
            e.ToTable("Orders");
            e.HasKey(x => x.OrderID);
            e.Property(x => x.OrderNumber).HasMaxLength(30);
            e.Property(x => x.OrderType).HasMaxLength(20);
            e.Property(x => x.DiscountType).HasMaxLength(20);
            e.Property(x => x.DiscountAmount).HasColumnType("decimal(18,2)");
            e.Property(x => x.DeliveryFee).HasColumnType("decimal(18,2)");
            e.Property(x => x.PaymentMethod).HasMaxLength(20);
            e.Property(x => x.BankName).HasMaxLength(60);
            e.Property(x => x.TotalAmount).HasColumnType("decimal(18,2)");
            e.Property(x => x.TotalCost).HasColumnType("decimal(18,2)");
            e.Property(x => x.CashTendered).HasColumnType("decimal(18,2)");
            e.Property(x => x.ChangeAmount).HasColumnType("decimal(18,2)");
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.FulfillmentStatus).HasMaxLength(20);
            e.Property(x => x.CustomerName).HasMaxLength(60);
            e.Property(x => x.CustomerPhone).HasMaxLength(30);
            e.Property(x => x.DeliveryAddress).HasMaxLength(250);
            e.Property(x => x.CustomerNotes).HasMaxLength(300);
            e.Property(x => x.PaymentReference).HasMaxLength(60);
            e.Property(x => x.ReceiptPath).HasMaxLength(500);
            e.Property(x => x.PublicToken).HasMaxLength(40);
            e.HasIndex(x => x.OrderDate);
            e.HasIndex(x => new { x.Source, x.Status });
            e.HasIndex(x => x.PublicToken).IsUnique();
            e.HasOne(x => x.Cashier).WithMany().HasForeignKey(x => x.CashierID).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OrderItem>(e =>
        {
            e.ToTable("OrderItems");
            e.HasKey(x => x.OrderItemID);
            e.Property(x => x.UnitPrice).HasColumnType("decimal(18,2)");
            e.Property(x => x.UnitCost).HasColumnType("decimal(18,2)");
            e.Property(x => x.Subtotal).HasColumnType("decimal(18,2)");
            e.Property(x => x.VariantLabel).HasMaxLength(60);
            e.HasOne(x => x.Order).WithMany(o => o.Items).HasForeignKey(x => x.OrderID).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductID).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InventoryLog>(e =>
        {
            e.ToTable("InventoryLogs");
            e.HasKey(x => x.LogID);
            e.Property(x => x.ActionType).HasMaxLength(20).IsRequired();
            e.Property(x => x.UnitCost).HasColumnType("decimal(18,2)");
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductID).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Expense>(e =>
        {
            e.ToTable("Expenses");
            e.HasKey(x => x.ExpenseID);
            e.Property(x => x.Category).HasMaxLength(60).IsRequired();
            e.Property(x => x.Description).HasMaxLength(250);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            e.HasIndex(x => x.ExpenseDate);
        });

        b.Entity<AppSetting>(e =>
        {
            e.ToTable("AppSettings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(2000);
        });

        b.Entity<DeviceSubscription>(e =>
        {
            e.ToTable("DeviceSubscriptions");
            e.HasKey(x => x.DeviceSubscriptionID);
            e.Property(x => x.Endpoint).HasMaxLength(1000).IsRequired();
            e.Property(x => x.P256dh).HasMaxLength(200).IsRequired();
            e.Property(x => x.Auth).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Endpoint).IsUnique();
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLogs");
            e.HasKey(x => x.AuditLogID);
            e.Property(x => x.TableName).HasMaxLength(60).IsRequired();
            e.Property(x => x.RecordID).HasMaxLength(100).IsRequired();
            e.Property(x => x.Action).HasMaxLength(20).IsRequired();
            e.Property(x => x.PerformedBy).HasMaxLength(100);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => x.TableName);
        });

        if (IsNpgsql)
        {
            foreach (var entity in b.Model.GetEntityTypes())
            {
                foreach (var prop in entity.GetProperties())
                {
                    if (prop.ClrType == typeof(DateTime) || prop.ClrType == typeof(DateTime?))
                        prop.SetColumnType("timestamp without time zone");
                }
            }
        }
    }
}
