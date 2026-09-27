using System.Diagnostics;
using EcommerceApp.Options;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace EcommerceApp.Services
{
    public interface IStudentDocumentStore
    {
        Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SaveAsync(IFormFile? file, CancellationToken ct = default);
        bool TryRead(string? key, out string path, out string contentType);
        bool Delete(string? key);
    }
    public interface IFileUploadService
    {
        Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SaveImageAsync(
            IFormFile? file,
            string subFolder,
            CancellationToken cancellationToken = default);

        Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SavePharmacyAttachmentAsync(
            IFormFile? file,
            CancellationToken cancellationToken = default);

        bool TryGetPharmacyAttachment(
            string? storedName,
            out string fullPath,
            out string contentType,
            out bool downloadAsAttachment);

        bool DeleteFile(string? relativeUrl);
    }

    public interface IFileSecurityScanner
    {
        Task<(bool IsClean, string? ErrorMessage)> ScanAsync(
            string filePath,
            CancellationToken cancellationToken = default);
    }

    public class ExternalFileSecurityScanner : IFileSecurityScanner
    {
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<ExternalFileSecurityScanner> _logger;

        public ExternalFileSecurityScanner(
            IConfiguration configuration,
            IWebHostEnvironment environment,
            ILogger<ExternalFileSecurityScanner> logger)
        {
            _configuration = configuration;
            _environment = environment;
            _logger = logger;
        }

        public async Task<(bool IsClean, string? ErrorMessage)> ScanAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            if (!_configuration.GetValue("Uploads:RequireMalwareScan", true))
            {
                return (true, null);
            }

            var command = _configuration["Uploads:MalwareScannerCommand"];
            if (string.IsNullOrWhiteSpace(command) || !File.Exists(command))
            {
                if (_environment.IsDevelopment())
                {
                    _logger.LogWarning("Malware scanning is unavailable in development; upload scan was skipped.");
                    return (true, null);
                }

                return (false, "تعذر فحص الملف أمنيًا. حاول مرة أخرى لاحقًا.");
            }

            var configuredArguments =
                _configuration.GetSection("Uploads:MalwareScannerArguments").Get<string[]>() ?? ["{file}"];

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = command,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                }
            };

            foreach (var argument in configuredArguments)
            {
                process.StartInfo.ArgumentList.Add(argument.Replace("{file}", filePath, StringComparison.Ordinal));
            }

            try
            {
                process.Start();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                var standardOutput = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var standardError = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(standardOutput, standardError);

                if (process.ExitCode == 0)
                {
                    return (true, null);
                }

                _logger.LogWarning(
                    "Malware scanner rejected an upload with exit code {ExitCode}.",
                    process.ExitCode);
                return (false, "تم رفض الملف بعد الفحص الأمني.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "Malware scanner execution failed.");
                return (false, "تعذر فحص الملف أمنيًا. حاول مرة أخرى لاحقًا.");
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                return (false, "انتهت مهلة فحص الملف.");
            }
        }
    }

    public class FileUploadService : IFileUploadService, IStudentDocumentStore
    {
        private const long MaxFileSize = 5 * 1024 * 1024;
        private readonly IFileSecurityScanner _scanner;
        private readonly ILogger<FileUploadService> _logger;
        private readonly UploadSettings _settings;
        private readonly string _publicRoot;
        private readonly string _privateRoot;

        private static readonly HashSet<string> AllowedPublicFolders =
            new(StringComparer.OrdinalIgnoreCase) { "products" };

        private static readonly Dictionary<string, byte[]> AllowedImageTypes =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [".jpg"] = [0xFF, 0xD8, 0xFF],
                [".jpeg"] = [0xFF, 0xD8, 0xFF],
                [".png"] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
                [".webp"] = [0x52, 0x49, 0x46, 0x46]
            };

        private static readonly IReadOnlyDictionary<string, byte[]> AllowedPharmacyTypes =
            new Dictionary<string, byte[]>(AllowedImageTypes, StringComparer.OrdinalIgnoreCase)
            {
                [".pdf"] = [0x25, 0x50, 0x44, 0x46]
            };

        public FileUploadService(
            IWebHostEnvironment environment,
            IFileSecurityScanner scanner,
            ILogger<FileUploadService> logger,
            IOptions<UploadSettings>? settings = null)
        {
            _scanner = scanner;
            _logger = logger;
            _settings = settings?.Value ?? new UploadSettings();
            _publicRoot = UploadSettings.ResolvePublicRoot(environment, _settings);
            _privateRoot = UploadSettings.ResolvePrivateRoot(environment, _settings);
        }

        public Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SaveImageAsync(
            IFormFile? file,
            string subFolder,
            CancellationToken cancellationToken = default)
        {
            if (!AllowedPublicFolders.Contains(subFolder))
            {
                return Task.FromResult<(bool, string?, string?)>(
                    (false, null, "مسار رفع الملف غير مسموح."));
            }

            return SaveProductImageAsync(file, subFolder, cancellationToken);
        }

        public Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SavePharmacyAttachmentAsync(
            IFormFile? file,
            CancellationToken cancellationToken = default) =>
            ValidateAndSaveFileAsync(
                file,
                "pharmacy",
                AllowedPharmacyTypes,
                isSecure: true,
                cancellationToken);

        Task<(bool IsValid, string? FilePath, string? ErrorMessage)> IStudentDocumentStore.SaveAsync(IFormFile? file, CancellationToken ct) =>
            ValidateAndSaveFileAsync(file, "students", AllowedImageTypes, true, ct);

        private string? StudentPath(string? key)
        {
            if (string.IsNullOrWhiteSpace(key) || !System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-f0-9]{32}\\.(jpg|jpeg|png|webp)$")) return null;
            var root = Path.GetFullPath(Path.Combine(_privateRoot, "students"));
            var path = Path.GetFullPath(Path.Combine(root, key));
            return IsWithinRoot(root, path) ? path : null;
        }

        bool IStudentDocumentStore.TryRead(string? key, out string path, out string contentType)
        {
            path = StudentPath(key) ?? "";
            contentType = Path.GetExtension(path) switch { ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", _ => "application/octet-stream" };
            return path.Length != 0 && File.Exists(path);
        }

        bool IStudentDocumentStore.Delete(string? key)
        {
            var path = StudentPath(key);
            if (path == null) return false;
            try { File.Delete(path); return true; } // absent file is an idempotent success
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public bool TryGetPharmacyAttachment(
            string? storedName,
            out string fullPath,
            out string contentType,
            out bool downloadAsAttachment)
        {
            fullPath = string.Empty;
            contentType = "application/octet-stream";
            downloadAsAttachment = true;

            if (string.IsNullOrWhiteSpace(storedName))
            {
                return false;
            }

            if (storedName.StartsWith("/uploads/pharmacy/", StringComparison.OrdinalIgnoreCase))
            {
                storedName = Path.GetFileName(storedName);
            }

            if (Path.GetFileName(storedName) != storedName)
            {
                return false;
            }

            var root = Path.GetFullPath(Path.Combine(_privateRoot, "pharmacy"));
            var candidate = Path.GetFullPath(Path.Combine(root, storedName));
            if (!IsWithinRoot(root, candidate) || !File.Exists(candidate))
            {
                return false;
            }

            var extension = Path.GetExtension(candidate).ToLowerInvariant();
            contentType = extension switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".pdf" => "application/pdf",
                _ => "application/octet-stream"
            };

            downloadAsAttachment = extension == ".pdf";
            fullPath = candidate;
            return true;
        }

        public bool DeleteFile(string? relativeUrl)
        {
            if (string.IsNullOrWhiteSpace(relativeUrl))
            {
                return false;
            }

            try
            {
                string root;
                string candidate;

                if (relativeUrl.StartsWith("/uploads/products/", StringComparison.OrdinalIgnoreCase))
                {
                    root = Path.GetFullPath(Path.Combine(_publicRoot, "products"));
                    candidate = Path.GetFullPath(Path.Combine(root, Path.GetFileName(relativeUrl)));
                }
                else if (Path.GetFileName(relativeUrl) == relativeUrl)
                {
                    root = Path.GetFullPath(Path.Combine(_privateRoot, "pharmacy"));
                    candidate = Path.GetFullPath(Path.Combine(root, relativeUrl));
                }
                else
                {
                    return false;
                }

                if (!IsWithinRoot(root, candidate) || !File.Exists(candidate))
                {
                    return false;
                }

                File.Delete(candidate);
                return true;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Uploaded file {RelativeUrl} could not be deleted.", relativeUrl);
                return false;
            }
        }

        private async Task<(bool IsValid, string? FilePath, string? ErrorMessage)> SaveProductImageAsync(
            IFormFile? file,
            string subFolder,
            CancellationToken cancellationToken)
        {
            if (file == null || file.Length == 0)
                return (false, null, "الملف غير موجود أو فارغ.");
            if (file.Length > MaxFileSize)
                return (false, null, "حجم الملف يتجاوز 5 ميجابايت.");

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedImageTypes.TryGetValue(extension, out var signature))
                return (false, null, "نوع الملف غير مدعوم.");

            await using (var source = file.OpenReadStream())
            {
                var header = new byte[12];
                var bytesRead = await source.ReadAsync(header, cancellationToken);
                if (bytesRead < signature.Length || !signature.SequenceEqual(header.Take(signature.Length)))
                    return (false, null, "محتوى الملف لا يطابق امتداده.");
                if (extension == ".webp" &&
                    (bytesRead < 12 || !header.AsSpan(8, 4).SequenceEqual("WEBP"u8)))
                    return (false, null, "ملف WebP غير صالح.");
            }

            var targetFolder = Path.GetFullPath(Path.Combine(_publicRoot, subFolder));
            if (!IsWithinRoot(_publicRoot, targetFolder))
                return (false, null, "مسار حفظ الملف غير آمن.");

            Directory.CreateDirectory(targetFolder);
            var fileStem = Guid.NewGuid().ToString("N");
            var sourcePath = Path.Combine(targetFolder, fileStem + ".source.uploading");
            var processedPath = Path.Combine(targetFolder, fileStem + ".webp.uploading");
            var finalPath = Path.Combine(targetFolder, fileStem + ".webp");

            try
            {
                await using (var destination = new FileStream(
                                 sourcePath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                 81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await file.CopyToAsync(destination, cancellationToken);
                }

                var scan = await _scanner.ScanAsync(sourcePath, cancellationToken);
                if (!scan.IsClean) return (false, null, scan.ErrorMessage);

                var info = await Image.IdentifyAsync(sourcePath, cancellationToken);
                if (info == null || info.Width <= 0 || info.Height <= 0 ||
                    (long)info.Width * info.Height > 40_000_000)
                    return (false, null, "أبعاد الصورة غير صالحة أو كبيرة جدًا.");

                using var image = await Image.LoadAsync(sourcePath, cancellationToken);
                if (image.Frames.Count != 1)
                    return (false, null, "الصور المتحركة غير مدعومة.");

                image.Mutate(context =>
                {
                    context.AutoOrient();
                    if (image.Width > _settings.ProductImageMaxWidth || image.Height > _settings.ProductImageMaxHeight)
                    {
                        context.Resize(new ResizeOptions
                        {
                            Mode = ResizeMode.Max,
                            Size = new Size(_settings.ProductImageMaxWidth, _settings.ProductImageMaxHeight),
                            Sampler = KnownResamplers.Lanczos3
                        });
                    }
                });
                image.Metadata.ExifProfile = null;
                image.Metadata.IccProfile = null;
                image.Metadata.XmpProfile = null;

                await image.SaveAsWebpAsync(
                    processedPath,
                    new WebpEncoder { Quality = _settings.ProductImageWebpQuality },
                    cancellationToken);
                File.Move(processedPath, finalPath);
                return (true, $"/uploads/{subFolder}/{Path.GetFileName(finalPath)}", null);
            }
            catch (UnknownImageFormatException)
            {
                return (false, null, "تعذر قراءة الصورة أو أن محتواها غير صالح.");
            }
            catch (InvalidImageContentException)
            {
                return (false, null, "تعذر قراءة الصورة أو أن محتواها غير صالح.");
            }
            finally
            {
                DeleteTemporaryFile(sourcePath);
                DeleteTemporaryFile(processedPath);
            }
        }

        private async Task<(bool IsValid, string? FilePath, string? ErrorMessage)> ValidateAndSaveFileAsync(
            IFormFile? file,
            string subFolder,
            IReadOnlyDictionary<string, byte[]> allowedTypes,
            bool isSecure,
            CancellationToken cancellationToken)
        {
            if (file == null || file.Length == 0)
            {
                return (false, null, "الملف غير موجود أو فارغ.");
            }

            if (file.Length > MaxFileSize)
            {
                return (false, null, "حجم الملف يتجاوز 5 ميجابايت.");
            }

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedTypes.TryGetValue(extension, out var signature))
            {
                return (false, null, "نوع الملف غير مدعوم.");
            }

            await using (var source = file.OpenReadStream())
            {
                var header = new byte[12];
                var bytesRead = await source.ReadAsync(header, cancellationToken);
                if (bytesRead < signature.Length ||
                    !signature.SequenceEqual(header.Take(signature.Length)))
                {
                    return (false, null, "محتوى الملف لا يطابق امتداده.");
                }

                if (extension == ".webp" &&
                    (bytesRead < 12 || !header.AsSpan(8, 4).SequenceEqual("WEBP"u8)))
                {
                    return (false, null, "ملف WebP غير صالح.");
                }
            }

            var root = isSecure ? _privateRoot : _publicRoot;
            var targetFolder = Path.GetFullPath(Path.Combine(root, subFolder));
            if (!IsWithinRoot(root, targetFolder))
            {
                return (false, null, "مسار حفظ الملف غير آمن.");
            }

            Directory.CreateDirectory(targetFolder);
            var safeFileName = $"{Guid.NewGuid():N}{extension}";
            var finalPath = Path.Combine(targetFolder, safeFileName);
            var quarantinePath = finalPath + ".uploading";

            try
            {
                await using (var destination = new FileStream(
                                 quarantinePath,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 81920,
                                 FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await file.CopyToAsync(destination, cancellationToken);
                }

                if (extension == ".pdf" && !await HasPdfTrailerAsync(quarantinePath, cancellationToken))
                {
                    return (false, null, "ملف PDF غير مكتمل أو غير صالح.");
                }

                var scan = await _scanner.ScanAsync(quarantinePath, cancellationToken);
                if (!scan.IsClean)
                {
                    return (false, null, scan.ErrorMessage);
                }

                File.Move(quarantinePath, finalPath);
                return (
                    true,
                    isSecure ? safeFileName : $"/uploads/{subFolder}/{safeFileName}",
                    null);
            }
            finally
            {
                if (File.Exists(quarantinePath))
                {
                    try
                    {
                        File.Delete(quarantinePath);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(
                            exception,
                            "Temporary upload file {QuarantinePath} could not be removed.",
                            quarantinePath);
                    }
                }
            }
        }

        private static bool IsWithinRoot(string root, string candidate)
        {
            var relative = Path.GetRelativePath(root, candidate);
            return relative != ".." &&
                   !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                   !Path.IsPathRooted(relative);
        }

        private void DeleteTemporaryFile(string path)
        {
            if (!File.Exists(path)) return;
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception, "Temporary upload file could not be removed.");
            }
        }

        private static async Task<bool> HasPdfTrailerAsync(string path, CancellationToken cancellationToken)
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var tailLength = (int)Math.Min(2048, stream.Length);
            stream.Seek(-tailLength, SeekOrigin.End);
            var tail = new byte[tailLength];
            await stream.ReadExactlyAsync(tail, cancellationToken);
            return System.Text.Encoding.ASCII.GetString(tail).Contains("%%EOF", StringComparison.Ordinal);
        }
    }
}
