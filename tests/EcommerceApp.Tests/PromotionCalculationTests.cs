using EcommerceApp.Services;

namespace EcommerceApp.Tests;

public class PromotionCalculationTests
{
    [Fact]
    public void Allocation_ConservesPiastersAndNeverExceedsLines()
    {
        decimal[] lines = [33.33m, 33.33m, 33.34m];
        Assert.Equal(new[] { 3.33m, 3.33m, 3.34m }, PromotionService.Allocate(lines, 10));
        for (var pennies = 0; pennies <= 10000; pennies += 7)
        {
            var discount = pennies / 100m;
            var result = PromotionService.Allocate(lines, discount);
            Assert.Equal(discount, result.Sum());
            for (var i = 0; i < lines.Length; i++) Assert.InRange(result[i], 0m, lines[i]);
        }
    }

    [Theory]
    [InlineData(" sale-10 ", "SALE-10")]
    [InlineData("HELLO_25", "HELLO_25")]
    public void Codes_NormalizeWithoutRecycling(string input, string expected) => Assert.Equal(expected, PromotionService.NormalizeCode(input));

    [Theory]
    [InlineData("<script>")]
    [InlineData("AB")]
    [InlineData("A B C")]
    public void Codes_RejectMalformedInput(string input) => Assert.Throws<CommerceRuleException>(() => PromotionService.NormalizeCode(input));

}
