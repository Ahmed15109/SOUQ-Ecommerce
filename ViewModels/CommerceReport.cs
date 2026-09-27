namespace EcommerceApp.ViewModels;

public sealed class CommerceReport
{
    public DateOnly From { get; set; }
    public DateOnly Through { get; set; }
    public int OrdersPlaced { get; set; }
    public int CompletedOrders { get; set; }
    public int LegacyDeliveredWithoutCompletion { get; set; }
    public decimal GrossSales { get; set; }
    public decimal Discounts { get; set; }
    public decimal MerchandiseRefunds { get; set; }
    public decimal NetSales => GrossSales - Discounts - MerchandiseRefunds;
    public decimal AverageOrder => CompletedOrders == 0 ? 0 : (GrossSales - Discounts) / CompletedOrders;
    public decimal DeliveryCollected { get; set; }
    public decimal DeliveryRefunded { get; set; }
    public int PurchasingCustomers { get; set; }
    public int NewRegistrations { get; set; }
    public int FirstPurchasers { get; set; }
    public int PurchasersWithUnknownHistory { get; set; }
    public int ReturningPurchasers { get; set; }
    public int PharmacyRequests { get; set; }
    public int VerifiedStudents { get; set; }
    public int PendingStudents { get; set; }
    public int RejectedApplications { get; set; }
    public int ExhaustedStudents { get; set; }
    public int StudentOrders { get; set; }
    public int ActiveStudents { get; set; }
    public int RepeatStudents { get; set; }
    public decimal StudentSales { get; set; }
    public decimal StudentDiscounts { get; set; }
    public int StudentReserved { get; set; }
    public int StudentConsumed { get; set; }
    public int StudentRemaining { get; set; }
    public int Units { get; set; }
    public decimal Kilograms { get; set; }
    public List<DepartmentPerformance> Departments { get; set; } = [];
    public List<CouponPerformance> Coupons { get; set; } = [];
}

public sealed class DepartmentPerformance
{
    public int? CategoryId { get; set; }
    public string Name { get; set; } = "Unknown / Legacy";
    public int Orders { get; set; }
    public decimal Gross { get; set; }
    public decimal Discount { get; set; }
    public decimal Refunds { get; set; }
    public decimal Net => Gross - Discount - Refunds;
    public int Units { get; set; }
    public decimal Kilograms { get; set; }
}
public sealed class CouponPerformance
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public int Orders { get; set; }
    public decimal Sales { get; set; }
    public decimal Discounts { get; set; }
    public int Reserved { get; set; }
    public int Consumed { get; set; }
    public int? Capacity { get; set; }
    public bool Enabled { get; set; }
}

public sealed class CustomerPerformance
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public DateTime? RegisteredAtUtc { get; set; }
    public int Orders { get; set; }
    public int Completed { get; set; }
    public decimal Collected { get; set; }
    public decimal MerchandiseSales { get; set; }
    public decimal AverageOrder => Completed == 0 ? 0 : MerchandiseSales / Completed;
    public decimal Refunded { get; set; }
    public DateTime? LastOrderUtc { get; set; }
    public bool Student { get; set; }
    public bool Disabled { get; set; }
    public int Promotions { get; set; }
}

public sealed class CouponCustomerUsage
{
    public string CustomerKey { get; set; } = "";
    public int Reserved { get; set; }
    public int Consumed { get; set; }
    public int Released { get; set; }
    public int CompletedOrders { get; set; }
    public decimal MerchandiseSales { get; set; }
    public decimal Discounts { get; set; }
}

public sealed class ProductPerformance
{
    public int ProductId { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Unknown / Legacy";
    public int Orders { get; set; }
    public int Units { get; set; }
    public decimal Kilograms { get; set; }
    public decimal Gross { get; set; }
    public decimal Discount { get; set; }
    public decimal Refunds { get; set; }
    public decimal Net => Gross - Discount - Refunds;
}
