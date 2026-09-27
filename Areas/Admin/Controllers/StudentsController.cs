using System.Security.Claims;
using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Policy = AppPermissions.ManageSensitiveUsers), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentsController(AppDbContext db, StudentVerificationService students, StudentNumberProtector numbers) : Controller
{
    public async Task<IActionResult> Index(VerificationState? state = VerificationState.Pending, int page = 1)
    {
        var query = db.StudentApplications.AsNoTracking().AsQueryable();
        if (state.HasValue) query = query.Where(x => x.State == state);
        ViewData["State"] = state;
        return View(await query.OrderByDescending(x => x.SubmittedAtUtc).ThenByDescending(x => x.Id).ToPagedListAsync(page, 20));
    }

    public async Task<IActionResult> Details(int id)
    {
        var application = await db.StudentApplications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (application == null) return NotFound();
        var number = application.ProtectedStudentNumber == null ? null : numbers.Unprotect(application.ProtectedStudentNumber);
        var identity = await db.StudentIdentities.AsNoTracking().SingleOrDefaultAsync(x => x.Fingerprint == application.Fingerprint);
        var reserved = identity == null ? 0 : await db.OrderPromotions.CountAsync(x => x.StudentIdentityId == identity.Id && x.Kind == PromotionKind.Student && x.State == RedemptionState.Reserved);
        var consumed = identity == null ? 0 : await db.OrderPromotions.CountAsync(x => x.StudentIdentityId == identity.Id && x.Kind == PromotionKind.Student && x.State == RedemptionState.Consumed);
        return View(new StudentReviewPage(application, number, identity, reserved, consumed));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(int id, bool approve, string reason, byte[] rowVersion)
    {
        try { await students.DecideAsync(id, approve, reason, rowVersion ?? [], User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AppPermissions.ManageSystemSettings)]
    public async Task<IActionResult> Transfer(int id, string reason, byte[] rowVersion)
    {
        try { await students.TransferAsync(id, reason, rowVersion ?? [], User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AppPermissions.ManageSystemSettings)]
    public async Task<IActionResult> Eligibility(int id, int identityId, bool verified, string reason, byte[] rowVersion)
    {
        try { await students.SetEligibilityAsync(identityId, verified, reason, rowVersion ?? [], User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AppPermissions.ManageSystemSettings)]
    public async Task<IActionResult> Hold(int id, bool hold, string reason, byte[] rowVersion)
    {
        try { await students.SetHoldAsync(id, hold, reason, rowVersion ?? [], User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }
}
