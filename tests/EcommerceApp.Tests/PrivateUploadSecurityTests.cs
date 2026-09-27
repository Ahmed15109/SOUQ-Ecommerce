using EcommerceApp.Services;
using EcommerceApp.Options;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace EcommerceApp.Tests;

public sealed class PrivateUploadSecurityTests : IDisposable
{
    private readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "AlBarakaUploadTests_" + Guid.NewGuid().ToString("N")));
    private sealed class EnvironmentStub(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "UploadTests";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class Scanner(bool clean) : IFileSecurityScanner
    {
        public int Calls;
        public Task<(bool IsClean, string? ErrorMessage)> ScanAsync(string path, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult<(bool, string?)>((clean, clean ? null : "Rejected")); }
    }
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a7XcAAAAASUVORK5CYII=");
    private static FormFile File(byte[] bytes, string name) => new(new MemoryStream(bytes), 0, bytes.Length, "Document", name);
    private FileUploadService Store(Scanner scanner) => new(new EnvironmentStub(_root), scanner, NullLogger<FileUploadService>.Instance);

    [Fact]
    public async Task StudentEvidence_IsPrivateAndPurposeScoped_AndTraversalIsRejected()
    {
        var scanner = new Scanner(true); var files = Store(scanner); var students = (IStudentDocumentStore)files;
        Assert.False((await files.SaveImageAsync(File(Png,"card.png"), "students")).IsValid);
        var saved = await students.SaveAsync(File(Png, "../../original-name.png"));
        Assert.True(saved.IsValid); Assert.Equal(1, scanner.Calls);
        Assert.DoesNotContain("original-name", saved.FilePath!);
        Assert.True(students.TryRead(saved.FilePath, out var path, out var type));
        Assert.StartsWith(Path.Combine(_root,"SecureUploads","students"), path);
        Assert.Equal("image/png", type);
        Assert.False(students.TryRead("../" + saved.FilePath, out _, out _));
        Assert.False(students.TryRead("/uploads/students/" + saved.FilePath, out _, out _));
        Assert.True(students.Delete(saved.FilePath)); Assert.True(students.Delete(saved.FilePath));
        Assert.False(students.TryRead(saved.FilePath, out _, out _));
    }

    [Fact]
    public async Task InvalidTypesSignaturesSizeAndScannerRejection_LeaveNoStoredEvidence()
    {
        var scanner = new Scanner(false); var students = (IStudentDocumentStore)Store(scanner);
        Assert.False((await students.SaveAsync(File(Png,"card.svg"))).IsValid);
        Assert.False((await students.SaveAsync(File("<script>"u8.ToArray(),"card.jpg"))).IsValid);
        Assert.False((await students.SaveAsync(File("%PDF-1.7\n%%EOF"u8.ToArray(),"card.pdf"))).IsValid);
        Assert.False((await students.SaveAsync(File(new byte[5*1024*1024+1],"card.png"))).IsValid);
        Assert.False((await students.SaveAsync(File(Png,"card.png"))).IsValid);
        Assert.Equal(1, scanner.Calls);
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ProductImage_IsDecodedNormalizedToWebpAndStoredWithAnImmutableName()
    {
        var scanner = new Scanner(true);
        var environment = new EnvironmentStub(_root);
        var settings = Microsoft.Extensions.Options.Options.Create(new UploadSettings
        {
            ProductImageMaxWidth = 800,
            ProductImageMaxHeight = 800,
            ProductImageWebpQuality = 80
        });
        var files = new FileUploadService(environment, scanner, NullLogger<FileUploadService>.Instance, settings);
        await using var input = new MemoryStream();
        using (var sourceImage = new Image<Rgba32>(4, 3))
        {
            await sourceImage.SaveAsPngAsync(input);
        }

        var saved = await files.SaveImageAsync(File(input.ToArray(), "user-name.png"), "products");

        Assert.True(saved.IsValid, saved.ErrorMessage);
        Assert.EndsWith(".webp", saved.FilePath, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("user-name", saved.FilePath);
        var physicalPath = Path.Combine(environment.WebRootPath, saved.FilePath!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        using var image = await Image.LoadAsync(physicalPath);
        Assert.Equal(4, image.Width);
        Assert.Equal(3, image.Height);
        Assert.Equal(1, scanner.Calls);
        Assert.True(files.DeleteFile(saved.FilePath));
        Assert.Empty(Directory.EnumerateFiles(_root, "*.uploading", SearchOption.AllDirectories));
    }

    public void Dispose()
    {
        var expectedParent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!_root.StartsWith(expectedParent, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(_root).StartsWith("AlBarakaUploadTests_",StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe test cleanup.");
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
