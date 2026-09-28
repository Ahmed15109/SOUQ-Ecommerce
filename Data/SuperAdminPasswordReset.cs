using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Identity;

namespace EcommerceApp.Data;

public static class SuperAdminPasswordReset
{
    public static async Task ResetAsync(
        UserManager<ApplicationUser> users,
        IConfiguration configuration,
        ILogger logger)
    {
        if (!configuration.GetValue<bool>("Operations:ResetSuperAdminPasswordOnly")) return;

        if (configuration.GetValue<bool>("Operations:SeedIdentityOnly") ||
            configuration.GetValue<bool>("Operations:BootstrapOperationsAdmins") ||
            configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup") ||
            configuration.GetValue<bool>("Database:SeedIdentityOnStartup"))
            throw new InvalidOperationException(
                "SuperAdmin password reset must run alone. Disable other one-off operations and database startup operations.");

        var email = configuration["SuperAdmin:Email"]?.Trim();
        var password = configuration["SuperAdmin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException(
                "SuperAdmin password reset requires SuperAdmin:Email and SuperAdmin:Password through secret configuration.");

        var user = await users.FindByEmailAsync(email);
        if (user == null)
            throw new InvalidOperationException("The configured SuperAdmin account does not exist. No password was changed.");
        if (!await users.IsInRoleAsync(user, AppRoles.SuperAdmin))
            throw new InvalidOperationException("The configured account is not a SuperAdmin. No password was changed.");

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, password);
        if (!result.Succeeded)
            // Identity error descriptions can contain account details; never include them here.
            throw new InvalidOperationException(
                "SuperAdmin password reset failed. Ensure the password satisfies the configured Identity password policy and the account is valid.");

        logger.LogInformation("SuperAdmin password reset completed; the one-off process will now exit.");
    }
}
