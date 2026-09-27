namespace EcommerceApp.Helpers;

public static class CairoCalendar
{
    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
    public static DateTime ToUtc(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(local)) throw new ArgumentException("هذا التوقيت غير موجود بسبب تغيير التوقيت الصيفي.");
        if (Zone.IsAmbiguousTime(local)) throw new ArgumentException("هذا التوقيت يتكرر بسبب تغيير التوقيت الصيفي. اختر ساعة أخرى.");
        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }
    // Calendar boundaries represent the first real instant of that Cairo date, even when midnight is skipped.
    public static DateTime StartOfDate(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (Zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        if (Zone.IsAmbiguousTime(local)) return new DateTimeOffset(local, Zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime;
        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }
    public static DateTime FromUtc(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
}
