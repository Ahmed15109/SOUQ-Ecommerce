
using System.ComponentModel.DataAnnotations;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EcommerceApp.ViewModels
{
    public class CheckoutViewModel
    {
        [Required(ErrorMessage = "الاسم الكامل مطلوب.")]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "رقم الهاتف مطلوب.")]
        [RegularExpression(@"^01[0125]\d{8}$", ErrorMessage = "رقم الهاتف المصري غير صحيح.")]
        public string Phone { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string City { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Area { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Street { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Building { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Notes { get; set; }

        [BindNever] public List<EcommerceApp.Models.Address> UserAddresses { get; set; } = new();
        public int? SelectedAddressId { get; set; }

        [BindNever] public List<CartItem> CartItems { get; set; } = new();
        public decimal Subtotal => CartItems.Sum(x => x.Total);
        [BindNever] public decimal DeliveryFee { get; set; }
        [BindNever] public decimal DiscountTotal { get; set; }
        [BindNever] public string PromotionLabel { get; set; } = "";
        [MaxLength(40)] public string? CouponCode { get; set; }
        [MaxLength(40)] public string? AppliedCouponCode { get; set; }
        public decimal? ReviewedTotal { get; set; }
        public int? ReviewedPromotionId { get; set; }
        public decimal GrandTotal => Subtotal - DiscountTotal + DeliveryFee;

        [Required]
        [StringLength(64, MinimumLength = 32)]
        public string IdempotencyKey { get; set; } = string.Empty;
    }
}
