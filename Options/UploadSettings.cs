using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Options;

public sealed class UploadSettings
{
    public const string SectionName = "Uploads";

    public bool RequireMalwareScan { get; set; } = true;
    public string MalwareScannerCommand { get; set; } = string.Empty;
    public string[] MalwareScannerArguments { get; set; } = ["{file}"];

    // Production should point both roots at persistent storage that survives a deployment.
    public string PublicRootPath { get; set; } = string.Empty;
    public string PrivateRootPath { get; set; } = string.Empty;

    [Range(320, 4096)]
    public int ProductImageMaxWidth { get; set; } = 1600;

    [Range(320, 4096)]
    public int ProductImageMaxHeight { get; set; } = 1600;

    [Range(40, 100)]
    public int ProductImageWebpQuality { get; set; } = 82;

    public static string ResolvePublicRoot(IWebHostEnvironment environment, UploadSettings settings) =>
        ResolveRoot(settings.PublicRootPath, Path.Combine(environment.WebRootPath, "uploads"), environment.ContentRootPath);

    public static string ResolvePrivateRoot(IWebHostEnvironment environment, UploadSettings settings) =>
        ResolveRoot(settings.PrivateRootPath, Path.Combine(environment.ContentRootPath, "SecureUploads"), environment.ContentRootPath);

    private static string ResolveRoot(string configuredPath, string fallback, string contentRoot) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(configuredPath)
            ? fallback
            : Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(contentRoot, configuredPath));
}
