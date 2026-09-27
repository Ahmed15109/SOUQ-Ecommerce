using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Models;

// Short-lived receipt for retrying an uncertain SQL commit without applying an increment twice.
public sealed class CartMutation
{
    public Guid Id { get; set; }
    [MaxLength(64)] public string CustomerKey { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}
