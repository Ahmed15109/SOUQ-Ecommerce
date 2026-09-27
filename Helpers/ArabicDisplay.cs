using EcommerceApp.Models;

namespace EcommerceApp.Helpers;

public static class ArabicDisplay
{
    public static string PersonName(string? name) => name == "Super Admin" ? "المسؤول الرئيسي" : name ?? "حساب سابق";
    public static string Verification(VerificationState state) => state switch
    {
        VerificationState.Pending => "قيد المراجعة", VerificationState.Approved => "مقبول",
        VerificationState.Rejected => "مرفوض", _ => "غير معروف"
    };
    public static string Discount(DiscountKind kind) => kind switch
    { DiscountKind.Percentage => "نسبة مئوية", DiscountKind.Fixed => "مبلغ ثابت", _ => "غير معروف" };
    public static string Audience(PromotionAudience audience) => audience switch
    {
        PromotionAudience.Everyone => "جميع العملاء", PromotionAudience.VerifiedStudents => "الطلاب الموثقون",
        PromotionAudience.SpecificCustomers => "حسابات محددة", _ => "غير معروف"
    };
    public static string HistoricalName(string? name) => name is null or "Unknown / Legacy" ? "قسم غير معروف / بيانات سابقة" : name;
    public static string CouponStatus(Promotion coupon, int used, DateTime now) => !coupon.Enabled ? "معطل"
        : coupon.EndsAtUtc <= now ? "منتهي" : coupon.StartsAtUtc > now ? "مجدول"
        : coupon.GlobalLimit.HasValue && used >= coupon.GlobalLimit.Value ? "مستنفد" : "نشط";
}
