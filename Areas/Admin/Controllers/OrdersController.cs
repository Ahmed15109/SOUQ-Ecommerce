using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;

using EcommerceApp.Extensions;
using EcommerceApp.ViewModels;

namespace EcommerceApp.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = AppPermissions.ManageOrders)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class OrdersController : Controller
    {
        private readonly AppDbContext _context;
        private readonly OrderLifecycleService _lifecycle;
        private readonly AdminOrderQuery _orders;

        public OrdersController(AppDbContext context, OrderLifecycleService lifecycle, AdminOrderQuery orders)
        {
            _context = context;
            _lifecycle = lifecycle;
            _orders = orders;
        }

        public async Task<IActionResult> Index([FromQuery] AdminOrderFilter filter)
        {
            if (!ModelState.IsValid) return BadRequest("راجع قيم عوامل التصفية.");
            try { return View(await _orders.GetAsync(filter, HttpContext.RequestAborted)); }
            catch (CommerceRuleException error) { return BadRequest(error.Message); }
        }

        public async Task<IActionResult> Details(int id)
        {
            var order = await _context.Orders
                .AsNoTracking()
                .Include(o => o.OrderItems)
                .Include(o => o.User).Include(o => o.Promotion).Include(o => o.Refunds).ThenInclude(r => r.Items)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (order == null)
            {
                return NotFound();
            }
            

            return View(order);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int id, OrderStatus status, byte[]? rowVersion)
        {
            if (!Enum.IsDefined(status) || rowVersion is null || rowVersion.Length == 0)
            {
                return BadRequest();
            }

            var current = await _context.Orders.AsNoTracking().SingleOrDefaultAsync(order => order.Id == id);
            if (current == null) return NotFound();
            if (!OrderLifecycleService.CanRequestTransition(current, status))
            {
                TempData["Error"] = $"لا يمكن تنفيذ هذا الإجراء الآن. حالة الطلب الحالية: {current.Status.GetDisplayName()}. أعد تحميل الصفحة واختر إجراءً متاحًا.";
                return RedirectToAction(nameof(Details), new { id });
            }
            if (!current.RowVersion.SequenceEqual(rowVersion))
            {
                TempData["Error"] = "تم تحديث الطلب منذ فتح الصفحة. أعد تحميل الصفحة واختر إجراءً متاحًا.";
                return RedirectToAction(nameof(Details), new { id });
            }

            try
            {
                await _lifecycle.TransitionAsync(id, status, rowVersion, User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value, HttpContext.RequestAborted);
            }
            catch (CommerceRuleException error) { TempData["Error"] = $"تعذر تحديث حالة الطلب: {error.Message} أعد تحميل الصفحة."; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [Authorize(Policy = AppPermissions.ManageOrderPayments)]
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmCollection(int id, byte[] rowVersion)
        {
            try
            {
                await _lifecycle.ConfirmCollectionAsync(id, rowVersion ?? [], User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value, HttpContext.RequestAborted);
            }
            catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
