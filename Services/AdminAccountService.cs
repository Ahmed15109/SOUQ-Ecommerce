using System.Data;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed record StaffAccountInput(string Email, string FullName, string Password);
public sealed record AdminAccountCreationResult(string? UserId, IReadOnlyList<string> Errors)
{
    public bool Succeeded => UserId != null && Errors.Count == 0;
}

public sealed class AdminAccountService(IServiceScopeFactory scopes, IDbContextFactory<AppDbContext> factory, TimeProvider clock)
{
    public Task<AdminAccountCreationResult> CreateAsync(string email, string fullName, string password, string actor, CancellationToken ct = default, string role = AppRoles.Admin)
    {
        if (role is not (AppRoles.Admin or AppRoles.OperationsAdmin or AppRoles.OrderOperations)) throw new CommerceRuleException("اختر صلاحية متاحة لهذا الحساب.");
        var id = Guid.NewGuid().ToString(); // Same identity if a committed transaction must be retried.
        return ExecuteAsync(async (db, users) =>
        {
            if (await db.Users.AnyAsync(x => x.Id == id, ct))
                return new AdminAccountCreationResult(id, []);
            if (!await db.Roles.AnyAsync(x => x.Name == role, ct))
                throw new CommerceRuleException("صلاحية الحساب غير مهيأة. يرجى تهيئة صلاحيات النظام أولًا.");
            var user = new ApplicationUser { Id = id, UserName = email.Trim(), Email = email.Trim(), EmailConfirmed = true, FullName = fullName.Trim(), CreatedAtUtc = clock.GetUtcNow().UtcDateTime, MustChangePassword = true };
            var creation = await users.CreateAsync(user, password);
            if (!creation.Succeeded)
                return new AdminAccountCreationResult(null, creation.Errors.Select(error => error.Description).ToArray());
            Check(await users.AddToRoleAsync(user, role));
            BusinessAudit.Add(db, clock, actor, "Admin.Created", "Account", user.Id);
            return new AdminAccountCreationResult(id, []);
        }, ct);
    }

    public Task<IReadOnlyList<string>> CreateBatchAsync(
        IReadOnlyList<StaffAccountInput> accounts,
        string actor,
        string role,
        CancellationToken ct = default)
    {
        if (accounts.Count == 0) return Task.FromResult<IReadOnlyList<string>>([]);
        if (role is not (AppRoles.Admin or AppRoles.OperationsAdmin or AppRoles.OrderOperations))
            throw new CommerceRuleException("اختر صلاحية متاحة لهذه الحسابات.");

        var pending = accounts.Select(account => (Account: account, Id: Guid.NewGuid().ToString())).ToArray();
        return ExecuteAsync<IReadOnlyList<string>>(async (db, users) =>
        {
            if (!await db.Roles.AnyAsync(x => x.Name == role, ct))
                throw new CommerceRuleException("صلاحية الحساب غير مهيأة. يرجى تهيئة صلاحيات النظام أولًا.");

            var ids = new List<string>(pending.Length);
            foreach (var item in pending)
            {
                if (await db.Users.AnyAsync(x => x.Id == item.Id, ct))
                {
                    ids.Add(item.Id);
                    continue;
                }

                var user = new ApplicationUser
                {
                    Id = item.Id,
                    UserName = item.Account.Email.Trim(),
                    Email = item.Account.Email.Trim(),
                    EmailConfirmed = true,
                    FullName = item.Account.FullName.Trim(),
                    CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                    MustChangePassword = true
                };
                Check(await users.CreateAsync(user, item.Account.Password));
                Check(await users.AddToRoleAsync(user, role));
                BusinessAudit.Add(db, clock, actor, "Admin.Created", "Account", user.Id);
                ids.Add(user.Id);
            }
            return ids;
        }, ct);
    }

    public Task<string> ToggleLockoutAsync(string id, string actor, CancellationToken ct = default)
    {
        bool? desiredLockout = null;
        return ExecuteAsync(async (db, users) =>
        {
            if (id == actor) throw new CommerceRuleException("لا يمكنك تعطيل حسابك الحالي.");
            var user = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {id}").SingleOrDefaultAsync(ct);
            if (user == null || (!await users.IsInRoleAsync(user, AppRoles.Admin) && !await users.IsInRoleAsync(user, AppRoles.OperationsAdmin) && !await users.IsInRoleAsync(user, AppRoles.OrderOperations)) || await users.IsInRoleAsync(user, AppRoles.SuperAdmin))
                throw new CommerceRuleException("الحساب غير متاح لهذه العملية.");
            var locked = await users.IsLockedOutAsync(user);
            desiredLockout ??= !locked;
            if (locked == desiredLockout) return id;
            Check(await users.SetLockoutEndDateAsync(user, desiredLockout.Value ? DateTimeOffset.MaxValue : null));
            Check(await users.UpdateSecurityStampAsync(user));
            BusinessAudit.Add(db, clock, actor, desiredLockout.Value ? "Admin.Disabled" : "Admin.Enabled", "Account", id);
            return id;
        }, ct);
    }

    private async Task<T> ExecuteAsync<T>(Func<AppDbContext, UserManager<ApplicationUser>, Task<T>> operation, CancellationToken ct)
    {
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await operation(db, users);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        });
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw new CommerceRuleException(string.Join(" ", result.Errors.Select(x => x.Description)));
    }
}
