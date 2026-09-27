using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

public sealed partial class CommerceHttpTests
{
    [Fact]
    public async Task AddressForm_AllowsBlankNotesButPreservesLengthAndOwnershipValidation()
    {
        await using var factory = new Factory(fixture.ConnectionString);
        var user = await UserAsync(factory);
        using var client = Client(factory);
        await LoginAsync(client, user);
        var page = await client.GetStringAsync("/Addresses/Create");
        var notes = Regex.Match(page, "<textarea[^>]*id=\"Notes\"[^>]*>").Value;
        Assert.NotEmpty(notes);
        Assert.DoesNotContain("data-val-required", notes);
        var input = new Dictionary<string, string>
        {
            ["City"] = "Cairo", ["Area"] = "Test", ["Street"] = "Test", ["Building"] = "1",
            ["Notes"] = new string('x', 501), ["UserId"] = "other-user", ["Id"] = "999"
        };
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/Addresses/Create", page, input)).StatusCode);
        input["Notes"] = "";
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, "/Addresses/Create", page, input)).StatusCode);
        await using var db = fixture.CreateContext();
        var address = await db.Addresses.SingleAsync(x => x.UserId == user.Id);
        Assert.Equal("", address.Notes);
        Assert.Equal("Cairo", address.City);
    }
}
