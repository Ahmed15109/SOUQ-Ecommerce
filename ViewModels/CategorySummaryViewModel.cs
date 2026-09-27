namespace EcommerceApp.ViewModels;

public sealed class CategorySummaryViewModel
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public int ProductCount { get; init; }
    public bool CanDelete => ProductCount == 0;
}
