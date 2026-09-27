using System.Security.Claims;
using EcommerceApp.Data;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Controllers
{
    [Authorize]
    public class CheckoutController : Controller
    {
        private readonly AppDbContext _context;
        private readonly PdfInvoiceService _pdfService;
        private readonly CheckoutService _checkout;
        private readonly PromotionService _promotions;

        public CheckoutController(
            AppDbContext context,
            PdfInvoiceService pdfService,
            CheckoutService checkout,
            PromotionService promotions)
        {
            _context = context;
            _pdfService = pdfService;
            _checkout = checkout;
            _promotions = promotions;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Challenge();
            }

            var model = new CheckoutViewModel
            {
                IdempotencyKey = Guid.NewGuid().ToString("N")
            };

            var user = await _context.Users.AsNoTracking().SingleOrDefaultAsync(item => item.Id == userId);
            if (user != null)
            {
                model.Name = user.FullName;
                model.Phone = user.PhoneNumber ?? string.Empty;
            }

            await PopulateCheckoutAsync(model, userId, model.AppliedCouponCode);
            if (model.CartItems.Count == 0)
            {
                return RedirectToAction("Index", "Cart");
            }

            var selectedAddress = model.UserAddresses.FirstOrDefault(address => address.IsDefault) ??
                                  model.UserAddresses.FirstOrDefault();
            if (selectedAddress != null)
            {
                model.SelectedAddressId = selectedAddress.Id;
                model.City = selectedAddress.City;
                model.Area = selectedAddress.Area;
                model.Street = selectedAddress.Street;
                model.Building = selectedAddress.Building;
                model.Notes = selectedAddress.Notes;
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApplyCoupon(CheckoutViewModel model)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Challenge();
            }

            var requestedCode = model.CouponCode;
            var previouslyAppliedCode = model.AppliedCouponCode;
            ModelState.Clear();

            var quoteResult = await PopulateCheckoutAsync(model, userId, requestedCode, false);
            if (model.CartItems.Count == 0)
            {
                return RedirectToAction("Index", "Cart");
            }

            if (quoteResult.Succeeded)
            {
                var appliedCoupon = quoteResult.Quote!.Promotion is { Kind: PromotionKind.Coupon } promotion
                    ? promotion.Code
                    : null;
                model.AppliedCouponCode = appliedCoupon;
                model.CouponCode = appliedCoupon;
                ViewData["CouponSuccess"] = appliedCoupon == null
                    ? "تمت إزالة كوبون الخصم."
                    : "تم تطبيق الكوبون بنجاح.";
            }
            else
            {
                await PopulateCheckoutAsync(model, userId, previouslyAppliedCode, false);
                model.AppliedCouponCode = previouslyAppliedCode;
                model.CouponCode = requestedCode;
                ModelState.AddModelError(nameof(model.CouponCode), quoteResult.Error ?? "تعذر تطبيق الكوبون.");
            }

            ModelState.Remove(nameof(model.AppliedCouponCode));
            ModelState.Remove(nameof(model.ReviewedTotal));
            ModelState.Remove(nameof(model.ReviewedPromotionId));
            return View("Index", model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(CheckoutViewModel model)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Challenge();
            }

            model.IdempotencyKey = model.IdempotencyKey?.Trim() ?? string.Empty;
            if (!CouponCodesMatch(model.CouponCode, model.AppliedCouponCode))
            {
                ModelState.AddModelError(nameof(model.CouponCode), "اضغط على «Apply Code» لتطبيق رمز الكوبون قبل تأكيد الطلب.");
            }
            if (!ModelState.IsValid)
            {
                await PopulateCheckoutAsync(model, userId, model.AppliedCouponCode);
                return View("Index", model);
            }

            CheckoutResult attempt;
            try
            {
                attempt = await _checkout.PlaceAsync(userId, model, HttpContext.RequestAborted);
            }
            catch (CommerceRuleException error)
            {
                attempt = new CheckoutResult(null, error.Message);
            }
            if (attempt.OrderId.HasValue)
            {
                return RedirectToAction(nameof(Success), new { id = attempt.OrderId.Value });
            }

            ModelState.AddModelError(attempt.CouponError ? nameof(model.CouponCode) : string.Empty,
                attempt.ReviewMessage ?? "راجع الطلب.");

            await PopulateCheckoutAsync(model, userId, model.AppliedCouponCode);
            if (model.CartItems.Count == 0)
            {
                return RedirectToAction("Index", "Cart");
            }

            return View("Index", model);
        }

        [HttpGet]
        public async Task<IActionResult> Success(int id)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var order = await _context.Orders
                .AsNoTracking()
                .Include(item => item.OrderItems)
                .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId);

            if (order == null)
            {
                return NotFound();
            }

            return View(new OrderSuccessViewModel
            {
                OrderId = order.Id,
                OrderDate = order.CreatedAt,
                CustomerName = order.FullName,
                CustomerPhone = order.Phone,
                City = order.City,
                Area = order.Area,
                Street = order.Street,
                Building = order.Building,
                Notes = order.Notes,
                Subtotal = order.Subtotal,
                DiscountTotal = order.DiscountTotal,
                DeliveryFee = order.DeliveryFee,
                Total = order.Total,
                Items = order.OrderItems.Select(item => new OrderItemSuccessVm
                {
                    ProductName = item.ProductName,
                    ImageUrl = item.ImageUrl,
                    UnitPrice = item.UnitPrice,
                    Quantity = item.Quantity,
                    LineTotal = item.LineTotal,
                    SelectedWeightKg = item.SelectedWeightKg,
                    SelectedPricePerKg = item.SelectedPricePerKg,
                    CuttingSelected = item.CuttingSelected,
                    CuttingFeeApplied = item.CuttingFeeApplied
                }).ToList()
            });
        }

        [HttpGet]
        public async Task<IActionResult> InvoicePdf(int id)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var order = await _context.Orders
                .AsNoTracking()
                .Include(item => item.OrderItems)
                .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId);

            if (order == null)
            {
                return NotFound();
            }

            var pdfBytes = _pdfService.GenerateInvoice(order);
            Response.Headers["Cache-Control"] = "private, no-store";
            return File(pdfBytes, "application/pdf", $"Invoice-{order.Id}.pdf");
        }

        private async Task<PromotionQuoteResult> PopulateCheckoutAsync(
            CheckoutViewModel model,
            string userId,
            string? couponCode,
            bool addCouponError = true)
        {
            var cart = await _context.Carts.AsNoTracking().SingleOrDefaultAsync(item => item.UserId == userId);
            var items = cart == null
                ? []
                : await _context.DbCartItems
                    .AsNoTracking()
                    .Where(item => item.CartId == cart.Id)
                    .OrderBy(item => item.Id)
                    .ToListAsync();

            model.CartItems = items.Select(item => new CartItem
            {
                ProductId = item.ProductId,
                ProductName = item.ProductNameSnapshot,
                Price = item.UnitPriceSnapshot,
                Quantity = item.Quantity,
                ImageUrl = item.ImageUrlSnapshot,
                SelectedWeightKg = item.SelectedWeightKg,
                SelectedPricePerKg = item.SelectedPricePerKg,
                CuttingSelected = item.CuttingSelected,
                CuttingFeeApplied = item.CuttingFeeApplied
            }).ToList();

            model.UserAddresses = await _context.Addresses
                .AsNoTracking()
                .Where(address => address.UserId == userId)
                .OrderByDescending(address => address.IsDefault)
                .ThenBy(address => address.Id)
                .ToListAsync();

            model.DeliveryFee = PromotionService.DeliveryFee;
            var quoteResult = await _promotions.TryQuoteAsync(
                _context,
                userId,
                model.CartItems.Select(x => x.Total).ToList(),
                couponCode,
                false,
                HttpContext.RequestAborted);
            if (quoteResult.Succeeded)
            {
                var quote = quoteResult.Quote!;
                model.DiscountTotal = quote.Discount;
                model.PromotionLabel = quote.PromotionLabel;
                model.ReviewedTotal = quote.Total;
                model.ReviewedPromotionId = quote.Promotion?.Id;
            }
            else
            {
                model.DiscountTotal = 0;
                model.PromotionLabel = "بدون خصم";
                if (addCouponError)
                    ModelState.AddModelError(nameof(model.CouponCode), quoteResult.Error ?? "تعذر حساب الخصم.");
                model.ReviewedTotal = null;
                model.ReviewedPromotionId = null;
            }
            ModelState.Remove(nameof(model.ReviewedTotal));
            ModelState.Remove(nameof(model.ReviewedPromotionId));
            return quoteResult;
        }

        private static bool CouponCodesMatch(string? enteredCode, string? appliedCode) =>
            string.Equals(enteredCode?.Trim(), appliedCode?.Trim(), StringComparison.OrdinalIgnoreCase);

    }
}
