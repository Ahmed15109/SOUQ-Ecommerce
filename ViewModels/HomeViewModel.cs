
using EcommerceApp.Models;

namespace EcommerceApp.ViewModels
{
    public class HomeViewModel
    {
        public List<Product> FeaturedProducts { get; set; } = new();
        public List<CategoryCardViewModel> Categories { get; set; } = new();
        public Dictionary<int, string> CategoryNames { get; set; } = new();
        public List<CategoryProductSectionViewModel> ProductSections { get; set; } = new();
    }

    public sealed class CategoryProductSectionViewModel
    {
        public int CategoryId { get; init; }
        public string Name { get; init; } = string.Empty;
        public List<Product> Products { get; init; } = new();
    }
}
