using System.Net;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.Services;
using EcommerceApp.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EcommerceApp.Controllers
{
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AccountController : Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IFavoritesService _favoritesService;
        private readonly IAccountEmailService _emailService;
        private readonly ILogger<AccountController> _logger;
        private readonly PublicUrlService _publicUrls;

        public AccountController(
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            IFavoritesService favoritesService,
            IAccountEmailService emailService,
            ILogger<AccountController> logger,
            PublicUrlService publicUrls)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _favoritesService = favoritesService;
            _emailService = emailService;
            _logger = logger;
            _publicUrls = publicUrls;
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user != null)
            {
                var result = await _signInManager.PasswordSignInAsync(
                    user,
                    model.Password,
                    model.RememberMe,
                    lockoutOnFailure: true);

                if (result.Succeeded)
                {
                    await MergeSessionStateAsync(user);
                    return await RedirectAfterLoginAsync(user, returnUrl);
                }

                if (result.RequiresTwoFactor)
                {
                    return RedirectToAction(nameof(TwoFactor), new { returnUrl, rememberMe = model.RememberMe });
                }

            }

            ModelState.AddModelError(
                string.Empty,
                "تعذر تسجيل الدخول. تحقق من البيانات وتأكيد البريد، أو حاول مرة أخرى لاحقًا.");

            return View(model);
        }

        [HttpGet]
        public IActionResult Register(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> Register(RegisterViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (_userManager.Options.SignIn.RequireConfirmedEmail && !_emailService.IsConfigured)
            {
                ModelState.AddModelError(string.Empty, "خدمة البريد الإلكتروني غير مهيأة حاليًا.");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = new ApplicationUser
            {
                CreatedAtUtc = DateTime.UtcNow,
                UserName = model.Email.Trim(),
                Email = model.Email.Trim(),
                FullName = model.FullName.Trim(),
                PhoneNumber = model.PhoneNumber.Trim()
            };

            var creation = await _userManager.CreateAsync(user, model.Password);
            if (!creation.Succeeded)
            {
                AddIdentityErrors(creation);

                return View(model);
            }

            var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.User);
            if (!roleResult.Succeeded)
            {
                await _userManager.DeleteAsync(user);
                AddIdentityErrors(roleResult);

                return View(model);
            }

            await _favoritesService.MergeSessionFavoritesAsync(user.Id, HttpContext.Session);

            if (_userManager.Options.SignIn.RequireConfirmedEmail)
            {
                ViewData["EmailSent"] = await SendConfirmationEmailAsync(user);
                return View("RegistrationPending", user.Email);
            }

            await _signInManager.SignInAsync(user, isPersistent: false);
            HttpContext.Session.SetString("SessionUserId", user.Id);
            return await RedirectAfterLoginAsync(user, returnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            HttpContext.Session.Clear();
            await _signInManager.SignOutAsync();
            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        [EnableRateLimiting("confirmation-link")]
        public Task<IActionResult> ConfirmEmail(string? userId, string? token)
        {
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token))
            {
                ViewData["Confirmed"] = false;
                return Task.FromResult<IActionResult>(View("EmailConfirmed"));
            }

            return ConfirmEmailCore(userId, token);
        }

        [HttpGet]
        public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

        [HttpGet]
        public IActionResult ResendConfirmation() =>
            View(new ResendConfirmationViewModel());

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> ResendConfirmation(ResendConfirmationViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            if (!_emailService.IsConfigured) return EmailUnavailable();
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email.Trim());
                if (user is { EmailConfirmed: false })
                {
                    await SendConfirmationEmailAsync(user);
                }
            }

            return View("ConfirmationRequested");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            if (!_emailService.IsConfigured) return EmailUnavailable();
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email.Trim());
                if (user?.EmailConfirmed == true)
                {
                    var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                    var callback = _publicUrls.AccountLink(nameof(ResetPassword), new Dictionary<string, string?> { ["email"] = user.Email, ["token"] = token });

                    await TrySendEmailAsync(
                        user.Email!,
                        "إعادة تعيين كلمة المرور",
                        $"<p>استخدم الرابط التالي لإعادة تعيين كلمة المرور:</p><p><a href=\"{WebUtility.HtmlEncode(callback)}\">إعادة تعيين كلمة المرور</a></p>",
                        HttpContext.RequestAborted);
                }
            }

            return View("RecoveryRequested");
        }

        [HttpGet]
        public IActionResult ResetPassword(string? email, string? token)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(token))
            {
                return View("InvalidRecoveryLink");
            }

            return View(new ResetPasswordViewModel { Email = email, Token = token });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                ModelState.AddModelError(string.Empty, "رمز التحقق غير صالح أو انتهت صلاحيته.");
                return View(model);
            }

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
            if (!result.Succeeded)
            {
                AddIdentityErrors(result);
                return View(model);
            }

            return View("PasswordResetComplete");
        }

        [HttpGet]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> TwoFactor(string? returnUrl = null, bool rememberMe = false)
        {
            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
            if (user == null)
            {
                return RedirectToAction(nameof(Login));
            }

            if (!_emailService.IsConfigured || string.IsNullOrWhiteSpace(user.Email))
            {
                TempData["Error"] = "تعذر إرسال رمز التحقق.";
                return RedirectToAction(nameof(Login));
            }

            var code = await _userManager.GenerateTwoFactorTokenAsync(user, TokenOptions.DefaultEmailProvider);
            if (!await TrySendEmailAsync(
                    user.Email,
                    "رمز التحقق",
                    $"<p>رمز التحقق الخاص بك: <strong>{WebUtility.HtmlEncode(code)}</strong></p>",
                    HttpContext.RequestAborted))
            {
                TempData["Error"] = "تعذر إرسال رمز التحقق. حاول مرة أخرى لاحقًا.";
                return RedirectToAction(nameof(Login));
            }

            ViewData["ReturnUrl"] = returnUrl;
            return View(new TwoFactorViewModel { RememberMe = rememberMe });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> TwoFactor(
            TwoFactorViewModel model,
            string? returnUrl = null)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
            if (user == null)
            {
                return RedirectToAction(nameof(Login));
            }

            var result = await _signInManager.TwoFactorSignInAsync(
                TokenOptions.DefaultEmailProvider,
                model.Code.Replace(" ", string.Empty),
                model.RememberMe,
                rememberClient: false);

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, "رمز التحقق غير صحيح.");
                return View(model);
            }

            await MergeSessionStateAsync(user);
            return await RedirectAfterLoginAsync(user, returnUrl);
        }

        [HttpGet]
        public IActionResult AccessDenied() => View();

        [Authorize]
        [HttpGet]
        public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

        [Authorize]
        [HttpPost, ValidateAntiForgeryToken]
        [EnableRateLimiting("authentication")]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            user.MustChangePassword = false;
            var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
            if (!result.Succeeded)
            {
                user.MustChangePassword = true;
                AddIdentityErrors(result);
                return View(model);
            }

            await _signInManager.RefreshSignInAsync(user);
            TempData["Message"] = "تم تغيير كلمة المرور بنجاح.";
            return await RedirectAfterLoginAsync(user, null);
        }

        private async Task<IActionResult> ConfirmEmailCore(string userId, string token)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                ViewData["Confirmed"] = false;
                return View("EmailConfirmed");
            }

            var result = await _userManager.ConfirmEmailAsync(user, token);
            ViewData["Confirmed"] = result.Succeeded;
            return View("EmailConfirmed");
        }

        private IActionResult EmailUnavailable()
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View("EmailUnavailable");
        }

        private async Task<bool> SendConfirmationEmailAsync(ApplicationUser user)
        {
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            var callback = _publicUrls.AccountLink(nameof(ConfirmEmail), new Dictionary<string, string?> { ["userId"] = user.Id, ["token"] = token });

            return await TrySendEmailAsync(
                user.Email!,
                "تأكيد البريد الإلكتروني",
                $"<p>يرجى تأكيد بريدك الإلكتروني:</p><p><a href=\"{WebUtility.HtmlEncode(callback)}\">تأكيد البريد الإلكتروني</a></p>",
                HttpContext.RequestAborted);
        }

        private async Task<bool> TrySendEmailAsync(
            string recipient,
            string subject,
            string htmlBody,
            CancellationToken cancellationToken)
        {
            try
            {
                await _emailService.SendAsync(recipient, subject, htmlBody, cancellationToken);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "Account email delivery failed for message type {Subject}; failure type {FailureType}.",
                    subject, exception.GetType().Name);
                return false;
            }
        }

        private async Task MergeSessionStateAsync(ApplicationUser user)
        {
            var previousUserId = HttpContext.Session.GetString("SessionUserId");
            if (!string.IsNullOrWhiteSpace(previousUserId) && previousUserId != user.Id)
            {
                HttpContext.Session.Remove("Cart");
                HttpContext.Session.Remove("Favorites");
            }

            await _favoritesService.MergeSessionFavoritesAsync(user.Id, HttpContext.Session);
            HttpContext.Session.SetString("SessionUserId", user.Id);
        }

        private async Task<IActionResult> RedirectAfterLoginAsync(ApplicationUser user, string? returnUrl)
        {
            if (user.MustChangePassword)
                return RedirectToAction(nameof(ChangePassword));

            if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return LocalRedirect(returnUrl);
            }

            var roles = await _userManager.GetRolesAsync(user);
            return roles.Contains(AppRoles.Admin) || roles.Contains(AppRoles.SuperAdmin) || roles.Contains(AppRoles.OperationsAdmin) || roles.Contains(AppRoles.OrderOperations)
                ? RedirectToAction("Index", "Home", new { area = "Admin" })
                : RedirectToAction("Index", "Home");
        }

        private void AddIdentityErrors(IdentityResult result)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
        }
    }
}
