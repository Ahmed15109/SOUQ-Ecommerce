using EcommerceApp.Models;
using EcommerceApp.Services;

namespace EcommerceApp.Tests;

public sealed class OrderLifecycleTransitionMatrixTests
{
    [Theory]
    [InlineData(OrderStatus.Pending, "Processing,Canceled")]
    [InlineData(OrderStatus.Processing, "Shipped,Canceled")]
    [InlineData(OrderStatus.Shipped, "Delivered,FailedDelivery")]
    [InlineData(OrderStatus.Delivered, "")]
    [InlineData(OrderStatus.Canceled, "")]
    [InlineData(OrderStatus.FailedDelivery, "")]
    public void AllowedNextStates_MatchFulfillmentRules(OrderStatus current, string expected)
    {
        var next = Enum.GetValues<OrderStatus>()
            .Where(status => status != current && OrderLifecycleService.CanTransition(current, status))
            .Select(status => status.ToString());
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), next);
        Assert.True(OrderLifecycleService.CanTransition(current, current)); // idempotent retry
    }

    [Fact]
    public void PaidOrder_CannotBeOfferedCancellation()
    {
        var order = new Order { Status = OrderStatus.Pending, PaidAtUtc = DateTime.UtcNow };
        Assert.False(OrderLifecycleService.CanRequestTransition(order, OrderStatus.Canceled));
        Assert.True(OrderLifecycleService.CanRequestTransition(order, OrderStatus.Processing));
    }
}
