using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = AppPermissions.ManageInventory)]
public class ProductWeightTiersController(AppDbContext context, ProductWeightTierService tiers) : Controller
{
    public async Task<IActionResult> Index(int productId)
    {
        var product = await context.Products.AsNoTracking().Include(p => p.WeightTiers).SingleOrDefaultAsync(p => p.Id == productId);
        if (product == null) return NotFound();
        ViewData["Product"] = product;
        return View(product.WeightTiers.OrderBy(t => t.FromKg).ToList());
    }

    public async Task<IActionResult> Create(int productId)
    {
        var product = await context.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId);
        if (product == null || product.SellingMode != SellingMode.ByWeight) return NotFound();
        ViewData["Product"] = product;
        return View(new ProductWeightTier { ProductId = productId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create([Bind("ProductId,FromKg,ToKg,PricePerKg")] ProductWeightTier input) => Save(input, true);

    public async Task<IActionResult> Edit(int id)
    {
        var tier = await context.ProductWeightTiers.AsNoTracking().Include(t => t.Product).SingleOrDefaultAsync(t => t.Id == id);
        if (tier == null) return NotFound();
        ViewData["Product"] = tier.Product;
        return View(tier);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, [Bind("Id,ProductId,FromKg,ToKg,PricePerKg,RowVersion")] ProductWeightTier input) =>
        id == input.Id ? Save(input, false) : Task.FromResult<IActionResult>(NotFound());

    private async Task<IActionResult> Save(ProductWeightTier input, bool creating)
    {
        if (ModelState.IsValid)
        {
            try
            {
                await tiers.SaveAsync(input, creating, HttpContext.RequestAborted);
                return RedirectToAction(nameof(Index), new { productId = input.ProductId });
            }
            catch (CommerceRuleException error) { ModelState.AddModelError("", error.Message); }
            catch (DbUpdateConcurrencyException) { ModelState.AddModelError("", "تم تعديل السعر. أعد تحميل الصفحة وحاول مرة أخرى."); }
        }
        ViewData["Product"] = await context.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == input.ProductId);
        return View(creating ? "Create" : "Edit", input);
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var productId = await tiers.DeleteAsync(id, HttpContext.RequestAborted);
        return productId == null ? NotFound() : RedirectToAction(nameof(Index), new { productId });
    }
}
