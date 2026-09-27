using EcommerceApp.Data;
using EcommerceApp.Models;

namespace EcommerceApp.Services;

public static class BusinessAudit
{
    public static void Add(AppDbContext db, TimeProvider clock, string actor, string action, string entity, object id, string details = "") =>
        db.AuditEvents.Add(new AuditEvent
        {
            ActorId = actor, AtUtc = clock.GetUtcNow().UtcDateTime, Action = action,
            EntityType = entity, EntityId = Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture) ?? "", Details = details
        });
}
