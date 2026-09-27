using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace EcommerceApp.Models;

public enum PromotionKind { Student = 0, Coupon = 1 }
public enum DiscountKind { Percentage = 0, Fixed = 1 }
public enum PromotionAudience { Everyone = 0, VerifiedStudents = 1, SpecificCustomers = 2 }
public enum RedemptionState { Reserved = 0, Consumed = 1, Released = 2 }
public enum VerificationState { Pending = 0, Approved = 1, Rejected = 2 }
public enum RefundState { Pending = 0, Completed = 1, Voided = 2 }

public sealed class StudentIdentity
{
    public int Id { get; set; }
    [MaxLength(64)] public string Fingerprint { get; set; } = "";
    [MaxLength(450)] public string? CurrentUserId { get; set; }
    public ApplicationUser? CurrentUser { get; set; }
    public bool IsVerified { get; set; } = true;
    public DateTime VerifiedAtUtc { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

public sealed class StudentVerificationApplication
{
    public int Id { get; set; }
    [MaxLength(450)] public string? UserId { get; set; }
    public ApplicationUser? User { get; set; }
    [MaxLength(64)] public string Fingerprint { get; set; } = "";
    [MaxLength(1024)] public string? ProtectedStudentNumber { get; set; }
    [MaxLength(100)] public string? DocumentKey { get; set; }
    public VerificationState State { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    [MaxLength(450)] public string? ReviewerId { get; set; }
    [MaxLength(500)] public string? DecisionReason { get; set; }
    public bool RetentionHold { get; set; }
    [MaxLength(500)] public string? HoldReason { get; set; }
    public DateTime? EvidenceDeletedAtUtc { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

public sealed class Promotion
{
    public const int StudentPromotionId = 1;
    public int Id { get; set; }
    public PromotionKind Kind { get; set; }
    [MaxLength(40)] public string? Code { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    public DiscountKind DiscountKind { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal Value { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal MinimumSubtotal { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? MaximumDiscount { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public int? GlobalLimit { get; set; }
    public int? PerCustomerLimit { get; set; }
    public PromotionAudience Audience { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<PromotionCustomer> Customers { get; set; } = [];
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

public sealed class PromotionCustomer
{
    public int PromotionId { get; set; }
    public Promotion Promotion { get; set; } = null!;
    [MaxLength(450)] public string UserId { get; set; } = "";
    public ApplicationUser User { get; set; } = null!;
}

public sealed class OrderPromotion
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int PromotionId { get; set; }
    public Promotion Promotion { get; set; } = null!;
    [MaxLength(64)] public string CustomerKey { get; set; } = "";
    public int? StudentIdentityId { get; set; }
    public StudentIdentity? StudentIdentity { get; set; }
    public PromotionKind Kind { get; set; }
    [MaxLength(40)] public string? CodeSnapshot { get; set; }
    [MaxLength(100)] public string NameSnapshot { get; set; } = "";
    public DiscountKind DiscountKind { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal ValueSnapshot { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal DiscountAmount { get; set; }
    public RedemptionState State { get; set; }
    public DateTime ReservedAtUtc { get; set; }
    public DateTime? ConsumedAtUtc { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    [MaxLength(100)] public string? ReleaseReason { get; set; }
}

public sealed class Refund
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public RefundState State { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal MerchandiseAmount { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal DeliveryAmount { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
    [MaxLength(64)] public string IdempotencyKey { get; set; } = "";
    [MaxLength(450)] public string RequestedBy { get; set; } = "";
    [MaxLength(450)] public string? CompletedBy { get; set; }
    public DateTime RequestedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    [MaxLength(100)] public string? DisbursementReference { get; set; }
    public List<RefundItem> Items { get; set; } = [];
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

public sealed class RefundItem
{
    public int Id { get; set; }
    public int RefundId { get; set; }
    public Refund Refund { get; set; } = null!;
    public int OrderItemId { get; set; }
    public OrderItem OrderItem { get; set; } = null!;
    [Column(TypeName = "decimal(18,2)")] public decimal Amount { get; set; }
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    [MaxLength(450)] public string ActorId { get; set; } = "";
    public DateTime AtUtc { get; set; }
    [MaxLength(80)] public string Action { get; set; } = "";
    [MaxLength(60)] public string EntityType { get; set; } = "";
    [MaxLength(100)] public string EntityId { get; set; } = "";
    [MaxLength(1000)] public string Details { get; set; } = "";
}

// Detect accidental rotation of the canonical lookup key before accepting identities.
public sealed class StudentKeyMetadata
{
    public int Id { get; set; }
    [MaxLength(64)] public string KeyDigest { get; set; } = "";
}
