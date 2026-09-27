using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class AccountPrivacyService(CommerceTransactionRunner transactions, IStudentDocumentStore documents,
    IFileUploadService uploads, TimeProvider clock)
{
    // Financial facts and canonical student identity survive; login and unnecessary personal data do not.
    public Task<int> AnonymizeAsync(string userId, string expectedSecurityStamp, CancellationToken ct = default) => transactions.ExecuteAsync(async db =>
    {
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync(ct)
            ?? throw new CommerceRuleException("الحساب غير موجود.");
        if (user.UserName?.StartsWith("deleted-", StringComparison.Ordinal) == true && user.PasswordHash == null &&
            user.Email == null && user.NormalizedEmail == null && user.LockoutEnd == DateTimeOffset.MaxValue) return 0;
        if (user.SecurityStamp != expectedSecurityStamp) throw new CommerceRuleException("تغير أمان الحساب. سجل الدخول مجددًا قبل الحذف.");
        if (await (from role in db.UserRoles join name in db.Roles on role.RoleId equals name.Id where role.UserId == userId && (name.Name == AppRoles.Admin || name.Name == AppRoles.SuperAdmin || name.Name == AppRoles.OperationsAdmin || name.Name == AppRoles.OrderOperations) select role).AnyAsync(ct))
            throw new CommerceRuleException("يجب إزالة صلاحيات الإدارة قبل إغلاق الحساب.");
        if (await db.Orders.AnyAsync(x => x.UserId == userId && x.Status != OrderStatus.Canceled && x.Status != OrderStatus.FailedDelivery && x.CompletedAtUtc == null, ct) ||
            await db.Refunds.AnyAsync(x => x.Order.UserId == userId && x.State == RefundState.Pending, ct) ||
            await db.PharmacyRequests.AnyAsync(x => x.UserId == userId && x.Status != PharmacyRequestStatus.Delivered && x.Status != PharmacyRequestStatus.Cancelled && x.Status != PharmacyRequestStatus.FailedDelivery, ct))
            throw new CommerceRuleException("تواصل مع الدعم لتسوية الطلبات أو الاستردادات النشطة قبل إغلاق الحساب.");

        var identity = await db.StudentIdentities.FromSqlInterpolated($"SELECT * FROM [StudentIdentities] WITH (UPDLOCK,HOLDLOCK) WHERE [CurrentUserId] = {userId}").SingleOrDefaultAsync(ct);
        if (identity != null) identity.CurrentUserId = null;
        var applications = await db.StudentApplications.Where(x => x.UserId == userId).ToListAsync(ct);
        foreach (var application in applications)
        {
            if (application.DocumentKey != null && !documents.Delete(application.DocumentKey))
                throw new CommerceRuleException("تعذر حذف مستند الطالب. يرجى المحاولة لاحقًا.");
            application.DocumentKey = null; application.ProtectedStudentNumber = null; application.UserId = null;
            application.Fingerprint = ""; // Only the canonical identity retains its anti-reset fingerprint.
            application.EvidenceDeletedAtUtc = clock.GetUtcNow().UtcDateTime;
            application.RetentionHold = false; application.HoldReason = null; application.DecisionReason = null;
            if (application.State == VerificationState.Pending) { application.State = VerificationState.Rejected; application.DecidedAtUtc = clock.GetUtcNow().UtcDateTime; }
        }
        foreach (var order in await db.Orders.Where(x => x.UserId == userId).ToListAsync(ct))
        {
            order.UserId = null; order.FullName = "Deleted customer"; order.Phone = ""; order.City = ""; order.Area = ""; order.Street = ""; order.Building = ""; order.Notes = "";
        }
        foreach (var request in await db.PharmacyRequests.Where(x => x.UserId == userId).ToListAsync(ct))
        {
            if (request.PrescriptionImagePath != null && uploads.TryGetPharmacyAttachment(request.PrescriptionImagePath, out _, out _, out _) && !uploads.DeleteFile(Path.GetFileName(request.PrescriptionImagePath)))
                throw new CommerceRuleException("تعذر حذف مرفق الصيدلية. حاول لاحقًا.");
            request.UserId = null; request.FullName = "Deleted customer"; request.UserPhone = null; request.Address = ""; request.Notes = null; request.PrescriptionImagePath = null;
        }
        db.Addresses.RemoveRange(await db.Addresses.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Carts.RemoveRange(await db.Carts.Where(x => x.UserId == userId).ToListAsync(ct));
        db.UserFavorites.RemoveRange(await db.UserFavorites.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Notifications.RemoveRange(await db.Notifications.Where(x => x.UserId == userId).ToListAsync(ct));
        db.NotificationReads.RemoveRange(await db.NotificationReads.Where(x => x.UserId == userId).ToListAsync(ct));
        db.PromotionCustomers.RemoveRange(await db.PromotionCustomers.Where(x => x.UserId == userId).ToListAsync(ct));
        db.UserClaims.RemoveRange(await db.UserClaims.Where(x => x.UserId == userId).ToListAsync(ct));
        db.UserLogins.RemoveRange(await db.UserLogins.Where(x => x.UserId == userId).ToListAsync(ct));
        db.UserTokens.RemoveRange(await db.UserTokens.Where(x => x.UserId == userId).ToListAsync(ct));
        db.UserRoles.RemoveRange(await db.UserRoles.Where(x => x.UserId == userId).ToListAsync(ct));
        user.FullName = "Deleted customer"; user.Email = null; user.NormalizedEmail = null; user.EmailConfirmed = false;
        user.PhoneNumber = null; user.PhoneNumberConfirmed = false; user.PasswordHash = null; user.TwoFactorEnabled = false;
        user.UserName = "deleted-" + Guid.NewGuid().ToString("N"); user.NormalizedUserName = user.UserName.ToUpperInvariant();
        user.CreatedAtUtc = null; user.LockoutEnabled = true; user.LockoutEnd = DateTimeOffset.MaxValue;
        user.SecurityStamp = Guid.NewGuid().ToString("N"); user.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        BusinessAudit.Add(db, clock, userId, "Account.Anonymized", "Account", userId, "Personal data removed; pseudonymous financial and student redemption facts retained.");
        return 1;
    }, ct);
}
