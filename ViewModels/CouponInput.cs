using System.ComponentModel.DataAnnotations;
using EcommerceApp.Models;

namespace EcommerceApp.ViewModels;

public sealed class CouponInput
{
    public int Id { get; set; }
    [Required, MaxLength(40)] public string Code { get; set; } = "";
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    public DiscountKind DiscountKind { get; set; }
    public decimal Value { get; set; }
    public decimal MinimumSubtotal { get; set; }
    public decimal? MaximumDiscount { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime? StartsAtCairo { get; set; }
    public DateTime? EndsAtCairo { get; set; }
    public int? GlobalLimit { get; set; }
    public int? PerCustomerLimit { get; set; }
    public PromotionAudience Audience { get; set; }
    [MaxLength(10000)] public string? CustomerIds { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
