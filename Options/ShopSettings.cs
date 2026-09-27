using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Options
{
    public class ShopSettings
    {
        public const string SectionName = "ShopSettings";

        [Required]
        [MaxLength(100)]
        public string StoreName { get; set; } = "البركة";
        [Required, MaxLength(100)] public string EnglishName { get; set; } = "Al Baraka";
        [Required, Url] public string PublicOrigin { get; set; } = "https://marketalbaraka.com";
        [Required, MaxLength(300)] public string Description { get; set; } = "البركة — تسوق احتياجاتك اليومية مع التوصيل والدفع عند الاستلام.";
        public string LogoPath { get; set; } = "/img/al-baraka-logo.svg";
        public string FaviconPath { get; set; } = "/img/al-baraka-icon.svg";

        [Range(15, 15)]
        public decimal DeliveryFee { get; set; } = 15m;

        [MaxLength(20)]
        [RegularExpression(@"^\+?[0-9]{8,15}$")]
        public string ContactPhone { get; set; } = string.Empty;

        [EmailAddress]
        public string ContactEmail { get; set; } = string.Empty;

        [Url]
        public string WhatsAppChannelUrl { get; set; } = string.Empty;
    }
}
