using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;

namespace ChicksNDrip.Models;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Cashier = "Cashier";
}

public static class OrderStatus
{
    public const string Pending = "Pending";
    public const string Completed = "Completed";
    public const string Voided = "Voided";
    public const string Cancelled = "Cancelled";
}

public static class Fulfillment
{
    public const string Waiting = "Waiting";
    public const string Preparing = "Preparing";
    public const string OnTheWay = "OnTheWay";
    public const string Delivered = "Delivered";
    public const string Cancelled = "Cancelled";
}

public class User
{
    public int UserID { get; set; }
    public string Username { get; set; }
    public string PasswordHash { get; set; }
    public string Role { get; set; }
}

public class Category
{
    public int CategoryID { get; set; }
    public string CategoryName { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsTest { get; set; }
    public List<Product> Products { get; set; } = new();
    public List<SubCategory> SubCategories { get; set; } = new();
}

public class SubCategory
{
    public int SubCategoryID { get; set; }
    public int CategoryID { get; set; }
    public Category Category { get; set; }
    public string Name { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class StockPool
{
    public int StockPoolID { get; set; }
    public string Name { get; set; }
    public string Unit { get; set; } = "pcs";
    public int Quantity { get; set; }
    public int LowStockThreshold { get; set; }
    public bool IsTest { get; set; }
}

public class StockPoolLog
{
    public int StockPoolLogID { get; set; }
    public int StockPoolID { get; set; }
    public StockPool StockPool { get; set; }
    public int? ProductID { get; set; }
    public int? OrderID { get; set; }
    public string ActionType { get; set; }
    public int QuantityChanged { get; set; }
    public DateTime DateLogged { get; set; }
}

public class OptionGroup
{
    public int OptionGroupID { get; set; }
    public string Name { get; set; }
    public bool IsActive { get; set; } = true;
    public List<OptionGroupItem> Items { get; set; } = new();
}

public class OptionGroupItem
{
    public int OptionGroupItemID { get; set; }
    public int OptionGroupID { get; set; }
    public OptionGroup OptionGroup { get; set; }
    public string Label { get; set; }
    public decimal Price { get; set; }
    public int PoolUnits { get; set; } = 1;
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Product
{
    public int ProductID { get; set; }
    public int CategoryID { get; set; }
    public Category Category { get; set; }
    public string Name { get; set; }
    public string Flavor { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal CostPrice { get; set; }
    public int StockQuantity { get; set; }
    public int LowStockThreshold { get; set; }
    public int? StockPoolID { get; set; }
    public StockPool StockPool { get; set; }
    public int PoolUnits { get; set; } = 1;
    public int? SubCategoryID { get; set; }
    public SubCategory SubCategory { get; set; }
    public int? OptionGroupID { get; set; }
    public OptionGroup OptionGroup { get; set; }
    public bool OverrideOptions { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsTest { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string ImagePath { get; set; }
    public List<ProductVariantOption> VariantOptions { get; set; } = new();

    public string Label => string.IsNullOrWhiteSpace(Flavor) ? Name : Name + " - " + Flavor;
}

public class ProductVariantOption
{
    public int ProductVariantOptionID { get; set; }
    public int ProductID { get; set; }
    public Product Product { get; set; }
    public string Label { get; set; }
    public decimal Price { get; set; }
    public int PoolUnits { get; set; } = 1;
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Order
{
    public int OrderID { get; set; }
    public string OrderNumber { get; set; }
    public DateTime OrderDate { get; set; }
    public string OrderType { get; set; }
    public string DiscountType { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal DeliveryFee { get; set; }
    public string PaymentMethod { get; set; }
    public string BankName { get; set; }
    public bool IsTest { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TotalCost { get; set; }
    public decimal CashTendered { get; set; }
    public decimal ChangeAmount { get; set; }
    public int? CashierID { get; set; }
    public User Cashier { get; set; }
    public string Status { get; set; }
    public string Source { get; set; }
    public string FulfillmentStatus { get; set; }
    public string CustomerName { get; set; }
    public string CustomerPhone { get; set; }
    public string DeliveryAddress { get; set; }
    public string CustomerNotes { get; set; }
    public string PaymentReference { get; set; }
    public string ReceiptPath { get; set; }
    public string PublicToken { get; set; }
    public DateTime? StatusUpdatedAt { get; set; }
    public List<OrderItem> Items { get; set; } = new();
}

public class OrderItem
{
    public int OrderItemID { get; set; }
    public int OrderID { get; set; }
    public Order Order { get; set; }
    public int ProductID { get; set; }
    public Product Product { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Subtotal { get; set; }
    public int? StockPoolID { get; set; }
    public int PoolPieces { get; set; }
    public int? VariantOptionId { get; set; }
    public string VariantLabel { get; set; }
}

public class InventoryLog
{
    public int LogID { get; set; }
    public int ProductID { get; set; }
    public Product Product { get; set; }
    public string ActionType { get; set; }
    public int QuantityChanged { get; set; }
    public decimal UnitCost { get; set; }
    public DateTime DateLogged { get; set; }
    public int? OrderID { get; set; }
}

public class Expense
{
    public int ExpenseID { get; set; }
    public DateTime ExpenseDate { get; set; }
    public string Category { get; set; }
    public string Description { get; set; }
    public decimal Amount { get; set; }
    public bool IsTest { get; set; }
}

public class AppSetting
{
    public string Key { get; set; }
    public string Value { get; set; }
}

public class DeviceSubscription
{
    public int DeviceSubscriptionID { get; set; }
    public string Endpoint { get; set; }
    public string P256dh { get; set; }
    public string Auth { get; set; }
    public int? UserID { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AuditLog
{
    public int AuditLogID { get; set; }
    public string TableName { get; set; }
    public string RecordID { get; set; }
    public string Action { get; set; }
    public string OldValues { get; set; }
    public string PerformedBy { get; set; }
    public string Reason { get; set; }
    public DateTime Timestamp { get; set; }
}

/// <summary>A GCash or online bank account the customers can pay to. Shown on the customer checkout.</summary>
public class PaymentAccount
{
    public int PaymentAccountID { get; set; }
    /// <summary>"GCash" or "Online Bank".</summary>
    public string Kind { get; set; }
    /// <summary>Display name, e.g. "GCash" or "BDO".</summary>
    public string Label { get; set; }
    public string AccountName { get; set; }
    public string AccountNumber { get; set; }
    public string QrPath { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}
