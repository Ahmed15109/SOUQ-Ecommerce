using EcommerceApp.Models;
using EcommerceApp.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EcommerceApp.Services;

public sealed class StudentVerificationService(CommerceTransactionRunner transactions, StudentNumberProtector numbers,
    IStudentDocumentStore documents, TimeProvider clock, IOptions<StudentSettings> settings)
{
    public async Task<int> SubmitAsync(string userId, string number, IFormFile file, CancellationToken ct = default)
    {
        var normalized = StudentNumberProtector.Normalize(number);
        var fingerprint = numbers.Fingerprint(normalized);
        var protectedNumber = numbers.Protect(normalized);
        var upload = await documents.SaveAsync(file, ct);
        if (!upload.IsValid) throw new CommerceRuleException(upload.ErrorMessage ?? "تعذر رفع المستند.");
        try
        {
            return await transactions.ExecuteAsync(async db =>
            {
                var user = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync(ct);
                if (user == null || user.LockoutEnd > clock.GetUtcNow()) throw new CommerceRuleException("الحساب غير متاح.");
                await numbers.VerifyKeyAsync(db, ct);
                if (await db.StudentIdentities.AnyAsync(x => x.CurrentUserId == userId, ct) ||
                    await db.StudentApplications.AnyAsync(x => x.UserId == userId && x.State == VerificationState.Pending, ct))
                    throw new CommerceRuleException("لديك هوية طالب أو طلب قيد المراجعة بالفعل.");
                var application = new StudentVerificationApplication
                {
                    UserId = userId, Fingerprint = fingerprint, ProtectedStudentNumber = protectedNumber,
                    DocumentKey = upload.FilePath, SubmittedAtUtc = clock.GetUtcNow().UtcDateTime
                };
                db.StudentApplications.Add(application);
                await db.SaveChangesAsync(ct);
                BusinessAudit.Add(db, clock, userId, "Student.Submitted", "StudentApplication", application.Id);
                return application.Id;
            }, ct);
        }
        catch
        {
            // Never erase a committed submission after an ambiguous commit acknowledgment.
            var referenced = await transactions.ExecuteAsync(db => db.StudentApplications.AnyAsync(x => x.DocumentKey == upload.FilePath, CancellationToken.None), CancellationToken.None);
            if (!referenced) documents.Delete(upload.FilePath);
            throw;
        }
    }

    public Task<int> DecideAsync(int id, bool approve, string reason, byte[] version, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) throw new CommerceRuleException("اكتب سبب القرار دون بيانات شخصية إضافية.");
            await numbers.VerifyKeyAsync(db, ct);
            var application = await db.StudentApplications.FromSqlInterpolated($"SELECT * FROM [StudentApplications] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {id}").SingleOrDefaultAsync(ct)
                ?? throw new CommerceRuleException("الطلب غير موجود.");
            var state = approve ? VerificationState.Approved : VerificationState.Rejected;
            if (application.State == state) return id;
            if (application.State != VerificationState.Pending || version.Length == 0 || !application.RowVersion.SequenceEqual(version) || application.UserId == null)
                throw new CommerceRuleException("تم تحديث الطلب. أعد تحميل الصفحة.");
            if (approve)
            {
                if (application.DocumentKey == null || !documents.TryRead(application.DocumentKey, out _, out _))
                    throw new CommerceRuleException("مستند المراجعة غير متاح.");
                var identity = await db.StudentIdentities.FromSqlInterpolated($"SELECT * FROM [StudentIdentities] WITH (UPDLOCK,HOLDLOCK) WHERE [Fingerprint] = {application.Fingerprint}").SingleOrDefaultAsync(ct);
                if (identity != null) throw new CommerceRuleException("هذه الهوية مسجلة بالفعل. إعادة الربط تتطلب مسؤولًا أعلى وتحافظ على سجل الاستخدام.");
                if (await db.StudentIdentities.AnyAsync(x => x.CurrentUserId == application.UserId, ct))
                    throw new CommerceRuleException("الحساب مرتبط بهوية طالب بالفعل.");
                db.StudentIdentities.Add(new StudentIdentity { Fingerprint = application.Fingerprint, CurrentUserId = application.UserId, VerifiedAtUtc = clock.GetUtcNow().UtcDateTime });
            }
            application.State = state;
            application.DecidedAtUtc = clock.GetUtcNow().UtcDateTime;
            application.ReviewerId = actor;
            application.DecisionReason = reason.Trim();
            BusinessAudit.Add(db, clock, actor, approve ? "Student.Approved" : "Student.Rejected", "StudentApplication", id);
            return id;
        }, ct);

    public Task<int> SetHoldAsync(int id, bool hold, string reason, byte[] version, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            var application = await db.StudentApplications.FromSqlInterpolated($"SELECT * FROM [StudentApplications] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {id}").SingleOrDefaultAsync(ct)
                ?? throw new CommerceRuleException("الطلب غير موجود.");
            if (version.Length == 0 || !application.RowVersion.SequenceEqual(version)) throw new CommerceRuleException("أعد تحميل الطلب.");
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) throw new CommerceRuleException("حدد سبب الحفظ أو رفع الحفظ: نزاع أو تحقيق احتيال أو التزام قانوني.");
            if (hold && application.DocumentKey == null) throw new CommerceRuleException("تم حذف المستند بالفعل.");
            application.RetentionHold = hold;
            application.HoldReason = hold ? reason.Trim() : null;
            BusinessAudit.Add(db, clock, actor, hold ? "Student.EvidenceHold" : "Student.EvidenceHoldReleased", "StudentApplication", id, reason.Trim());
            return id;
        }, ct);

    // Only the SuperAdmin endpoint may call this after manually validating the new account's evidence.
    public Task<int> TransferAsync(int applicationId, string reason, byte[] version, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) throw new CommerceRuleException("حدد سبب نقل الهوية بعد التحقق اليدوي.");
            await numbers.VerifyKeyAsync(db, ct);
            var application = await db.StudentApplications.FromSqlInterpolated($"SELECT * FROM [StudentApplications] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {applicationId}").SingleOrDefaultAsync(ct)
                ?? throw new CommerceRuleException("الطلب غير موجود.");
            if (application.State != VerificationState.Pending || application.UserId == null || version.Length == 0 || !application.RowVersion.SequenceEqual(version))
                throw new CommerceRuleException("يلزم طلب معلق صالح. أعد تحميل الصفحة.");
            if (!documents.TryRead(application.DocumentKey, out _, out _)) throw new CommerceRuleException("يلزم مستند متاح للمراجعة.");
            var identity = await db.StudentIdentities.FromSqlInterpolated($"SELECT * FROM [StudentIdentities] WITH (UPDLOCK,HOLDLOCK) WHERE [Fingerprint] = {application.Fingerprint}").SingleOrDefaultAsync(ct)
                ?? throw new CommerceRuleException("لا توجد هوية سابقة لنقلها؛ استخدم الموافقة العادية.");
            if (await db.StudentIdentities.AnyAsync(x => x.CurrentUserId == application.UserId && x.Id != identity.Id, ct))
                throw new CommerceRuleException("الحساب المستهدف مرتبط بهوية أخرى.");
            var previousOwner = identity.CurrentUserId;
            identity.CurrentUserId = application.UserId;
            // A revoked identity stays revoked. Transfer never resets eligibility or usage history.
            application.State = VerificationState.Approved;
            application.DecidedAtUtc = clock.GetUtcNow().UtcDateTime;
            application.ReviewerId = actor;
            application.DecisionReason = reason.Trim();
            BusinessAudit.Add(db, clock, actor, "Student.IdentityTransferred", "StudentIdentity", identity.Id,
                $"Application={applicationId};PreviousAccount={previousOwner};NewAccount={application.UserId};Reason={reason.Trim()}");
            return applicationId;
        }, ct);

    public Task<int> SetEligibilityAsync(int identityId, bool verified, string reason, byte[] version, string actor, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async db =>
        {
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) throw new CommerceRuleException("حدد سبب تغيير أهلية الطالب دون بيانات شخصية إضافية.");
            var identity = await db.StudentIdentities.FromSqlInterpolated($"SELECT * FROM [StudentIdentities] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {identityId}").SingleOrDefaultAsync(ct)
                ?? throw new CommerceRuleException("هوية الطالب غير موجودة.");
            if (version.Length == 0 || !identity.RowVersion.SequenceEqual(version)) throw new CommerceRuleException("تغيرت الهوية. أعد تحميل الصفحة.");
            var previous = identity.IsVerified;
            identity.IsVerified = verified;
            BusinessAudit.Add(db, clock, actor, "Student.EligibilityChanged", "StudentIdentity", identity.Id,
                $"VerifiedBefore={previous};VerifiedAfter={verified};Reason={reason.Trim()}");
            return identityId;
        }, ct);

    public Task<int> PurgeExpiredAsync(CancellationToken ct = default) => transactions.ExecuteAsync(async db =>
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-settings.Value.EvidenceRetentionDays);
        // Locks hold changes and purge together; delete is idempotent if SQL commit must be retried.
        var expired = await db.StudentApplications.FromSqlInterpolated($"SELECT TOP (100) * FROM [StudentApplications] WITH (UPDLOCK,HOLDLOCK) WHERE [DecidedAtUtc] <= {cutoff} AND [RetentionHold] = 0 AND [EvidenceDeletedAtUtc] IS NULL ORDER BY [Id]").ToListAsync(ct);
        foreach (var application in expired)
        {
            if (application.DocumentKey != null && !documents.Delete(application.DocumentKey)) continue;
            application.DocumentKey = null;
            application.ProtectedStudentNumber = null;
            application.EvidenceDeletedAtUtc = clock.GetUtcNow().UtcDateTime;
            BusinessAudit.Add(db, clock, "retention-worker", "Student.EvidencePurged", "StudentApplication", application.Id);
        }
        return expired.Count(x => x.EvidenceDeletedAtUtc != null);
    }, ct);
}
