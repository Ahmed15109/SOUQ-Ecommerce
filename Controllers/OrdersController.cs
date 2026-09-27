using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using EcommerceApp.Data;
using EcommerceApp.Models;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Services;

namespace EcommerceApp.Controllers
{
    [Authorize]
    public class OrdersController : Controller
    {
        private readonly AppDbContext _context;
        private readonly OrderLifecycleService _lifecycle;

        public OrdersController(AppDbContext context, OrderLifecycleService lifecycle)
        {
            _context = context;
            _lifecycle = lifecycle;
        }

        public async Task<IActionResult> Index(int page = 1, int pageSize = 10)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var orders = await _context.Orders
                .AsNoTracking()
                .Where(o => o.UserId == userId)
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.Id)
                .ToPagedListAsync(page, pageSize, defaultPageSize: 10, maxPageSize: 50);

            return View(orders);
        }

        public async Task<IActionResult> Details(int id)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var order = await _context.Orders
                .AsNoTracking()
                .Include(o => o.OrderItems)
                .Include(o => o.Refunds)
                .FirstOrDefaultAsync(m => m.Id == id && m.UserId == userId);

            if (order == null)
            {
                return NotFound();
            }

            ViewBag.Subtotal = order.Subtotal;
            ViewBag.DeliveryFee = order.DeliveryFee;
            ViewBag.Total = order.Total;

            return View(order);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(int id, byte[]? rowVersion)
        {
            if (rowVersion is null || rowVersion.Length == 0) return BadRequest();

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var order = await _context.Orders.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId);
            if (order == null) return NotFound();

            if (order.Status == OrderStatus.Canceled || !OrderLifecycleService.CanRequestTransition(order, OrderStatus.Canceled))
            {
                TempData["Error"] = $"لا يمكن إلغاء الطلب الآن. حالته الحالية: {order.Status.GetDisplayName()}. أعد تحميل الصفحة لعرض أحدث حالة.";
                return RedirectToAction(nameof(Details), new { id });
            }
            if (!order.RowVersion.SequenceEqual(rowVersion))
            {
                TempData["Error"] = "تغيرت حالة الطلب منذ فتح الصفحة. أعد تحميل الصفحة وراجع حالته قبل الإلغاء.";
                return RedirectToAction(nameof(Details), new { id });
            }

            try
            {
                await _lifecycle.TransitionAsync(id, OrderStatus.Canceled, rowVersion, userId!, HttpContext.RequestAborted);
                TempData["Message"] = "تم إلغاء الطلب بنجاح.";
            }
            catch (CommerceRuleException error)
            {
                TempData["Error"] = $"تعذر إلغاء الطلب: {error.Message} أعد تحميل الصفحة لعرض أحدث حالة.";
            }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
