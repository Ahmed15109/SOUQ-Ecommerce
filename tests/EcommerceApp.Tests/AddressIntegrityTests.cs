using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class AddressIntegrityTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task RetriedCreationAndConcurrentDefaults_KeepOneAddressPerRequestAndOneDefault()
    {
        var user = await fixture.AddUserAsync();
        var service = new AddressService(new CommerceTransactionRunner(fixture.Factory));
        var key = Guid.NewGuid();
        var input = new Address { City = "Cairo", Area = "Test", Street = "Test", Building = "1", IsDefault = true };
        var ids = await Task.WhenAll(service.CreateAsync(user.Id, input, key), service.CreateAsync(user.Id, input, key));
        Assert.Equal(ids[0], ids[1]);
        var second = await service.CreateAsync(user.Id, input, Guid.NewGuid());
        await Task.WhenAll(service.SetDefaultAsync(user.Id, ids[0]), service.SetDefaultAsync(user.Id, second));
        await using var db = fixture.CreateContext();
        Assert.Equal(2, await db.Addresses.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(1, await db.Addresses.CountAsync(x => x.UserId == user.Id && x.IsDefault));
        var stranger = await fixture.AddUserAsync();
        await Assert.ThrowsAsync<CommerceRuleException>(() => service.SetDefaultAsync(stranger.Id, second));
        await service.DeleteAsync(stranger.Id, second);
        Assert.True(await db.Addresses.AnyAsync(x => x.Id == second && x.UserId == user.Id));
    }
}
