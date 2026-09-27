using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcommerceApp.Data;
using EcommerceApp.Models;
using EcommerceApp.Options;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EcommerceApp.Services;

public sealed class StudentNumberProtector(IOptions<StudentSettings> settings, IDataProtectionProvider dataProtection)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("AlBaraka.StudentNumber.v1");

    public static string Normalize(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 100) throw new CommerceRuleException("رقم الطالب غير صحيح.");
        var result = new StringBuilder();
        foreach (var rune in input.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || rune.Value is '-' or '/' or '.') continue;
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber)
            {
                result.Append((char)('0' + (int)Rune.GetNumericValue(rune)));
                continue;
            }
            var upper = Rune.ToUpperInvariant(rune);
            if (upper.Value is >= 'A' and <= 'Z') { result.Append((char)upper.Value); continue; }
            throw new CommerceRuleException("استخدم حروفًا إنجليزية وأرقامًا فقط لرقم الطالب.");
        }
        if (result.Length is < 3 or > 64) throw new CommerceRuleException("طول رقم الطالب يجب أن يكون بين 3 و64 حرفًا أو رقمًا.");
        return result.ToString();
    }

    private byte[] Key()
    {
        byte[] key;
        try { key = Convert.FromBase64String(settings.Value.FingerprintKey); }
        catch (FormatException) { throw new InvalidOperationException("Students:FingerprintKey must be a persistent 32-byte base64 secret."); }
        if (key.Length != 32) throw new InvalidOperationException("Students:FingerprintKey must be a persistent 32-byte base64 secret.");
        return key;
    }

    public static bool ValidKey(string key)
    {
        try { return Convert.FromBase64String(key).Length == 32; }
        catch (FormatException) { return false; }
    }

    public string Fingerprint(string normalized) => Convert.ToHexString(HMACSHA256.HashData(Key(), Encoding.UTF8.GetBytes("student-id:v1:" + normalized)));
    public string Protect(string normalized) => _protector.Protect(normalized);
    public string Unprotect(string value) => _protector.Unprotect(value);

    public async Task VerifyKeyAsync(AppDbContext db, CancellationToken ct)
    {
        var digest = Convert.ToHexString(SHA256.HashData(Key()));
        var metadata = await db.StudentKeyMetadata.FromSqlRaw("SELECT * FROM [StudentKeyMetadata] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = 1").SingleOrDefaultAsync(ct);
        if (metadata == null) db.StudentKeyMetadata.Add(new StudentKeyMetadata { Id = 1, KeyDigest = digest });
        else if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(metadata.KeyDigest), Convert.FromHexString(digest)))
            throw new InvalidOperationException("Student fingerprint key does not match the database. Restore the original key; identity writes are blocked.");
    }
}
