using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using EcommerceApp.Services;
using EcommerceApp.Authorization;
using EcommerceApp.Helpers;
using System.Security.Claims;

namespace EcommerceApp.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = AppPermissions.ViewDashboard)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class NotificationsController : Controller
    {
        private readonly INotificationService _notificationService;

        public NotificationsController(INotificationService notificationService)
        {
            _notificationService = notificationService;
        }

        public async Task<IActionResult> Index(int page = 1, int pageSize = 20)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Challenge();
            }

            var notifications = await _notificationService.GetAdminNotificationsPagedAsync(userId, page, pageSize);
            return View(notifications);
        }

        [HttpGet]
        public async Task<IActionResult> Summary([FromServices] AdminOrderQuery orders)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Challenge();
            var counts = await orders.StatusCountsAsync(HttpContext.RequestAborted);
            return Json(new { unread = await _notificationService.GetUnreadCountAsync(userId, true),
                pending = counts.GetValueOrDefault(EcommerceApp.Models.OrderStatus.Pending),
                processing = counts.GetValueOrDefault(EcommerceApp.Models.OrderStatus.Processing),
                shipped = counts.GetValueOrDefault(EcommerceApp.Models.OrderStatus.Shipped),
                failedDelivery = counts.GetValueOrDefault(EcommerceApp.Models.OrderStatus.FailedDelivery) });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Open(int id)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Challenge();
            var notification = await _notificationService.FindAccessibleAsync(id, userId, true);
            if (notification == null) return NotFound();
            await _notificationService.MarkAsReadAsync(id, userId, true);
            if (notification.OrderId is { } orderId) return RedirectToAction("Details", "Orders", new { id = orderId });
            if (notification.PharmacyRequestId is { } pharmacyId) return RedirectToAction("Details", "PharmacyRequests", new { id = pharmacyId });
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAllAsRead()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Challenge();
            await _notificationService.MarkAllAsReadAsync(userId, isAdmin: true, HttpContext.RequestAborted);
            TempData["Success"] = "تم تحديد جميع الإشعارات كمقروءة.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAsRead(int id)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            await _notificationService.MarkAsReadAsync(id, userId, isAdmin: true);
            return RedirectToAction(nameof(Index));
        }
    }
}
