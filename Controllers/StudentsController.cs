using System.Security.Claims;
using EcommerceApp.Constants;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Controllers;

[Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentsController(AppDbContext db, StudentVerificationService students, IStudentDocumentStore documents) : Controller
{
    public async Task<IActionResult> Index()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var page = new StudentPage
        {
            Identity = await db.StudentIdentities.AsNoTracking().SingleOrDefaultAsync(x => x.CurrentUserId == userId),
            Applications = await db.StudentApplications.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.Id).Take(20).ToListAsync()
        };
        if (page.Identity != null)
        {
            page.Reserved = await db.OrderPromotions.CountAsync(x => x.StudentIdentityId == page.Identity.Id && x.Kind == PromotionKind.Student && x.State == RedemptionState.Reserved);
            page.Consumed = await db.OrderPromotions.CountAsync(x => x.StudentIdentityId == page.Identity.Id && x.Kind == PromotionKind.Student && x.State == RedemptionState.Consumed);
        }
        return View(page);
    }

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("uploads"), RequestSizeLimit(CommerceLimits.MaxUploadRequestSizeBytes)]
    public async Task<IActionResult> Submit(StudentSubmissionInput input)
    {
        if (!ModelState.IsValid) { TempData["Error"] = "أدخل رقم الطالب وصورة البطاقة."; return RedirectToAction(nameof(Index)); }
        try { await students.SubmitAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, input.StudentNumber, input.Document, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Document(int id)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var reviewer = User.IsInRole(AppRoles.Admin) || User.IsInRole(AppRoles.SuperAdmin);
        var application = await db.StudentApplications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && (reviewer || x.UserId == userId));
        if (application == null || !documents.TryRead(application.DocumentKey, out var path, out var contentType)) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return PhysicalFile(path, contentType, "student-card" + Path.GetExtension(path));
    }
}
