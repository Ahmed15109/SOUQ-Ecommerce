using System.Net;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using EcommerceApp.Data;
using EcommerceApp.Authorization;
using EcommerceApp.Models;
using EcommerceApp.Options;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Data.SqlClient;
using QuestPDF.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
ValidateProductionConfiguration(builder);

var protection = builder.Services.AddDataProtection();
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    var fullKeysPath = Path.GetFullPath(keysPath);
    var publicRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "wwwroot"));
    var relativeKeys = Path.GetRelativePath(publicRoot, fullKeysPath);
    if (relativeKeys == "." || (!relativeKeys.StartsWith(".." + Path.DirectorySeparatorChar) && relativeKeys != ".." && !Path.IsPathRooted(relativeKeys)))
        throw new InvalidOperationException("Data protection keys must be outside wwwroot.");
    protection.PersistKeysToFileSystem(new DirectoryInfo(fullKeysPath));
    var certificatePath = builder.Configuration["DataProtection:CertificatePath"];
    if (!string.IsNullOrWhiteSpace(certificatePath))
        protection.ProtectKeysWithCertificate(System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(certificatePath, builder.Configuration["DataProtection:CertificatePassword"]));
    else if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
    else if (builder.Environment.IsProduction()) throw new InvalidOperationException("Production requires a certificate to protect persisted data protection keys.");
}
else if (builder.Environment.IsProduction())
    throw new InvalidOperationException("Production requires DataProtection:KeysPath with persistent protected storage.");

QuestPDF.Settings.License = builder.Configuration["QuestPDF:License"]?.Trim() switch
{
    "Community" => LicenseType.Community,
    "Professional" => LicenseType.Professional,
    "Enterprise" => LicenseType.Enterprise,
    _ => throw new InvalidOperationException(
        "QuestPDF:License must explicitly be set to Community, Professional, or Enterprise.")
};

builder.Services
    .AddOptions<ShopSettings>()
    .BindConfiguration(ShopSettings.SectionName)
    .ValidateDataAnnotations()
    .Validate(settings => PublicUrlService.ValidOrigin(settings.PublicOrigin), "ShopSettings:PublicOrigin must be a trusted HTTPS origin without a path, query or credentials.")
    .ValidateOnStart();

builder.Services
    .AddOptions<EmailSettings>()
    .BindConfiguration(EmailSettings.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services
    .AddOptions<UploadSettings>()
    .BindConfiguration(UploadSettings.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        sqlOptions => sqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null)), ServiceLifetime.Scoped);

builder.Services.AddScoped<CommerceTransactionRunner>();
builder.Services.AddScoped<ProductWeightTierService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<PromotionService>();
builder.Services.AddScoped<OrderLifecycleService>();
builder.Services.AddScoped<RefundService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<CartMutationService>();
builder.Services.AddScoped<AddressService>();
builder.Services.AddScoped<CouponManagementService>();
builder.Services.AddScoped<CommerceReportService>();
builder.Services.AddScoped<AdminOrderQuery>();
builder.Services.AddScoped<PublicUrlService>();
builder.Services.AddOptions<StudentSettings>().BindConfiguration(StudentSettings.SectionName).ValidateDataAnnotations()
    .Validate(settings => !builder.Environment.IsProduction() || StudentNumberProtector.ValidKey(settings.FingerprintKey), "Production requires Students:FingerprintKey, a persistent 32-byte base64 secret.")
    .ValidateOnStart();
builder.Services.AddScoped<StudentNumberProtector>();
builder.Services.AddScoped<StudentVerificationService>();
builder.Services.AddScoped<AccountPrivacyService>();
builder.Services.AddScoped<AdminAccountService>();
builder.Services.AddScoped<OperationsAdminBootstrapper>();
builder.Services.AddScoped<IStudentDocumentStore, FileUploadService>();
builder.Services.AddHostedService<StudentRetentionWorker>();

builder.Services.AddScoped<PdfInvoiceService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IFileUploadService, FileUploadService>();
builder.Services.AddScoped<IFileSecurityScanner, ExternalFileSecurityScanner>();
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<IFavoritesService, FavoritesService>();
builder.Services.AddScoped<IProductPricingService, ProductPricingService>();
builder.Services.AddScoped<CatalogCacheService>();
builder.Services.AddScoped<IAccountEmailService, AccountEmailService>();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, AppClaimsPrincipalFactory>();
builder.Services.AddScoped<DatabaseHealthCheck>();
builder.Services.AddSingleton<IAuthorizationHandler, AppPermissionAuthorizationHandler>();

builder.Services.AddAuthorization(options =>
{
    foreach (var permission in AppPermissions.All)
        options.AddPolicy(permission, policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new AppPermissionRequirement(permission)));
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.User.RequireUniqueEmail = true;

    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;
    options.SignIn.RequireConfirmedEmail = builder.Configuration.GetValue<bool>("Authentication:RequireConfirmedEmail");
})
.AddEntityFrameworkStores<AppDbContext>()
.AddErrorDescriber<EcommerceApp.Helpers.ArabicIdentityErrorDescriber>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Events.OnValidatePrincipal = async context =>
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        if (context.Principal?.Identity?.IsAuthenticated != true) return;
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.GetUserAsync(context.Principal);
        if (user == null || await users.IsLockedOutAsync(user))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.Name = "__Host-Souq.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.Events.OnRedirectToLogin = context =>
    {
        if (string.Equals(
                context.Request.Headers["X-Requested-With"],
                "XMLHttpRequest",
                StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.Location = context.RedirectUri;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (string.Equals(
                context.Request.Headers["X-Requested-With"],
                "XMLHttpRequest",
                StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    foreach (var configuredProxy in builder.Configuration.GetSection("KnownProxies").Get<string[]>() ?? [])
    {
        if (!IPAddress.TryParse(configuredProxy, out var proxyAddress))
        {
            throw new InvalidOperationException(
                $"KnownProxies contains an invalid IP address: '{configuredProxy}'.");
        }

        options.KnownProxies.Add(proxyAddress);
    }
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (rejection, ct) =>
    {
        var response = rejection.HttpContext.Response;
        var seconds = rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
            ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
        response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        response.Headers.CacheControl = "no-store";
        response.ContentType = "text/html; charset=utf-8";
        await response.WriteAsync($"""
            <!doctype html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>يرجى الانتظار</title><link rel="stylesheet" href="/lib/bootstrap/dist/css/bootstrap.rtl.min.css"><link rel="stylesheet" href="/css/site.css"></head>
            <body><main class="container py-5"><h1>محاولات كثيرة خلال وقت قصير</h1><p role="alert">لحماية حسابك، انتظر {seconds} ثانية ثم حاول مرة أخرى. لم يتم تنفيذ هذه المحاولة.</p><a href="/Account/Login">العودة لتسجيل الدخول</a></main></body></html>
            """, ct);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetRateLimitPartitionKey(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 180,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("authentication", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetRateLimitPartitionKey(context) + ":" +
            context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()?.ActionName,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("confirmation-link", context =>
        RateLimitPartition.GetFixedWindowLimiter(GetRateLimitPartitionKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30, Window = TimeSpan.FromMinutes(15), QueueLimit = 0, AutoReplenishment = true
        }));

    options.AddPolicy("uploads", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetRateLimitPartitionKey(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "__Host-Souq.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.HeaderName = "X-CSRF-TOKEN";
});

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(180);
    options.IncludeSubDomains = true;
});

builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    options.ModelBinderProviders.Insert(0, new EcommerceApp.Helpers.DecimalModelBinderProvider());
    options.ModelMetadataDetailsProviders.Add(new EcommerceApp.Helpers.ArabicValidationMetadata());
    var messages = options.ModelBindingMessageProvider;
    messages.SetAttemptedValueIsInvalidAccessor((_, _) => "القيمة المدخلة غير صحيحة.");
    messages.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => "القيمة المدخلة غير صحيحة.");
    messages.SetUnknownValueIsInvalidAccessor(_ => "القيمة المدخلة غير صحيحة.");
    messages.SetNonPropertyUnknownValueIsInvalidAccessor(() => "القيمة المدخلة غير صحيحة.");
    messages.SetValueIsInvalidAccessor(_ => "القيمة المدخلة غير صحيحة.");
    messages.SetValueMustBeANumberAccessor(_ => "أدخل رقمًا صالحًا.");
    messages.SetNonPropertyValueMustBeANumberAccessor(() => "أدخل رقمًا صالحًا.");
    messages.SetValueMustNotBeNullAccessor(_ => "هذا الحقل مطلوب.");
    messages.SetMissingBindRequiredValueAccessor(_ => "هذا الحقل مطلوب.");
    messages.SetMissingKeyOrValueAccessor(() => "البيانات المطلوبة غير مكتملة.");
    messages.SetMissingRequestBodyRequiredValueAccessor(() => "بيانات الطلب مطلوبة.");
})
.AddViewLocalization()
.AddDataAnnotationsLocalization();

builder.Services.AddSingleton<Microsoft.AspNetCore.Mvc.DataAnnotations.IValidationAttributeAdapterProvider,
    EcommerceApp.Helpers.ArabicValidationAttributeAdapterProvider>();

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    var supportedCultures = new[] { "ar-EG", "ar" };
    options.SetDefaultCulture("ar-EG");
    options.AddSupportedCultures(supportedCultures);
    options.AddSupportedUICultures(supportedCultures);
});

var redisConnection = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = redisConnection;
        options.InstanceName = "SOUQ:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.Name = "__Host-Souq.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.IsEssential = true;
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

var app = builder.Build();

var uploadSettings = app.Services.GetRequiredService<IOptions<UploadSettings>>().Value;
var publicUploadRoot = UploadSettings.ResolvePublicRoot(app.Environment, uploadSettings);
var privateUploadRoot = UploadSettings.ResolvePrivateRoot(app.Environment, uploadSettings);
Directory.CreateDirectory(publicUploadRoot);
Directory.CreateDirectory(privateUploadRoot);

if (app.Environment.IsProduction() && string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Redis")))
{
    app.Logger.LogWarning(
        "Redis is not configured. Sessions and catalog caches are process-local; use one instance or configure sticky sessions until Redis is available.");
}

var fontPath = Path.Combine(app.Environment.ContentRootPath, "Assets", "Fonts", "Cairo-Regular.ttf");
if (!File.Exists(fontPath))
{
    throw new InvalidOperationException($"Required invoice font was not found at '{fontPath}'.");
}

using (var fontStream = File.OpenRead(fontPath))
{
    QuestPDF.Drawing.FontManager.RegisterFont(fontStream);
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/Error", "?statusCode={0}");

app.Use(async (context, next) =>
{
    var cspNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    context.Items["CspNonce"] = cspNonce;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Content-Security-Policy"] =
        $"default-src 'self'; img-src 'self' data:; style-src 'self'; " +
        $"style-src-elem 'self' 'nonce-{cspNonce}'; style-src-attr 'unsafe-inline'; " +
        $"font-src 'self'; script-src 'self' 'nonce-{cspNonce}'; object-src 'none'; " +
        "base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    await next();
});

app.UseHttpsRedirection();
app.UseResponseCompression();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/uploads/pharmacy") || context.Request.Path.StartsWithSegments("/uploads/students") || context.Request.Path.StartsWithSegments("/SecureUploads"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(publicUploadRoot),
    RequestPath = "/uploads",
    OnPrepareResponse = context =>
    {
        // Uploaded product names are content-unique GUIDs and are replaced, never overwritten.
        context.Context.Response.Headers.CacheControl = "public,max-age=31536000,immutable";
        context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(
        Path.Combine(app.Environment.ContentRootPath, "Assets", "Fonts")),
    RequestPath = "/fonts",
    OnPrepareResponse = context =>
        context.Context.Response.Headers.CacheControl = "public,max-age=604800"
});
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
        context.Context.Response.Headers.CacheControl = "public,max-age=604800"
});
app.UseRequestLocalization();
app.UseSession();
app.UseRouting();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    context.Response.OnStarting(static state =>
    {
        var response = (HttpResponse)state;
        response.Headers.CacheControl = "private,no-store";
        response.Headers.Pragma = "no-cache";
        return Task.CompletedTask;
    }, context.Response);

    await next();
});
app.Use(async (context, next) =>
{
    var mustChangePassword = context.User.HasClaim("souq:must_change_password", "true");
    var allowedAccountPath = context.Request.Path.StartsWithSegments("/Account/ChangePassword") ||
                             context.Request.Path.StartsWithSegments("/Account/Logout");
    if (mustChangePassword && !allowedAccountPath)
    {
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            context.Response.Redirect("/Account/ChangePassword");
        else
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Name == "database"
});

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

if (app.Configuration.GetValue<bool>("Operations:ResetSuperAdminPasswordOnly"))
{
    // One-off processes return before host startup, so run its options validation explicitly.
    app.Services.GetRequiredService<IStartupValidator>().Validate();
    using var scope = app.Services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    await SuperAdminPasswordReset.ResetAsync(userManager, app.Configuration, app.Logger);
    return;
}

var applyMigrationsOnStartup =
    app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedIdentityOnStartup =
    app.Configuration.GetValue<bool>("Database:SeedIdentityOnStartup");

if (applyMigrationsOnStartup || seedIdentityOnStartup)
{
    using var scope = app.Services.CreateScope();
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();

    try
    {
        if (applyMigrationsOnStartup)
        {
            var context = services.GetRequiredService<AppDbContext>();
            await context.Database.MigrateAsync();
        }

        if (seedIdentityOnStartup)
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            await IdentitySeeder.SeedAsync(
                userManager,
                roleManager,
                app.Configuration,
                logger);
        }
    }
    catch (Exception exception)
    {
        logger.LogCritical(
            exception,
            "Configured database migration or identity seed failed. Application startup has been stopped.");
        throw;
    }
}

if (app.Configuration.GetValue<bool>("Operations:SeedIdentityOnly"))
{
    using var scope = app.Services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    await IdentitySeeder.SeedAsync(userManager, roleManager, app.Configuration, app.Logger);
    app.Logger.LogInformation("Identity bootstrap completed; the one-off process will now exit.");
    return;
}

if (app.Configuration.GetValue<bool>("Operations:BootstrapOperationsAdmins"))
{
    using var scope = app.Services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    await IdentitySeeder.SeedAsync(userManager, roleManager, app.Configuration, app.Logger);
    await scope.ServiceProvider.GetRequiredService<OperationsAdminBootstrapper>()
        .BootstrapAsync(CancellationToken.None);
    app.Logger.LogInformation("OperationsAdmin bootstrap completed; the one-off process will now exit.");
    return;
}

app.Run();

static string GetRateLimitPartitionKey(HttpContext context)
{
    var userId = context.User.Identity?.IsAuthenticated == true
        ? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
        : null;
    if (!string.IsNullOrWhiteSpace(userId))
    {
        return $"user:{userId}";
    }

    var remoteAddress = context.Connection.RemoteIpAddress;
    if (remoteAddress != null)
    {
        if (remoteAddress.IsIPv4MappedToIPv6)
        {
            remoteAddress = remoteAddress.MapToIPv4();
        }

        return $"ip:{remoteAddress}";
    }

    return "anonymous:no-address";
}

static void ValidateProductionConfiguration(WebApplicationBuilder builder)
{
    if (!builder.Environment.IsProduction()) return;

    var errors = new List<string>();
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        errors.Add("ConnectionStrings:DefaultConnection is required.");
    }
    else
    {
        try
        {
            var sql = new SqlConnectionStringBuilder(connectionString);
            if (sql.DataSource.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrWhiteSpace(sql.AttachDBFilename) || sql.UserInstance)
            {
                errors.Add("ConnectionStrings:DefaultConnection must target a production SQL Server, not LocalDB or an attached file.");
            }
        }
        catch (ArgumentException)
        {
            errors.Add("ConnectionStrings:DefaultConnection is not a valid SQL Server connection string.");
        }
    }

    if (builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
        errors.Add("Database:ApplyMigrationsOnStartup must be false in Production; apply reviewed migrations as a deployment step.");
    if (builder.Configuration.GetValue<bool>("Database:SeedIdentityOnStartup"))
        errors.Add("Database:SeedIdentityOnStartup must be false in Production; run identity bootstrap as a controlled one-off step.");

    var allowedHosts = builder.Configuration["AllowedHosts"];
    var configuredHosts = allowedHosts?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    if (configuredHosts.Length == 0 || configuredHosts.Any(host => host == "*"))
        errors.Add("AllowedHosts must contain only the production host names.");
    if (configuredHosts.Any(host => host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                                    IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address)))
        errors.Add("AllowedHosts must not contain localhost or loopback addresses in Production.");

    var publicOrigin = builder.Configuration["ShopSettings:PublicOrigin"];
    if (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var publicOriginUri) ||
        publicOriginUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        IPAddress.TryParse(publicOriginUri.Host, out var publicOriginAddress) && IPAddress.IsLoopback(publicOriginAddress))
        errors.Add("ShopSettings:PublicOrigin must use the public production host, not localhost or a loopback address.");

    var publicUploadRoot = builder.Configuration["Uploads:PublicRootPath"];
    var privateUploadRoot = builder.Configuration["Uploads:PrivateRootPath"];
    var dataProtectionRoot = builder.Configuration["DataProtection:KeysPath"];
    if (string.IsNullOrWhiteSpace(publicUploadRoot) || !Path.IsPathRooted(publicUploadRoot))
        errors.Add("Uploads:PublicRootPath must be an absolute persistent-storage path in Production.");
    if (string.IsNullOrWhiteSpace(privateUploadRoot) || !Path.IsPathRooted(privateUploadRoot))
        errors.Add("Uploads:PrivateRootPath must be an absolute persistent-storage path in Production.");
    if (string.IsNullOrWhiteSpace(dataProtectionRoot) || !Path.IsPathRooted(dataProtectionRoot))
        errors.Add("DataProtection:KeysPath must be an absolute persistent-storage path in Production.");
    if (!string.IsNullOrWhiteSpace(publicUploadRoot) && Path.IsPathRooted(publicUploadRoot) &&
        !string.IsNullOrWhiteSpace(privateUploadRoot) && Path.IsPathRooted(privateUploadRoot))
    {
        var publicFullPath = Path.GetFullPath(publicUploadRoot);
        var privateFullPath = Path.GetFullPath(privateUploadRoot);
        var privateRelativeToPublic = Path.GetRelativePath(publicFullPath, privateFullPath);
        if (privateRelativeToPublic == "." ||
            (!privateRelativeToPublic.StartsWith(".." + Path.DirectorySeparatorChar) &&
             privateRelativeToPublic != ".." && !Path.IsPathRooted(privateRelativeToPublic)))
            errors.Add("Uploads:PrivateRootPath must not be inside the public upload root.");

        if (!string.IsNullOrWhiteSpace(dataProtectionRoot) && Path.IsPathRooted(dataProtectionRoot))
        {
            var keysFullPath = Path.GetFullPath(dataProtectionRoot);
            var keysRelativeToPublic = Path.GetRelativePath(publicFullPath, keysFullPath);
            if (keysRelativeToPublic == "." ||
                (!keysRelativeToPublic.StartsWith(".." + Path.DirectorySeparatorChar) &&
                 keysRelativeToPublic != ".." && !Path.IsPathRooted(keysRelativeToPublic)))
                errors.Add("DataProtection:KeysPath must not be inside the public upload root.");
        }
    }
    if (builder.Configuration.GetValue("Uploads:RequireMalwareScan", true))
    {
        var scannerCommand = builder.Configuration["Uploads:MalwareScannerCommand"];
        if (string.IsNullOrWhiteSpace(scannerCommand) || !Path.IsPathRooted(scannerCommand) || !File.Exists(scannerCommand))
            errors.Add("Uploads:MalwareScannerCommand must be an existing absolute executable path when upload malware scanning is enabled.");
    }

    if (builder.Configuration.GetValue<bool>("Authentication:RequireConfirmedEmail"))
    {
        var email = builder.Configuration.GetSection(EmailSettings.SectionName).Get<EmailSettings>();
        if (email?.IsConfigured != true)
            errors.Add("Email host and sender are required when confirmed email is enabled.");
    }

    if (errors.Count > 0)
        throw new InvalidOperationException(
            "Production configuration is invalid:" + Environment.NewLine + " - " +
            string.Join(Environment.NewLine + " - ", errors));
}

public partial class Program;
