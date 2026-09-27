using System.ComponentModel.DataAnnotations;
using EcommerceApp.Models;

namespace EcommerceApp.ViewModels;

public enum CollectionFilter { Unconfirmed, Collected, Completed }
public enum OrderPromotionFilter { None, Student, Coupon }

public sealed class AdminOrderFilter
{
    [EnumDataType(typeof(OrderStatus))] public OrderStatus? Status { get; set; }
    [StringLength(100)] public string? Customer { get; set; }
    [Range(1, int.MaxValue)] public int? OrderNumber { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? Through { get; set; }
    [EnumDataType(typeof(CollectionFilter))] public CollectionFilter? Collection { get; set; }
    [EnumDataType(typeof(OrderPromotionFilter))] public OrderPromotionFilter? Promotion { get; set; }
    [EnumDataType(typeof(RefundState))] public RefundState? Refund { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed class AdminOrderRow
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public OrderStatus Status { get; set; }
    public decimal Total { get; set; }
    public decimal Discount { get; set; }
    public decimal Delivery { get; set; }
    public bool Collected { get; set; }
    public bool Completed { get; set; }
    public bool Legacy { get; set; }
    public bool Student { get; set; }
    public PromotionKind? Promotion { get; set; }
    public string? Coupon { get; set; }
}

public sealed record AdminOrdersPage(AdminOrderFilter Filter, PagedResult<AdminOrderRow> Orders,
    Dictionary<OrderStatus, int> StatusCounts);
