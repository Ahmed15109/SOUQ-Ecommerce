using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Options;

public sealed class StudentSettings
{
    public const string SectionName = "Students";
    // Secret configuration only, never committed. Exactly 32 random bytes, base64 encoded.
    public string FingerprintKey { get; set; } = "";
    [Range(1, 3650)] public int EvidenceRetentionDays { get; set; } = 30;
}
