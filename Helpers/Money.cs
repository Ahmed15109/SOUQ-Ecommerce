namespace EcommerceApp.Helpers;

public static class Money
{
    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
    public static bool HasSupportedPrecision(decimal amount) => Round(amount) == amount;
}
