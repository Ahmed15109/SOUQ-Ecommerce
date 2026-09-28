using System.Collections.Concurrent;
using System.Net;
using EcommerceApp.Data;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EcommerceApp.Tests;

public sealed class SuperAdminPasswordResetTests
{
    // Synthetic test credentials only; never production configuration.
    private const string Email = "reset-target@example.test";
    private const string OriginalPassword = "Original-test123";
    private const string NewPassword = "Replacement-test456";

    [Fact]
    public async Task ExistingSuperAdmin_ResetUsesIdentityAndOnlyChangesSelectedAccount()
    {
        using var test = new Harness();
        var target = await test.AddUser(Email, AppRoles.SuperAdmin);
        await test.AddUser("other@example.test", AppRoles.SuperAdmin);
        var before = await test.Snapshot();
        var stamp = target.SecurityStamp;
        var oldHash = target.PasswordHash;
        test.Logs.Messages.Clear();

        await test.Reset();

        var resetLogs = test.Logs.Messages.ToArray();
        test.Db.ChangeTracker.Clear();
        target = (await test.Users.FindByEmailAsync(Email))!;
        Assert.True(await test.Users.CheckPasswordAsync(target, NewPassword));
        Assert.False(await test.Users.CheckPasswordAsync(target, OriginalPassword));
        Assert.NotEqual(stamp, target.SecurityStamp);
        Assert.Equal(new[] { AppRoles.SuperAdmin }, await test.Users.GetRolesAsync(target));
        var after = await test.Snapshot();
        Assert.Equal(before.Where(x => !x.Contains(target.Id)), after.Where(x => !x.Contains(target.Id)));
        Assert.Equal(2, await test.Db.Users.CountAsync());
        Assert.Equal(1, await test.Db.Roles.CountAsync());
        Assert.Equal(2, await test.Db.UserRoles.CountAsync());
        Assert.False(target.EmailConfirmed);
        Assert.True(target.MustChangePassword);

        Assert.Contains("SuperAdmin password reset completed; the one-off process will now exit.", resetLogs);
        Assert.NotEmpty(test.Tokens.LastToken!);
        foreach (var secret in new[] { Email, OriginalPassword, NewPassword, oldHash!, target.PasswordHash!,
                     stamp!, target.SecurityStamp!, test.Tokens.LastToken! })
            Assert.DoesNotContain(secret, string.Join('\n', resetLogs));
    }

    [Theory]
    [InlineData(null, "does not exist")]
    [InlineData(AppRoles.Admin, "not a SuperAdmin")]
    [InlineData(AppRoles.User, "not a SuperAdmin")]
    public async Task MissingOrNonSuperAdminAccount_FailsWithoutAnyChanges(string? role, string error)
    {
        using var test = new Harness();
        if (role != null) await test.AddUser(Email, role);
        await test.AddUser("other@example.test", AppRoles.SuperAdmin);
        var before = await test.Snapshot();
        test.Logs.Messages.Clear();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => test.Reset());

        Assert.Contains(error, exception.Message);
        Assert.Equal(before, await test.Snapshot());
        Assert.Null(test.Tokens.LastToken);
        AssertSafeFailure(test, exception);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("lowercase123")]
    [InlineData("UPPERCASE123")]
    [InlineData("MissingDigits")]
    public async Task InvalidPassword_IdentityRejectsItWithoutPersistingChanges(string password)
    {
        using var test = new Harness();
        await test.AddUser(Email, AppRoles.SuperAdmin);
        var before = await test.Snapshot();
        test.Configuration["SuperAdmin:Password"] = password;
        test.Logs.Messages.Clear();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => test.Reset());

        Assert.Contains("Identity password policy", exception.Message);
        Assert.Equal(before, await test.Snapshot());
        AssertSafeFailure(test, exception, password);
    }

    [Fact]
    public async Task ResetRespectsStricterConfiguredIdentityPolicy()
    {
        using var test = new Harness();
        await test.AddUser(Email, AppRoles.SuperAdmin);
        test.Users.Options.Password.RequiredLength = 64;
        var before = await test.Snapshot();
        await Assert.ThrowsAsync<InvalidOperationException>(() => test.Reset());
        Assert.Equal(before, await test.Snapshot());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task DisabledOperation_DoesNotChangePasswordOrLog(string? enabled)
    {
        using var test = new Harness();
        await test.AddUser(Email, AppRoles.SuperAdmin);
        test.Configuration["Operations:ResetSuperAdminPasswordOnly"] = enabled;
        var before = await test.Snapshot();
        test.Logs.Messages.Clear();
        await test.Reset();
        Assert.Empty(test.Logs.Messages);
        Assert.Null(test.Tokens.LastToken);
        Assert.Equal(before, await test.Snapshot());
    }

    [Theory]
    [InlineData("Operations:SeedIdentityOnly")]
    [InlineData("Operations:BootstrapOperationsAdmins")]
    [InlineData("Database:ApplyMigrationsOnStartup")]
    [InlineData("Database:SeedIdentityOnStartup")]
    public async Task ConflictingOperations_FailWithoutChanges(string mode)
    {
        using var test = new Harness();
        await test.AddUser(Email, AppRoles.SuperAdmin);
        var before = await test.Snapshot();
        test.Configuration[mode] = "true";
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => test.Reset());
        Assert.Contains("must run alone", exception.Message);
        Assert.Null(test.Tokens.LastToken);
        Assert.Equal(before, await test.Snapshot());
    }

    [Theory]
    [InlineData("SuperAdmin:Email")]
    [InlineData("SuperAdmin:Password")]
    public async Task MissingConfiguration_FailsWithoutChanges(string key)
    {
        using var test = new Harness();
        await test.AddUser(Email, AppRoles.SuperAdmin);
        var before = await test.Snapshot();
        test.Configuration[key] = " ";
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => test.Reset());
        Assert.Contains("requires SuperAdmin:Email and SuperAdmin:Password", exception.Message);
        Assert.Null(test.Tokens.LastToken);
        Assert.Equal(before, await test.Snapshot());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task NormalStartup_DoesNotRunResetEvenWithCredentials(string? enabled)
    {
        await using var factory = new StartupFactory(enabled);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Home/Privacy")).StatusCode);
    }

    [Fact]
    public async Task ResetMode_CompletesAndExitsBeforeStartingWebHost()
    {
        using var test = new Harness();
        await test.AddUser(Email, AppRoles.SuperAdmin);
        using var factory = new StartupFactory("true", resetHarness: test);

        // WebApplicationFactory expects a running host; a successful one-off returns instead.
        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("server has not been started", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SuperAdmin password reset completed; the one-off process will now exit.", test.Logs.Messages);
        test.Db.ChangeTracker.Clear();
        Assert.True(await test.Users.CheckPasswordAsync((await test.Users.FindByEmailAsync(Email))!, NewPassword));
    }

    [Fact]
    public void ResetMode_DoesNotBypassProductionValidation()
    {
        using var factory = new StartupFactory("true", production: true);
        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Production configuration is invalid", exception.Message);
        Assert.Contains("AllowedHosts", exception.Message);
    }

    [Fact]
    public void ResetMode_RunsStartupOptionsValidationBeforeAccessingIdentity()
    {
        using var factory = new StartupFactory("true", invalidOptions: true);
        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("ShopSettings:PublicOrigin", exception.Message);
    }

    private static void AssertSafeFailure(Harness test, Exception exception, string? password = null)
    {
        var output = exception + "\n" + string.Join('\n', test.Logs.Messages);
        foreach (var secret in new[] { Email, OriginalPassword, NewPassword, password, test.Tokens.LastToken })
            if (!string.IsNullOrEmpty(secret)) Assert.DoesNotContain(secret, output);
        Assert.DoesNotContain("reset completed", output);
    }

    private sealed class StartupFactory(string? enabled, bool production = false, bool invalidOptions = false, Harness? resetHarness = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(production ? "Production" : "Testing");
            builder.UseSetting("Operations:ResetSuperAdminPasswordOnly", enabled ?? "false");
            builder.UseSetting("Operations:SeedIdentityOnly", "false");
            builder.UseSetting("Operations:BootstrapOperationsAdmins", "false");
            builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
            builder.UseSetting("Database:SeedIdentityOnStartup", "false");
            builder.UseSetting("SuperAdmin:Email", Email);
            builder.UseSetting("SuperAdmin:Password", NewPassword);
            // Any accidental Identity access during normal startup fails instead of using a real DB.
            builder.UseSetting("ConnectionStrings:DefaultConnection", "invalid-test-connection");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("ShopSettings:PublicOrigin", invalidOptions ? "http://invalid" : "https://localhost");
            if (resetHarness != null)
            {
                builder.ConfigureServices(services => services.AddSingleton(resetHarness.Users));
                builder.ConfigureLogging(logging => logging.AddProvider(resetHarness.Logs));
            }
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;
        public IConfiguration Configuration { get; } = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Operations:ResetSuperAdminPasswordOnly"] = "true",
            ["SuperAdmin:Email"] = Email,
            ["SuperAdmin:Password"] = NewPassword
        }).Build();
        public RecordingLogs Logs { get; } = new();
        public UserManager<ApplicationUser> Users => scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        public AppDbContext Db => scope.ServiceProvider.GetRequiredService<AppDbContext>();
        public RecordingTokenProvider Tokens => scope.ServiceProvider.GetRequiredService<RecordingTokenProvider>();

        public Harness()
        {
            var services = new ServiceCollection();
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
            services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.User.RequireUniqueEmail = true;
            }).AddRoles<IdentityRole>().AddEntityFrameworkStores<AppDbContext>()
                .AddErrorDescriber<ArabicIdentityErrorDescriber>()
                .AddTokenProvider<RecordingTokenProvider>(TokenOptions.DefaultProvider);
            services.AddScoped<RecordingTokenProvider>();
            provider = services.BuildServiceProvider();
            scope = provider.CreateScope();
        }

        public async Task<ApplicationUser> AddUser(string email, string role)
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            if (!await roles.RoleExistsAsync(role)) Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
            var user = new ApplicationUser { Email = email, UserName = email, FullName = "Test Account", MustChangePassword = true };
            Assert.True((await Users.CreateAsync(user, OriginalPassword)).Succeeded);
            Assert.True((await Users.AddToRoleAsync(user, role)).Succeeded);
            return user;
        }

        public Task Reset() => SuperAdminPasswordReset.ResetAsync(Users, Configuration, Logs.CreateLogger("Reset"));

        public async Task<string[]> Snapshot()
        {
            Db.ChangeTracker.Clear();
            var users = await Db.Users.AsNoTracking().OrderBy(user => user.Id).ToListAsync();
            var roles = await Db.Roles.AsNoTracking().OrderBy(role => role.Id).ToListAsync();
            var memberships = await Db.UserRoles.AsNoTracking().OrderBy(role => role.UserId).ToListAsync();
            return users.Select(user => System.Text.Json.JsonSerializer.Serialize(user))
                .Concat(roles.Select(role => System.Text.Json.JsonSerializer.Serialize(role)))
                .Concat(memberships.Select(role => System.Text.Json.JsonSerializer.Serialize(role))).ToArray();
        }

        public void Dispose() { scope.Dispose(); provider.Dispose(); }
    }

    public sealed class RecordingTokenProvider(
        IDataProtectionProvider protection,
        IOptions<DataProtectionTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
        : DataProtectorTokenProvider<ApplicationUser>(protection, options, logger)
    {
        public string? LastToken { get; private set; }
        public override async Task<string> GenerateAsync(string purpose, UserManager<ApplicationUser> manager, ApplicationUser user)
            => LastToken = await base.GenerateAsync(purpose, manager, user);
    }

    private sealed class RecordingLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Messages);
        public void Dispose() { }
        private sealed class RecordingLogger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => messages.Enqueue(formatter(state, exception) + (exception == null ? "" : "\n" + exception));
        }
    }
}
