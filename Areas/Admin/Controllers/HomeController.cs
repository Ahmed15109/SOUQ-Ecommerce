using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Helpers;
using EcommerceApp.Services;

namespace EcommerceApp.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = AppPermissions.ViewDashboard)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class HomeController : Controller
    {
        private readonly AppDbContext _context;
        private readonly CommerceReportService _reports;
        private readonly AdminOrderQuery _orders;

        public HomeController(AppDbContext context, CommerceReportService reports, AdminOrderQuery orders)
        {
            _context = context;
            _reports = reports;
            _orders = orders;
        }

        public async Task<IActionResult> Index(string period = "day", DateOnly? from = null, DateOnly? through = null)
        {
            if (User.IsInRole(AppRoles.OrderOperations))
            {
                ViewData["StatusCounts"] = await _orders.StatusCountsAsync(HttpContext.RequestAborted);
                return View("Operations", await _context.Orders.AsNoTracking()
                    .Where(o => o.Status == EcommerceApp.Models.OrderStatus.Pending)
                    .OrderBy(o => o.CreatedAt).ThenBy(o => o.Id).Take(10).ToListAsync(HttpContext.RequestAborted));
            }
            if (!ModelState.IsValid) return BadRequest("راجع تواريخ الفترة.");
            ViewData["Period"] = period;
            try
            {
                var range = _reports.Range(period, from, through);
                ViewData["FinancialReport"] = await _reports.GetAsync(range.From, range.Through, HttpContext.RequestAborted, includeBreakdowns: false);
            }
            catch (CommerceRuleException error) { return BadRequest(error.Message); }
            ViewData["StatusCounts"] = await _orders.StatusCountsAsync(HttpContext.RequestAborted);

            ViewData["LatestOrders"] = await _context.Orders
                .AsNoTracking()
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.Id)
                .Take(3)
                .ToListAsync(HttpContext.RequestAborted);

            return View();
        }
    }
}
