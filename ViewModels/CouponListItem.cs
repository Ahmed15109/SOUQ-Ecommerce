using EcommerceApp.Models;

namespace EcommerceApp.ViewModels;

public sealed class CouponListItem
{
    public Promotion Coupon { get; set; } = null!;
    public int Reserved { get; set; }
    public int Consumed { get; set; }
}
