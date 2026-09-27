using System.Security.Claims;
using EcommerceApp.Helpers;
using Microsoft.AspNetCore.Authorization;

namespace EcommerceApp.Authorization;

public static class AppPermissions
{
    public const string ViewDashboard = nameof(ViewDashboard);
    public const string ManageOrders = nameof(ManageOrders);
    public const string ManageOrderPayments = nameof(ManageOrderPayments);
    public const string ManageProducts = nameof(ManageProducts);
    public const string AddProducts = nameof(AddProducts);
    public const string EditProducts = nameof(EditProducts);
    public const string DeleteProducts = nameof(DeleteProducts);
    public const string ManageCategories = nameof(ManageCategories);
    public const string DeleteCategories = nameof(DeleteCategories);
    public const string ManageInventory = nameof(ManageInventory);
    public const string ViewCustomers = nameof(ViewCustomers);
    public const string ManageStoreContent = nameof(ManageStoreContent);
    public const string ManageReports = nameof(ManageReports);
    public const string ManageRefunds = nameof(ManageRefunds);
    public const string ManageSensitiveUsers = nameof(ManageSensitiveUsers);
    public const string ManageAdministrators = nameof(ManageAdministrators);
    public const string ManageSystemSettings = nameof(ManageSystemSettings);

    public static readonly string[] All =
    [
        ViewDashboard, ManageOrders, ManageOrderPayments, ManageProducts, AddProducts,
        EditProducts, DeleteProducts, ManageCategories, DeleteCategories, ManageInventory,
        ViewCustomers, ManageStoreContent, ManageReports, ManageRefunds, ManageSensitiveUsers,
        ManageAdministrators, ManageSystemSettings
    ];
}

public static class AppPermissionMatrix
{
    private static readonly IReadOnlyDictionary<string, HashSet<string>> RolePermissions =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [AppRoles.SuperAdmin] = new(AppPermissions.All, StringComparer.Ordinal),
            [AppRoles.Admin] = new(
            [
                AppPermissions.ViewDashboard, AppPermissions.ManageOrders,
                AppPermissions.ManageOrderPayments, AppPermissions.ManageProducts,
                AppPermissions.AddProducts, AppPermissions.EditProducts,
                AppPermissions.DeleteProducts, AppPermissions.ManageCategories,
                AppPermissions.DeleteCategories, AppPermissions.ManageInventory,
                AppPermissions.ViewCustomers, AppPermissions.ManageStoreContent,
                AppPermissions.ManageReports, AppPermissions.ManageRefunds,
                AppPermissions.ManageSensitiveUsers
            ], StringComparer.Ordinal),
            [AppRoles.OperationsAdmin] = new(
            [
                AppPermissions.ViewDashboard, AppPermissions.ManageOrders,
                AppPermissions.ManageOrderPayments, AppPermissions.ManageProducts,
                AppPermissions.AddProducts, AppPermissions.EditProducts,
                AppPermissions.ManageCategories, AppPermissions.ManageInventory,
                AppPermissions.ViewCustomers, AppPermissions.ManageStoreContent
            ], StringComparer.Ordinal),
            [AppRoles.OrderOperations] = new(
            [
                AppPermissions.ViewDashboard, AppPermissions.ManageOrders
            ], StringComparer.Ordinal)
        };

    public static bool HasPermission(ClaimsPrincipal user, string permission) =>
        RolePermissions.Any(entry => user.IsInRole(entry.Key) && entry.Value.Contains(permission));

    public static IReadOnlyCollection<string> ForRole(string role) =>
        RolePermissions.TryGetValue(role, out var permissions) ? permissions : [];
}

public sealed record AppPermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed class AppPermissionAuthorizationHandler : AuthorizationHandler<AppPermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AppPermissionRequirement requirement)
    {
        if (AppPermissionMatrix.HasPermission(context.User, requirement.Permission))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
