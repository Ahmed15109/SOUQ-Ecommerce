using EcommerceApp.Helpers;
using EcommerceApp.Authorization;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcommerceApp.Areas.Admin.Controllers;

[Area("Admin"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReportsController(CommerceReportService reports) : Controller
{
    [Authorize(Policy = AppPermissions.ManageReports)]
    public async Task<IActionResult> Index(string period = "day", DateOnly? from = null, DateOnly? through = null)
    {
        if (!ModelState.IsValid) return BadRequest("راجع تواريخ الفترة.");
        ViewData["Period"] = period;
        try { var range = reports.Range(period, from, through); return View(await reports.GetAsync(range.From, range.Through, HttpContext.RequestAborted)); }
        catch (CommerceRuleException error) { return BadRequest(error.Message); }
    }
    [Authorize(Policy = AppPermissions.ViewCustomers)]
    public async Task<IActionResult> Customers(int page = 1) => View(await reports.CustomersAsync(page, HttpContext.RequestAborted));
    [Authorize(Policy = AppPermissions.ManageReports)]
    public async Task<IActionResult> Products(string period = "month", DateOnly? from = null, DateOnly? through = null, int page = 1)
    {
        if (!ModelState.IsValid) return BadRequest("راجع تواريخ الفترة.");
        ViewData["Period"] = period;
        try
        {
            var range = reports.Range(period, from, through);
            ViewData["ReportRange"] = new EcommerceApp.ViewModels.CommerceReport { From = range.From, Through = range.Through };
            ViewData["From"] = range.From.ToString("yyyy-MM-dd"); ViewData["Through"] = range.Through.ToString("yyyy-MM-dd");
            return View(await reports.ProductsAsync(range.From, range.Through, page, HttpContext.RequestAborted));
        }
        catch (CommerceRuleException error) { return BadRequest(error.Message); }
    }
}
