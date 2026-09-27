using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.ViewModels;

public sealed class AddressInput
{
    [Required, MaxLength(100)] public string City { get; set; } = "";
    [Required, MaxLength(100)] public string Area { get; set; } = "";
    [Required, MaxLength(200)] public string Street { get; set; } = "";
    [Required, MaxLength(50)] public string Building { get; set; } = "";
    [MaxLength(500)] public string? Notes { get; set; }
    public bool IsDefault { get; set; }
}
