using System.Security.Claims;
using EcommerceApp.Data;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Controllers;

[Authorize]
public class AddressesController(AppDbContext context, AddressService addresses) : Controller
{
    public async Task<IActionResult> Index()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return View(await context.Addresses.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.IsDefault).ThenBy(x => x.Id).ToListAsync());
    }

    public IActionResult Create(string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(AddressInput address, string? returnUrl = null)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var input = new Address
                {
                    City = address.City, Area = address.Area, Street = address.Street,
                    Building = address.Building, Notes = address.Notes ?? "", IsDefault = address.IsDefault
                };
                await addresses.CreateAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, input, Guid.NewGuid(), HttpContext.RequestAborted);
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
                return RedirectToAction(nameof(Index));
            }
            catch (CommerceRuleException error) { ModelState.AddModelError("", error.Message); }
        }
        ViewBag.ReturnUrl = returnUrl;
        return View(address);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDefault(int id)
    {
        try { await addresses.SetDefaultAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, id, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        try { await addresses.DeleteAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, id, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return RedirectToAction(nameof(Index));
    }
}
