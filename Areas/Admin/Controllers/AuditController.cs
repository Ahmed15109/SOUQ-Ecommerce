using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Policy = AppPermissions.ManageSystemSettings), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuditController(AppDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? entityType, string? entityId, int page = 1)
    {
        if (entityType?.Length > 60 || entityId?.Length > 100) return BadRequest();
        var query = db.AuditEvents.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(x => x.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(x => x.EntityId == entityId);
        ViewData["EntityType"] = entityType; ViewData["EntityId"] = entityId;
        var result = await query.OrderByDescending(x => x.Id).ToPagedListAsync(page, 30, cancellationToken: HttpContext.RequestAborted);
        var actors = result.Items.Select(x => x.ActorId).Distinct().ToArray();
        ViewData["ActorNames"] = await db.Users.AsNoTracking().Where(x => actors.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName, HttpContext.RequestAborted);
        return View(result);
    }
}
