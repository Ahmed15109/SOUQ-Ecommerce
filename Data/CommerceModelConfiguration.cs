using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Data;

internal static class CommerceModelConfiguration
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<CartMutation>().HasIndex(x => x.CreatedAtUtc);
        b.Entity<Address>().HasIndex(x => new { x.UserId, x.CreationKey }).IsUnique().HasFilter("[CreationKey] IS NOT NULL");
        b.Entity<StudentIdentity>().HasIndex(x => x.Fingerprint).IsUnique();
        b.Entity<StudentIdentity>().HasIndex(x => x.CurrentUserId).IsUnique().HasFilter("[CurrentUserId] IS NOT NULL");
        b.Entity<StudentIdentity>().HasOne(x => x.CurrentUser).WithMany().HasForeignKey(x => x.CurrentUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StudentVerificationApplication>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StudentVerificationApplication>().HasIndex(x => x.UserId).IsUnique().HasFilter("[State] = 0 AND [UserId] IS NOT NULL");
        b.Entity<StudentVerificationApplication>().HasIndex(x => new { x.State, x.SubmittedAtUtc });
        b.Entity<StudentVerificationApplication>().HasIndex(x => x.Fingerprint);
        b.Entity<Promotion>().HasIndex(x => x.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
        b.Entity<Promotion>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_Promotion_Value", "[Value] > 0 AND [DiscountKind] IN (0,1) AND ([DiscountKind] <> 0 OR [Value] <= 100) AND [MinimumSubtotal] >= 0 AND ([MaximumDiscount] IS NULL OR [MaximumDiscount] > 0)");
            t.HasCheckConstraint("CK_Promotion_Limits", "([GlobalLimit] IS NULL OR [GlobalLimit] > 0) AND ([PerCustomerLimit] IS NULL OR [PerCustomerLimit] > 0) AND ([StartsAtUtc] IS NULL OR [EndsAtUtc] IS NULL OR [EndsAtUtc] > [StartsAtUtc])");
            t.HasCheckConstraint("CK_Promotion_Kind", "([Kind] = 0 AND [Id] = 1 AND [Code] IS NULL AND [DiscountKind] = 0 AND [Value] = 10) OR ([Kind] = 1 AND [Code] IS NOT NULL)");
        });
        b.Entity<Promotion>().HasData(new Promotion { Id = 1, Kind = PromotionKind.Student, Name = "خصم الطلاب 10%", Value = 10m, Audience = PromotionAudience.VerifiedStudents, CreatedAtUtc = new DateTime(2026, 9, 23, 0, 0, 0, DateTimeKind.Utc) });
        b.Entity<PromotionCustomer>().HasKey(x => new { x.PromotionId, x.UserId });
        b.Entity<PromotionCustomer>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OrderPromotion>().HasOne(x => x.Order).WithOne(x => x.Promotion).HasForeignKey<OrderPromotion>(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OrderPromotion>().HasOne(x => x.Promotion).WithMany().HasForeignKey(x => x.PromotionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OrderPromotion>().HasOne(x => x.StudentIdentity).WithMany().HasForeignKey(x => x.StudentIdentityId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OrderPromotion>().HasIndex(x => new { x.PromotionId, x.State });
        b.Entity<OrderPromotion>().HasIndex(x => new { x.PromotionId, x.CustomerKey, x.State });
        b.Entity<OrderPromotion>().HasIndex(x => new { x.StudentIdentityId, x.State });
        b.Entity<OrderPromotion>().ToTable(t => t.HasCheckConstraint("CK_Redemption_State", "[State] IN (0,1,2) AND [DiscountAmount] > 0 AND ([Kind] <> 0 OR [StudentIdentityId] IS NOT NULL)"));
        b.Entity<Order>().HasOne(x => x.StudentIdentity).WithMany().HasForeignKey(x => x.StudentIdentityId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Order>().HasIndex(x => x.CompletedAtUtc);
        b.Entity<Order>().HasIndex(x => new { x.UserId, x.CompletedAtUtc });
        b.Entity<Order>().ToTable(t => t.HasCheckConstraint("CK_Order_FinancialSnapshot", "[PricingVersion] = 0 OR ([Subtotal] >= 0 AND [DiscountTotal] >= 0 AND [DiscountTotal] <= [Subtotal] AND [DeliveryFee] = 15 AND [Total] = [Subtotal] - [DiscountTotal] + [DeliveryFee] AND ([CollectedAmount] IS NULL OR [CollectedAmount] = [Total]) AND ([CompletedAtUtc] IS NULL OR ([Status] = 3 AND [PaidAtUtc] IS NOT NULL AND [DeliveredAtUtc] IS NOT NULL AND [CollectedAmount] IS NOT NULL)))"));
        b.Entity<OrderItem>().HasIndex(x => new { x.CategoryIdSnapshot, x.OrderId });
        b.Entity<OrderItem>().HasIndex(x => new { x.ProductId, x.OrderId });
        b.Entity<OrderItem>().ToTable(t => t.HasCheckConstraint("CK_OrderItem_Discount", "[DiscountAmount] >= 0 AND [DiscountAmount] <= [LineTotal]"));
        b.Entity<Refund>().HasOne(x => x.Order).WithMany(x => x.Refunds).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Refund>().HasIndex(x => new { x.OrderId, x.IdempotencyKey }).IsUnique();
        b.Entity<Refund>().HasIndex(x => new { x.OrderId, x.State });
        b.Entity<Refund>().HasIndex(x => x.CompletedAtUtc);
        b.Entity<Refund>().HasIndex(x => x.DisbursementReference).IsUnique().HasFilter("[DisbursementReference] IS NOT NULL");
        b.Entity<Refund>().ToTable(t => t.HasCheckConstraint("CK_Refund_Amounts", "[State] IN (0,1,2) AND [MerchandiseAmount] >= 0 AND [DeliveryAmount] >= 0 AND [MerchandiseAmount] + [DeliveryAmount] > 0 AND ([State] <> 1 OR ([CompletedAtUtc] IS NOT NULL AND [DisbursementReference] IS NOT NULL))"));
        b.Entity<RefundItem>().HasOne(x => x.OrderItem).WithMany().HasForeignKey(x => x.OrderItemId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RefundItem>().HasIndex(x => new { x.RefundId, x.OrderItemId }).IsUnique();
        b.Entity<RefundItem>().ToTable(t => t.HasCheckConstraint("CK_RefundItem_Amount", "[Amount] > 0"));
        b.Entity<AuditEvent>().HasIndex(x => new { x.EntityType, x.EntityId, x.AtUtc });
        b.Entity<AuditEvent>().HasIndex(x => new { x.ActorId, x.AtUtc });
        b.Entity<StudentKeyMetadata>().Property(x => x.Id).ValueGeneratedNever();
        b.Entity<ApplicationUser>().HasIndex(x => x.CreatedAtUtc);
    }
}
