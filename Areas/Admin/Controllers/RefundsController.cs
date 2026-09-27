using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using EcommerceApp.Helpers;
using EcommerceApp.Authorization;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcommerceApp.Areas.Admin.Controllers;

public sealed class RefundInput
{
    public int OrderId { get; set; }
    [Required, StringLength(32, MinimumLength = 32)] public string IdempotencyKey { get; set; } = "";
    [Required, MaxLength(500)] public string Reason { get; set; } = "";
    public decimal DeliveryAmount { get; set; }
    public List<RefundLineInput> Items { get; set; } = [];
}
public sealed class RefundLineInput
{
    public int OrderItemId { get; set; }
    public decimal Amount { get; set; }
}

[Area("Admin"), Authorize(Policy = AppPermissions.ManageRefunds)]
public sealed class RefundsController(RefundService refunds) : Controller
{
    [HttpPost, ActionName("Request"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestRefund(RefundInput input)
    {
        if (!ModelState.IsValid) { TempData["Error"] = "راجع مبالغ وسبب الاسترداد."; return Back(input.OrderId); }
        try
        {
            if (input.Items.Any(x => x.Amount < 0)) throw new CommerceRuleException("مبلغ الاسترداد لا يمكن أن يكون سالبًا.");
            await refunds.RequestAsync(new RefundRequest(input.OrderId, input.IdempotencyKey, input.Reason, input.DeliveryAmount,
                input.Items.Where(x => x.Amount != 0).Select(x => new RefundLineRequest(x.OrderItemId, x.Amount)).ToList()),
                User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted);
            TempData["Success"] = "تم حجز المبلغ. أكد الصرف بعد رد المبلغ فعليًا.";
        }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return Back(input.OrderId);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(int orderId, int refundId, bool complete, string? reference, byte[] rowVersion)
    {
        try { await refunds.DecideAsync(orderId, refundId, complete, reference, rowVersion ?? [], User.FindFirstValue(ClaimTypes.NameIdentifier)!, HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { TempData["Error"] = error.Message; }
        return Back(orderId);
    }
    private IActionResult Back(int id) => RedirectToAction("Details", "Orders", new { area = "Admin", id });
}
