using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Models
{
    public enum SellingMode
    {
        [Display(Name = "بالوحدة")]
        Normal = 0,
        [Display(Name = "بالوزن")]
        ByWeight = 1
    }
}
