namespace EcommerceApp.Helpers
{
    public static class AppRoles
    {
        public const string Admin = "Admin";
        public const string SuperAdmin = "SuperAdmin";
        public const string OperationsAdmin = "OperationsAdmin";
        public const string OrderOperations = "OrderOperations";
        public const string OrderStaff = "Admin,SuperAdmin,OperationsAdmin,OrderOperations";

        public static bool IsOrderStaff(System.Security.Claims.ClaimsPrincipal user) =>
            user.IsInRole(Admin) || user.IsInRole(SuperAdmin) || user.IsInRole(OperationsAdmin) || user.IsInRole(OrderOperations);
        public static bool IsAdministrator(System.Security.Claims.ClaimsPrincipal user) =>
            user.IsInRole(Admin) || user.IsInRole(SuperAdmin);

        public const string User = "User";

        public const string AdminOrSuperAdmin = "Admin,SuperAdmin";
    }
}
