using EcommerceApp.Models;
using EcommerceApp.Options;
using EcommerceApp.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class StudentVerificationTests(SqlServerFixture fixture)
{
    private sealed class Clock : TimeProvider { public DateTimeOffset Now = DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class Documents : IStudentDocumentStore
    {
        public HashSet<string> Keys { get; } = [];
        public Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SaveAsync(IFormFile? file, CancellationToken ct = default)
        { var key = Guid.NewGuid().ToString("N") + ".png"; Keys.Add(key); return Task.FromResult<(bool, string?, string?)>((true, key, null)); }
        public bool TryRead(string? key, out string path, out string contentType) { path = key ?? ""; contentType = "image/png"; return key != null && Keys.Contains(key); }
        public bool Delete(string? key) { if (key != null) Keys.Remove(key); return true; }
    }
    private readonly Clock _clock = new();
    private readonly Documents _documents = new();
    private static readonly IOptions<StudentSettings> Settings = Microsoft.Extensions.Options.Options.Create(new StudentSettings { FingerprintKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(x => (byte)x).ToArray()) });
    private StudentVerificationService Service => new(new CommerceTransactionRunner(fixture.Factory), new StudentNumberProtector(Settings, new EphemeralDataProtectionProvider()), _documents, _clock, Settings);

    private sealed class NoPharmacyUploads : IFileUploadService
    {
        public Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SaveImageAsync(IFormFile? file, string subFolder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SavePharmacyAttachmentAsync(IFormFile? file, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public bool TryGetPharmacyAttachment(string? name, out string path, out string type, out bool download) { path = type = ""; download = true; return false; }
        public bool DeleteFile(string? path) => throw new NotSupportedException();
    }

    [Fact]
    public async Task AccountDeletion_RemovesEvidence_PreservesCanonicalIdentityAndUsage_OnRecreation()
    {
        var original = await fixture.AddUserAsync();
        var number = Guid.NewGuid().ToString("N");
        var requestId = await Service.SubmitAsync(original.Id, number, new FormFile(Stream.Null, 0, 1, "Document", "card.png"));
        int identityId;
        await using (var db = fixture.CreateContext())
        {
            var request = await db.StudentApplications.SingleAsync(x => x.Id == requestId);
            await Service.DecideAsync(requestId, true, "Reviewed", request.RowVersion, "test-admin");
            identityId = (await db.StudentIdentities.SingleAsync(x => x.CurrentUserId == original.Id)).Id;
            var order = new Order { UserId = original.Id, FullName = original.FullName, Phone = "01000000000", City = "Cairo", Area = "Test", Street = "Private street", Building = "1", Status = OrderStatus.Delivered, PricingVersion = 1,
                Subtotal = 200, DiscountTotal = 20, DeliveryFee = 15, Total = 195, CollectedAmount = 195, DeliveredAtUtc = DateTime.UtcNow, PaidAtUtc = DateTime.UtcNow, CompletedAtUtc = DateTime.UtcNow, StudentIdentityId = identityId,
                Promotion = new OrderPromotion { PromotionId = 1, StudentIdentityId = identityId, Kind = PromotionKind.Student, CustomerKey = PromotionService.CustomerKey(original.Id), NameSnapshot = "Student", ValueSnapshot = 10, DiscountAmount = 20, State = RedemptionState.Consumed, ReservedAtUtc = DateTime.UtcNow, ConsumedAtUtc = DateTime.UtcNow } };
            db.Orders.Add(order); await db.SaveChangesAsync();
        }
        var privacy = new AccountPrivacyService(new CommerceTransactionRunner(fixture.Factory), _documents, new NoPharmacyUploads(), _clock);
        await privacy.AnonymizeAsync(original.Id, original.SecurityStamp!);
        Assert.Empty(_documents.Keys);
        await using (var db = fixture.CreateContext())
        {
            Assert.Null((await db.StudentIdentities.SingleAsync(x => x.Id == identityId)).CurrentUserId);
            Assert.Null((await db.StudentApplications.SingleAsync(x => x.Id == requestId)).ProtectedStudentNumber);
            var account = await db.Users.SingleAsync(x => x.Id == original.Id);
            Assert.Null(account.Email); Assert.Null(account.PhoneNumber); Assert.Null(account.PasswordHash);
            var history = await db.Orders.SingleAsync(x => x.StudentIdentityId == identityId);
            Assert.Null(history.UserId); Assert.Equal("", history.Street); Assert.Equal(195, history.Total);
        }
        var recreated = await fixture.AddUserAsync();
        var newRequest = await Service.SubmitAsync(recreated.Id, number, new FormFile(Stream.Null, 0, 1, "Document", "card.png"));
        await using var read = fixture.CreateContext();
        var application = await read.StudentApplications.SingleAsync(x => x.Id == newRequest);
        await Assert.ThrowsAsync<CommerceRuleException>(() => Service.DecideAsync(newRequest, true, "Duplicate", application.RowVersion, "test-admin"));
        await Service.TransferAsync(newRequest, "Verified re-created account", application.RowVersion, "super-admin");
        Assert.Equal(1, await read.OrderPromotions.CountAsync(x => x.StudentIdentityId == identityId && x.State == RedemptionState.Consumed));
        Assert.Equal(identityId, (await read.StudentIdentities.AsNoTracking().SingleAsync(x => x.CurrentUserId == recreated.Id)).Id);
    }

    [Theory]
    [InlineData("００１-٢٣ / ab", "00123AB")]
    [InlineData("00.001", "00001")]
    [InlineData("abc 123", "ABC123")]
    public void IdentityNormalization_PreservesZeroesAndUnifiesPresentation(string input, string expected) => Assert.Equal(expected, StudentNumberProtector.Normalize(input));

    [Fact]
    public async Task RevocationStopsFutureDiscount_RejectsStaleEdit_ReinstatementKeepsIdentity()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        var identity = new StudentIdentity { CurrentUserId = user.Id, Fingerprint = Guid.NewGuid().ToString("N"), VerifiedAtUtc = DateTime.UtcNow };
        db.StudentIdentities.Add(identity); await db.SaveChangesAsync();
        var pricing = new PromotionService(_clock);
        Assert.Equal(20, (await pricing.QuoteAsync(db, user.Id, [200m], null, false)).Discount);
        await Service.SetEligibilityAsync(identity.Id, false, "Verification withdrawn", identity.RowVersion, "super-admin");
        await Assert.ThrowsAsync<CommerceRuleException>(() => Service.SetEligibilityAsync(identity.Id, true, "Stale edit", identity.RowVersion, "super-admin"));
        Assert.Equal(0, (await pricing.QuoteAsync(db, user.Id, [200m], null, false)).Discount);
        var latest = await db.StudentIdentities.AsNoTracking().SingleAsync(x => x.Id == identity.Id);
        await Service.SetEligibilityAsync(identity.Id, true, "Verification restored", latest.RowVersion, "super-admin");
        Assert.Equal(identity.Id, (await pricing.QuoteAsync(db, user.Id, [200m], null, false)).StudentIdentityId);
        Assert.Equal(20, (await pricing.QuoteAsync(db, user.Id, [200m], null, false)).Discount);
        Assert.Equal(2, await db.AuditEvents.CountAsync(x => x.EntityId == identity.Id.ToString() && x.Action == "Student.EligibilityChanged"));
    }

    [Fact]
    public async Task ExternalAccountWithDeletedPrefix_IsStillAnonymized()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        var persisted = await db.Users.SingleAsync(x => x.Id == user.Id);
        persisted.UserName = "deleted-" + Guid.NewGuid().ToString("N") + "@example.test";
        persisted.PasswordHash = null;
        await db.SaveChangesAsync();
        var privacy = new AccountPrivacyService(new CommerceTransactionRunner(fixture.Factory), _documents, new NoPharmacyUploads(), _clock);
        Assert.Equal(1, await privacy.AnonymizeAsync(user.Id, user.SecurityStamp!));
        Assert.Null((await db.Users.AsNoTracking().SingleAsync(x => x.Id == user.Id)).Email);
        Assert.Equal(0, await privacy.AnonymizeAsync(user.Id, user.SecurityStamp!));
    }

    [Fact]
    public async Task ChangedFingerprintSecret_IsRejectedAgainstExistingDatabase()
    {
        var transactions = new CommerceTransactionRunner(fixture.Factory);
        var original = new StudentNumberProtector(Settings, new EphemeralDataProtectionProvider());
        await transactions.ExecuteAsync(async db => { await original.VerifyKeyAsync(db, default); return 0; });
        var changed = new StudentNumberProtector(Microsoft.Extensions.Options.Options.Create(new StudentSettings { FingerprintKey = Convert.ToBase64String(new byte[32]) }), new EphemeralDataProtectionProvider());
        await Assert.ThrowsAsync<InvalidOperationException>(() => transactions.ExecuteAsync(async db => { await changed.VerifyKeyAsync(db, default); return 0; }));
    }

    [Fact]
    public async Task PendingDuplicates_DoNotClaimIdentity_OnlyOneApprovalWins()
    {
        var a = await fixture.AddUserAsync(); var b = await fixture.AddUserAsync();
        var number = "00" + Guid.NewGuid().ToString("N");
        var first = await Service.SubmitAsync(a.Id, number, new FormFile(Stream.Null, 0, 1, "Document", "card.png"));
        var second = await Service.SubmitAsync(b.Id, number, new FormFile(Stream.Null, 0, 1, "Document", "card.png"));
        await using var db = fixture.CreateContext();
        Assert.False(await db.StudentIdentities.AnyAsync(x => x.CurrentUserId == a.Id || x.CurrentUserId == b.Id));
        async Task<bool> Approve(int id)
        {
            await using var read = fixture.CreateContext();
            var version = (await read.StudentApplications.SingleAsync(x => x.Id == id)).RowVersion;
            try { await Service.DecideAsync(id, true, "Reviewed", version, "test-admin"); return true; }
            catch (CommerceRuleException) { return false; }
        }
        var result = await Task.WhenAll(Approve(first), Approve(second));
        Assert.Single(result, x => x);
        Assert.Equal(1, await db.StudentIdentities.CountAsync(x => x.CurrentUserId == a.Id || x.CurrentUserId == b.Id));
    }

    [Fact]
    public async Task Evidence_ExpiresAfterDecision_HoldSuspendsPurge()
    {
        var user = await fixture.AddUserAsync();
        var id = await Service.SubmitAsync(user.Id, Guid.NewGuid().ToString("N"), new FormFile(Stream.Null, 0, 1, "Document", "card.png"));
        async Task<StudentVerificationApplication> Read()
        { await using var db = fixture.CreateContext(); return await db.StudentApplications.AsNoTracking().SingleAsync(x => x.Id == id); }
        await Service.DecideAsync(id, false, "Not eligible", (await Read()).RowVersion, "test-admin");
        _clock.Now = _clock.Now.AddDays(29);
        await Service.PurgeExpiredAsync();
        Assert.NotNull((await Read()).DocumentKey);
        await Service.SetHoldAsync(id, true, "Active dispute", (await Read()).RowVersion, "super-admin");
        _clock.Now = _clock.Now.AddDays(2);
        await Service.PurgeExpiredAsync();
        Assert.NotNull((await Read()).DocumentKey);
        await Service.SetHoldAsync(id, false, "Dispute resolved", (await Read()).RowVersion, "super-admin");
        await Service.PurgeExpiredAsync();
        var purged = await Read();
        Assert.Null(purged.DocumentKey); Assert.Null(purged.ProtectedStudentNumber); Assert.NotNull(purged.EvidenceDeletedAtUtc);
        Assert.Empty(_documents.Keys);
    }
}
