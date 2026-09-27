using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EcommerceApp.Controllers;

[Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PrivacyController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AccountPrivacyService privacy) : Controller
{
    public IActionResult DeleteAccount() => View();

    [HttpPost, ActionName("DeleteAccount"), ValidateAntiForgeryToken, EnableRateLimiting("authentication")]
    public async Task<IActionResult> DeleteAccountConfirmed(string password, string confirmation)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (confirmation != "حذف حسابي" || string.IsNullOrEmpty(password) ||
            !(await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded)
        {
            ModelState.AddModelError("", "أدخل كلمة المرور وعبارة التأكيد. حسابات الدخول الخارجي يمكنها تعيين كلمة مرور من استعادة الحساب أولًا.");
            return View("DeleteAccount");
        }
        try { await privacy.AnonymizeAsync(user.Id, user.SecurityStamp ?? "", HttpContext.RequestAborted); }
        catch (CommerceRuleException error) { ModelState.AddModelError("", error.Message); return View("DeleteAccount"); }
        await signIn.SignOutAsync();
        HttpContext.Session.Clear();
        TempData["Success"] = "تم حذف بيانات الحساب وإغلاق الدخول. يبقى الحد الأدنى من سجل الطالب والمعاملات بصورة مستعارة الهوية.";
        return RedirectToAction("Index", "Home");
    }
}
