using System.Security.Claims;
using EcommerceApp.Areas.Admin.ViewModels;
using EcommerceApp.Authorization;
using EcommerceApp.Data;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Policy = AppPermissions.ManageAdministrators), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminUsersController(AppDbContext db, AdminAccountService accounts) : Controller
{
    public async Task<IActionResult> Index(int page = 1, int pageSize = 20)
    {
        string[] managedRoles = [AppRoles.Admin, AppRoles.OperationsAdmin, AppRoles.OrderOperations];
        var managedUserIds =
            from membership in db.UserRoles
            join role in db.Roles on membership.RoleId equals role.Id
            where role.Name != null && managedRoles.Contains(role.Name)
            select membership.UserId;
        var superAdminIds =
            from membership in db.UserRoles
            join role in db.Roles on membership.RoleId equals role.Id
            where role.Name == AppRoles.SuperAdmin
            select membership.UserId;

        var result = await db.Users.AsNoTracking()
            .Where(user => managedUserIds.Contains(user.Id) && !superAdminIds.Contains(user.Id))
            .OrderBy(user => user.Email)
            .ThenBy(user => user.Id)
            .Select(user => new AdminUserListItem
            {
                Id = user.Id,
                Email = user.Email ?? string.Empty,
                FullName = user.FullName,
                LockoutEnd = user.LockoutEnd
            })
            .ToPagedListAsync(page, pageSize, defaultPageSize: 20, maxPageSize: 100,
                cancellationToken: HttpContext.RequestAborted);

        var pageUserIds = result.Items.Select(user => user.Id).ToArray();
        if (pageUserIds.Length != 0)
        {
            var pageRoles = await (
                from membership in db.UserRoles
                join role in db.Roles on membership.RoleId equals role.Id
                where pageUserIds.Contains(membership.UserId) &&
                      role.Name != null && managedRoles.Contains(role.Name)
                select new { membership.UserId, Role = role.Name })
                .ToListAsync(HttpContext.RequestAborted);
            var rolesByUser = pageRoles.GroupBy(row => row.UserId).ToDictionary(
                group => group.Key,
                group => managedRoles.First(role => group.Any(row => row.Role == role)));
            foreach (var user in result.Items)
                user.Role = rolesByUser.GetValueOrDefault(user.Id, string.Empty);
        }

        return View(result);
    }

    [HttpGet]
    public IActionResult Create() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateAdminUserViewModel model)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var result = await accounts.CreateAsync(model.Email, model.FullName, model.Password, User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted, model.Role);
                if (result.Succeeded) return RedirectToAction(nameof(Index));
                foreach (var error in result.Errors)
                    ModelState.AddModelError(nameof(model.Password), error);
            }
            catch (CommerceRuleException error) { ModelState.AddModelError("", error.Message); }
        }
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleLockout(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return BadRequest();
        try { await accounts.ToggleLockoutAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Index));
    }
}
