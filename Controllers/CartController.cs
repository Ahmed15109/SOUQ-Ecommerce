using System.Security.Claims;
using EcommerceApp.Data;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Controllers;

[Authorize]
public class CartController(AppDbContext context, CartMutationService mutations) : Controller
{
    public async Task<IActionResult> Index()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var items = await context.DbCartItems.AsNoTracking().Where(x => x.Cart.UserId == userId).OrderBy(x => x.Id).ToListAsync();
        var subtotal = items.Sum(x => x.UnitPriceSnapshot * x.Quantity);
        ViewBag.Subtotal = subtotal;
        ViewBag.DeliveryFee = PromotionService.DeliveryFee;
        ViewBag.Total = subtotal + PromotionService.DeliveryFee;
        return View(items);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddToCart(int id)
    {
        var mode = await context.Products.Where(x => x.Id == id).Select(x => (SellingMode?)x.SellingMode).SingleOrDefaultAsync();
        if (mode == SellingMode.ByWeight)
            return Json(new { success = false, message = "هذا المنتج يباع بالوزن. يرجى اختيار الوزن أولاً.", redirect = Url.Action("ConfigureWeight", "Products", new { id }) });
        return await Respond(() => mutations.AddAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, id, null, false, Guid.NewGuid(), HttpContext.RequestAborted));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> AddWeightItem(int productId, decimal weight, bool isCutting) =>
        Respond(() => mutations.AddAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, productId, weight, isCutting, Guid.NewGuid(), HttpContext.RequestAborted));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> RemoveFromCart(int id) => UpdateQuantity(id, 0);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateQuantity(int id, int qty) =>
        Respond(() => mutations.QuantityAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, id, qty, Guid.NewGuid(), HttpContext.RequestAborted));

    private async Task<IActionResult> Respond(Func<Task<CartMutationResult>> operation)
    {
        if (!ModelState.IsValid) return Json(new { success = false, message = "بيانات السلة غير صحيحة." });
        try
        {
            var result = await operation();
            return Json(new { success = true, count = result.Count, cartTotal = result.CartTotal, deliveryFee = result.DeliveryFee, finalTotal = result.FinalTotal, itemTotal = result.ItemTotal });
        }
        catch (CommerceRuleException error) { return Json(new { success = false, message = error.Message }); }
    }
}
