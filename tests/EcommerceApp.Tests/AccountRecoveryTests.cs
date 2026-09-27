using System.Net;
using System.Text.RegularExpressions;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class AccountRecoveryTests(SqlServerFixture fixture)
{
    private sealed class Factory(string connection, IAccountEmailService? email = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connection);
            builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
            builder.UseSetting("Database:SeedIdentityOnStartup", "false");
            builder.UseSetting("ShopSettings:PublicOrigin", "https://localhost");
            // Obsolete deployment configuration must never reactivate the removed provider.
            builder.UseSetting("Authentication:Google:ClientId", "unused-test-client");
            builder.UseSetting("Authentication:Google:ClientSecret", "unused-test-secret");
            if (email != null) builder.ConfigureServices(services => services.AddSingleton(email));
        }
    }

    private static HttpClient Client(Factory factory) => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
    private static string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
    private static async Task<HttpResponseMessage> Post(HttpClient client, string path, Dictionary<string, string> values)
    {
        values["__RequestVerificationToken"] = Token(await client.GetStringAsync(path));
        return await client.PostAsync(path, new FormUrlEncodedContent(values));
    }

    [Fact]
    public async Task LoginBudget_DoesNotBlockRecoveryOrConfirmation()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        using var client = Client(factory);
        for (var i = 0; i < 10; i++) await Post(client, "/Account/Login", new() { ["Email"] = "nobody@example.test", ["Password"] = "Wrong-password123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(client, "/Account/Login", new())).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await Post(client, "/Account/ForgotPassword", new() { ["Email"] = "nobody@example.test" })).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await Post(client, "/Account/ResendConfirmation", new() { ["Email"] = "nobody@example.test" })).StatusCode);
    }

    [Theory]
    [InlineData("ForgotPassword")]
    [InlineData("ResendConfirmation")]
    public async Task MissingEmailConfiguration_IsReportedHonestly(string action)
    {
        await using var factory = new Factory(fixture.ConnectionString);
        using var client = Client(factory);
        var response = await Post(client, "/Account/" + action, new() { ["Email"] = "nobody@example.test" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("خدمة البريد", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    private sealed class Mail : IAccountEmailService
    {
        public bool IsConfigured => true;
        public bool Fail { get; set; }
        public List<string> Messages { get; } = [];
        public Task SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new System.Net.Mail.SmtpException("test-only delivery failure");
            Messages.Add(htmlBody);
            return Task.CompletedTask;
        }
        public string Link => WebUtility.HtmlDecode(Regex.Match(Messages.Last(), "href=\"([^\"]+)\"").Groups[1].Value);
    }

    private static async Task<ApplicationUser> User(Factory factory, bool confirmed = true)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = Guid.NewGuid().ToString("N") + "+qa@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = confirmed, FullName = "عميل الاختبار", SecurityStamp = Guid.NewGuid().ToString() };
        Assert.True((await users.CreateAsync(user, "Original-password123")).Succeeded);
        return user;
    }

    private static async Task<HttpResponseMessage> Reset(HttpClient client, string link, string password, string? confirmation = null)
    {
        var query = QueryHelpers.ParseQuery(new Uri(link).Query);
        var html = await client.GetStringAsync(link);
        return await client.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(new Dictionary<string,string>
        {
            ["Email"] = query["email"].ToString(), ["Token"] = query["token"].ToString(),
            ["Password"] = password, ["ConfirmPassword"] = confirmation ?? password, ["__RequestVerificationToken"] = Token(html)
        }));
    }

    [Fact]
    public async Task Recovery_ResetValidationReplayAndRealLoginLogout_Work()
    {
        var mail = new Mail();
        await using var factory = new Factory(fixture.ConnectionString, mail);
        var user = await User(factory);
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/Account/ForgotPassword", new() { ["Email"] = user.Email! })).StatusCode);
        Assert.Single(mail.Messages);
        var link = mail.Link;
        Assert.Equal("localhost", new Uri(link).Host);
        Assert.Equal(user.Email, QueryHelpers.ParseQuery(new Uri(link).Query)["email"].ToString());
        var form = WebUtility.HtmlDecode(await client.GetStringAsync(link));
        Assert.Contains("حرف لاتيني كبير", form);
        var invalid = await Reset(client, link, "lowercase123");
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("حرف لاتيني كبير", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()));
        var mismatch = await Reset(client, link, "Changed-password123", "Different-password123");
        Assert.Equal(HttpStatusCode.OK, mismatch.StatusCode);
        Assert.Contains("القيمتان غير متطابقتين", WebUtility.HtmlDecode(await mismatch.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.OK, (await Reset(client, link, "Changed-password123")).StatusCode);
        var replay = await Reset(client, link, "Another-password123");
        Assert.Contains("رمز التحقق غير صالح", WebUtility.HtmlDecode(await replay.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/Account/Login", new() { ["Email"] = user.Email!, ["Password"] = "Original-password123" })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, "/Account/Login", new() { ["Email"] = user.Email!, ["Password"] = "Changed-password123" })).StatusCode);
        var accountPage = await client.GetStringAsync("/Addresses");
        Assert.DoesNotContain("/Account/Security", accountPage);
        Assert.Contains("/Account/Logout", accountPage);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/Account/Logout", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string,string> { ["__RequestVerificationToken"] = Token(accountPage) }))).StatusCode);
        Assert.Contains("Login", (await client.GetAsync("/Addresses")).Headers.Location!.ToString());
    }

    [Fact]
    public async Task Confirmation_GeneratedEncodedLink_ConfirmsAndCanBeReopenedSafely()
    {
        var mail = new Mail();
        await using var factory = new Factory(fixture.ConnectionString, mail);
        var user = await User(factory, false);
        using var client = Client(factory);
        await Post(client, "/Account/ResendConfirmation", new() { ["Email"] = user.Email! });
        Assert.Single(mail.Messages);
        var link = mail.Link;
        Assert.Equal(user.Id, QueryHelpers.ParseQuery(new Uri(link).Query)["userId"].ToString());
        Assert.Contains("تم تأكيد البريد", WebUtility.HtmlDecode(await client.GetStringAsync(link)));
        using (var scope = factory.Services.CreateScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id))!.EmailConfirmed);
        Assert.Contains("تم تأكيد البريد", WebUtility.HtmlDecode(await client.GetStringAsync(link)));
        await Post(client, "/Account/ResendConfirmation", new() { ["Email"] = user.Email! });
        Assert.Single(mail.Messages); // Confirmed accounts do not receive redundant emails.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiredTokens_DoNotChangeAccountState(bool confirmation)
    {
        var mail = new Mail();
        await using var factory = new Factory(fixture.ConnectionString, mail);
        var user = await User(factory, !confirmation);
        using var client = Client(factory);
        await Post(client, confirmation ? "/Account/ResendConfirmation" : "/Account/ForgotPassword", new() { ["Email"] = user.Email! });
        factory.Services.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value.TokenLifespan = TimeSpan.FromSeconds(-1);
        var result = confirmation ? await client.GetAsync(mail.Link) : await Reset(client, mail.Link, "Changed-password123");
        var html = WebUtility.HtmlDecode(await result.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Contains("انتهت صلاحيته", html);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var persisted = (await users.FindByIdAsync(user.Id))!;
        Assert.Equal(!confirmation, persisted.EmailConfirmed);
        Assert.True(await users.CheckPasswordAsync(persisted, "Original-password123"));
    }

    [Theory]
    [InlineData("ForgotPassword")]
    [InlineData("ResendConfirmation")]
    public async Task Recovery_InvalidInputAndAbuseLimit_AreArabicAndDoNotBlockOtherActions(string action)
    {
        var mail = new Mail();
        await using var factory = new Factory(fixture.ConnectionString, mail);
        using var client = Client(factory);
        for (var i = 0; i < 10; i++)
        {
            var invalid = await Post(client, "/Account/" + action, new() { ["Email"] = "invalid-email" });
            Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
            Assert.Contains("البريد الإلكتروني", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()));
        }
        var limited = await Post(client, "/Account/" + action, new() { ["Email"] = "missing@example.test" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter!.Delta > TimeSpan.Zero);
        Assert.Contains("لم يتم تنفيذ هذه المحاولة", await limited.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/" + action)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/ConfirmEmail?userId=absent&token=bad")).StatusCode);
        Assert.Empty(mail.Messages);
    }

    [Theory]
    [InlineData("ForgotPassword")]
    [InlineData("ResendConfirmation")]
    public async Task UnknownUnconfirmedAndMailFailures_DoNotExposeExistenceOrClaimDelivery(string action)
    {
        var mail = new Mail { Fail = true };
        await using var factory = new Factory(fixture.ConnectionString, mail);
        var user = await User(factory, action == "ForgotPassword");
        using var client = Client(factory);
        foreach (var email in new[] { user.Email!, "absent@example.test" })
        {
            var result = await Post(client, "/Account/" + action, new() { ["Email"] = email });
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var html = WebUtility.HtmlDecode(await result.Content.ReadAsStringAsync());
            Assert.Contains("قد تكون خدمة البريد غير متاحة", html);
            Assert.DoesNotContain("test-only delivery failure", html);
            Assert.DoesNotContain(email, html);
        }
        Assert.Empty(mail.Messages);
    }

    [Fact]
    public async Task RemovedFeatures_AreGoneEvenWithLegacyGoogleConfiguration_IdentityPolicyRemains()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        using var client = Client(factory);
        foreach (var page in new[] { "Login", "Register" })
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync("/Account/" + page));
            Assert.DoesNotContain("جوجل", html); Assert.DoesNotContain("ExternalLogin", html);
        }
        foreach (var route in new[] { "/Account/Security", "/Account/SetTwoFactor", "/Account/ExternalLogin", "/Account/ExternalLoginCallback", "/signin-google" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(route, new FormUrlEncodedContent([]))).StatusCode);
        }
        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.DoesNotContain(schemes, x => x.Name == "Google");
        var policy = factory.Services.GetRequiredService<IOptions<IdentityOptions>>().Value;
        Assert.Equal(8, policy.Password.RequiredLength); Assert.True(policy.Password.RequireDigit);
        Assert.True(policy.Password.RequireUppercase); Assert.True(policy.Password.RequireLowercase);
        Assert.Equal(5, policy.Lockout.MaxFailedAccessAttempts);
    }

    [Fact]
    public async Task ExistingTwoFactorAccount_StillRequiresAndAcceptsEmailCode()
    {
        var mail = new Mail();
        await using var factory = new Factory(fixture.ConnectionString, mail);
        var user = await User(factory);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.SetTwoFactorEnabledAsync((await users.FindByIdAsync(user.Id))!, true)).Succeeded);
        }
        using var client = Client(factory);
        var login = await Post(client, "/Account/Login", new() { ["Email"] = user.Email!, ["Password"] = "Original-password123" });
        Assert.Contains("TwoFactor", login.Headers.Location!.ToString());
        var page = await client.GetStringAsync(login.Headers.Location);
        var code = Regex.Match(mail.Messages.Single(), "<strong>([0-9]+)</strong>").Groups[1].Value;
        Assert.NotEmpty(code);
        var result = await client.PostAsync("/Account/TwoFactor", new FormUrlEncodedContent(new Dictionary<string,string> { ["Code"] = code, ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Addresses")).StatusCode);
    }

    [Fact]
    public async Task InvalidConfirmationTokensAndCallbackLimit_AreSafeAndArabic()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var user = await User(factory, false);
        using var client = Client(factory);
        foreach (var token in new[] { "", "invalid", "abc%2B%2F%3D", new string('x', 1000) })
        {
            var response = await client.GetAsync($"/Account/ConfirmEmail?userId={user.Id}&token={token}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("رابط التأكيد غير صالح", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        }
        for (var i = 4; i < 30; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/ConfirmEmail")).StatusCode);
        var limited = await client.GetAsync("/Account/ConfirmEmail");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/ResendConfirmation")).StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.False((await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id))!.EmailConfirmed);
    }

    [Fact]
    public async Task InvalidResetTokensAndUnconfirmedEmail_DoNotChangePasswordOrDiscloseAccount()
    {
        var mail = new Mail();
        await using var factory = new Factory(fixture.ConnectionString, mail);
        var unconfirmed = await User(factory, false); var confirmed = await User(factory);
        using var client = Client(factory);
        await Post(client, "/Account/ForgotPassword", new() { ["Email"] = unconfirmed.Email! });
        Assert.Empty(mail.Messages);
        foreach (var email in new[] { confirmed.Email!, "absent@example.test" })
        {
            var link = QueryHelpers.AddQueryString("https://localhost/Account/ResetPassword", new Dictionary<string,string?> { ["email"] = email, ["token"] = "invalid+/=" });
            var result = await Reset(client, link, "Changed-password123");
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            Assert.Contains("رمز التحقق غير صالح", WebUtility.HtmlDecode(await result.Content.ReadAsStringAsync()));
        }
        Assert.Contains("رابط إعادة التعيين غير صالح", WebUtility.HtmlDecode(await client.GetStringAsync("/Account/ResetPassword")));
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.CheckPasswordAsync((await users.FindByIdAsync(confirmed.Id))!, "Original-password123"));
    }
}
