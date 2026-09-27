namespace EcommerceApp.Areas.Admin.ViewModels;

public sealed class AdminUserListItem
{
    public string Id { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public DateTimeOffset? LockoutEnd { get; init; }
    public string Role { get; set; } = string.Empty;
}
