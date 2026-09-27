using EcommerceApp.Options;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace EcommerceApp.Services;

public sealed class PublicUrlService(IOptions<ShopSettings> settings)
{
    public static bool ValidOrigin(string origin) => Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) && uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    public string AccountLink(string action, IDictionary<string, string?> values)
    {
        if (action is not ("ConfirmEmail" or "ResetPassword")) throw new ArgumentException("Unsupported account link.");
        return QueryHelpers.AddQueryString(settings.Value.PublicOrigin.TrimEnd('/') + "/Account/" + action, values);
    }
}
