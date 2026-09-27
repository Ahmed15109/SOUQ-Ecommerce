using System.Globalization;
using EcommerceApp.Models;

namespace EcommerceApp.Helpers;

/// <summary>Display-only allowlist. Never echo opaque IDs or freeform stored details.</summary>
public static class AuditDisplay
{
    public static IReadOnlyDictionary<string, string> Entities { get; } = new Dictionary<string, string>
    {
        ["Order"] = "طلب", ["Promotion"] = "كوبون", ["Refund"] = "استرداد",
        ["StudentApplication"] = "طلب تحقق الطالب", ["StudentIdentity"] = "أهلية الطالب", ["Account"] = "حساب"
    };
    private static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>
    {
        ["Order.Accepted"] = "تم قبول الطلب", ["Order.Status"] = "حالة الطلب", ["Order.CollectionConfirmed"] = "تم تأكيد التحصيل",
        ["Coupon.Created"] = "تم إنشاء كوبون", ["Coupon.Updated"] = "تم تعديل الكوبون",
        ["Student.Submitted"] = "تم تقديم طلب تحقق الطالب", ["Student.Application"] = "طلب تحقق الطالب",
        ["Student.Approved"] = "تم اعتماد طلب تحقق الطالب", ["StudentApproved"] = "تم اعتماد طلب تحقق الطالب",
        ["Student.Rejected"] = "تم رفض طلب تحقق الطالب", ["Student.EvidenceHold"] = "تم حفظ مستند الطالب استثنائيًا",
        ["Student.EvidenceHoldReleased"] = "تم رفع الحفظ الاستثنائي", ["Student.EvidencePurged"] = "تم حذف مستند الطالب وفق مدة الاحتفاظ",
        ["Student.IdentityTransferred"] = "تم نقل ارتباط هوية الطالب", ["Student.EligibilityChanged"] = "تم تغيير أهلية الطالب",
        ["Refund.Requested"] = "تم طلب استرداد", ["Refund.DisbursementConfirmed"] = "تم تأكيد صرف الاسترداد", ["Refund.Voided"] = "تم إلغاء الاسترداد",
        ["Admin.Created"] = "تم إنشاء حساب مسؤول", ["Admin.Disabled"] = "تم إيقاف حساب مسؤول", ["Admin.Enabled"] = "تم تفعيل حساب مسؤول",
        ["Account.Anonymized"] = "تم حذف بيانات الحساب الشخصية"
    };
    public static string Action(string action) => Actions.GetValueOrDefault(action, "عملية مسجلة");
    public static string Entity(string entity) => Entities.GetValueOrDefault(entity, "سجل");
    public static string Reference(AuditEvent item) => item.EntityType is "Order" or "Promotion" or "Refund" or "StudentApplication"
        && int.TryParse(item.EntityId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
        ? $"{Entity(item.EntityType)} #{id}" : Entity(item.EntityType);
    public static string Value(string value) => value.Trim() switch
    {
        "Pending" => "قيد الانتظار", "Processing" => "قيد المعالجة", "Shipped" => "تم الشحن", "Delivered" => "تم التسليم",
        "Canceled" or "Cancelled" => "ملغي", "FailedDelivery" => "تعذر التسليم", "Approved" => "مقبول", "Rejected" => "مرفوض",
        "True" => "مفعّل", "False" => "معطل", "Percentage" => "نسبة مئوية", "Fixed" => "مبلغ ثابت",
        "Reserved" => "محجوز", "Consumed" => "مستهلك", "Released" => "محرر", "Completed" => "مكتمل", "Voided" => "ملغى",
        _ => "غير معروف"
    };
    public static string Description(AuditEvent item)
    {
        if (item.Action == "Order.Status")
        {
            var values = item.Details.Split("->", StringSplitOptions.TrimEntries);
            return values.Length == 2 ? $"{Value(values[0])} ← {Value(values[1])}" : "تم تحديث حالة الطلب؛ تفاصيل الانتقال غير متاحة.";
        }
        if (item.Action == "Order.CollectionConfirmed")
            return decimal.TryParse(item.Details, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
                ? $"المبلغ المحصل: {amount:N2} ج.م" : "تم تسجيل التحصيل.";
        // Only recognized scalar fields are readable. Reasons, paths, account IDs and
        // student fingerprints are deliberately excluded even for known event types.
        var fields = item.Details.Split(';', StringSplitOptions.TrimEntries)
            .Select(x => x.Split('=', 2)).Where(x => x.Length == 2)
            .GroupBy(x => x[0]).ToDictionary(g => g.Key, g => g.First()[1]);
        if (item.Action is "Coupon.Created" or "Coupon.Updated")
            return $"الحالة: {Value(fields.GetValueOrDefault("Enabled", ""))} · النوع: {Value(fields.GetValueOrDefault("Kind", ""))} · القيمة: {Number(fields, "Value")} · الحد الكلي: {Number(fields, "GlobalLimit")} · لكل حساب: {Number(fields, "PerCustomerLimit")}";
        if (item.Action == "Student.EligibilityChanged")
            return $"الأهلية: {Value(fields.GetValueOrDefault("VerifiedBefore", ""))} ← {Value(fields.GetValueOrDefault("VerifiedAfter", ""))}";
        if (item.Action == "Student.IdentityTransferred") return "تم نقل الارتباط إلى الحساب المعتمد مع الاحتفاظ بسجل الاستخدام.";
        if (item.Action == "Account.Anonymized") return "حُذفت البيانات الشخصية مع الاحتفاظ بالسجلات المالية والاستخدامات المستعارة.";
        if (item.Action == "Refund.Requested")
        {
            var order = fields.GetValueOrDefault("Order", "");
            return int.TryParse(order, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? $"طلب استرداد للطلب #{id}" : "تم حجز مبلغ الاسترداد للمراجعة والصرف.";
        }
        return Actions.ContainsKey(item.Action) ? Action(item.Action) : "حدث محفوظ؛ لا تتوفر له تفاصيل عرض مترجمة.";
    }
    private static string Number(Dictionary<string, string> fields, string key)
    {
        var value = fields.GetValueOrDefault(key);
        if (string.IsNullOrEmpty(value)) return "غير محدد";
        // Historical audit values were formatted using the request's culture.
        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
            || decimal.TryParse(value, NumberStyles.Number, CultureInfo.GetCultureInfo("ar-EG"), out number)
            ? number.ToString("N2") : "غير معروف";
    }
}
