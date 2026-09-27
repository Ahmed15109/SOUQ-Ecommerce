using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Options;

public sealed class OperationsAdminBootstrapSettings
{
    public const string SectionName = "OperationsAdminBootstrap";
    public List<OperationsAdminBootstrapAccount> Accounts { get; set; } = [];
}

public sealed class OperationsAdminBootstrapAccount
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string FullName { get; set; } = string.Empty;

    [Required]
    public string TemporaryPassword { get; set; } = string.Empty;
}
