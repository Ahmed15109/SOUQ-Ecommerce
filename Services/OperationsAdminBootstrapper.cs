using System.ComponentModel.DataAnnotations;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class OperationsAdminBootstrapper(
    IConfiguration configuration,
    AppDbContext db,
    UserManager<ApplicationUser> users,
    AdminAccountService accounts,
    ILogger<OperationsAdminBootstrapper> logger)
{
    public async Task BootstrapAsync(CancellationToken cancellationToken = default)
    {
        var settings = configuration.GetSection(OperationsAdminBootstrapSettings.SectionName)
            .Get<OperationsAdminBootstrapSettings>() ?? new OperationsAdminBootstrapSettings();
        if (settings.Accounts.Count != 2)
            throw new InvalidOperationException("OperationsAdmin bootstrap requires exactly two configured accounts.");

        foreach (var account in settings.Accounts)
        {
            Validator.ValidateObject(account, new ValidationContext(account), validateAllProperties: true);
            if (string.IsNullOrWhiteSpace(account.TemporaryPassword))
                throw new InvalidOperationException("Every OperationsAdmin bootstrap account requires a temporary password supplied through the secret store.");

            var candidate = new ApplicationUser { UserName = account.Email.Trim(), Email = account.Email.Trim(), FullName = account.FullName.Trim() };
            foreach (var validator in users.PasswordValidators)
            {
                var validation = await validator.ValidateAsync(users, candidate, account.TemporaryPassword);
                if (!validation.Succeeded)
                    throw new InvalidOperationException("An OperationsAdmin bootstrap temporary password does not satisfy the configured password policy.");
            }
        }

        var normalizedEmails = settings.Accounts
            .Select(account => users.NormalizeEmail(account.Email.Trim()))
            .ToArray();
        if (normalizedEmails.Distinct(StringComparer.Ordinal).Count() != 2)
            throw new InvalidOperationException("OperationsAdmin bootstrap account emails must be distinct.");

        var existingOperationsEmails = await (
            from membership in db.UserRoles
            join role in db.Roles on membership.RoleId equals role.Id
            join user in db.Users on membership.UserId equals user.Id
            where role.Name == AppRoles.OperationsAdmin
            select user.NormalizedEmail).ToListAsync(cancellationToken);
        if (existingOperationsEmails.Any(email => email == null || !normalizedEmails.Contains(email, StringComparer.Ordinal)))
            throw new InvalidOperationException("An OperationsAdmin account exists outside the two-account bootstrap configuration; no accounts were changed.");

        var missingAccounts = new List<OperationsAdminBootstrapAccount>();
        foreach (var account in settings.Accounts)
        {
            var user = await users.FindByEmailAsync(account.Email.Trim());
            if (user == null)
            {
                missingAccounts.Add(account);
                continue;
            }

            var roles = await users.GetRolesAsync(user);
            if (!roles.Contains(AppRoles.OperationsAdmin) ||
                roles.Any(role => role is AppRoles.Admin or AppRoles.SuperAdmin or AppRoles.OrderOperations))
                throw new InvalidOperationException("A configured OperationsAdmin email belongs to an account with incompatible privileges; no role changes were made.");
        }

        await accounts.CreateBatchAsync(
            missingAccounts.Select(account => new StaffAccountInput(
                account.Email, account.FullName, account.TemporaryPassword)).ToArray(),
            "system:operations-bootstrap",
            AppRoles.OperationsAdmin,
            cancellationToken);

        logger.LogInformation("OperationsAdmin bootstrap verified exactly two accounts. Temporary credentials were not logged.");
    }
}
