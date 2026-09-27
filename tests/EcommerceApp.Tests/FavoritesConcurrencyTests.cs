using System.Security.Claims;
using EcommerceApp.Constants;
using EcommerceApp.Models;
using EcommerceApp.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Tests;

[Collection("SqlServer")]
public sealed class FavoritesConcurrencyTests(SqlServerFixture fixture)
{
    private sealed class Session : ISession
    {
        private readonly Dictionary<string, byte[]> _values = [];
        public bool IsAvailable => true;
        public string Id => "test-session";
        public IEnumerable<string> Keys => _values.Keys;
        public void Clear() => _values.Clear();
        public Task CommitAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Remove(string key) => _values.Remove(key);
        public void Set(string key, byte[] value) => _values[key] = value;
        public bool TryGetValue(string key, out byte[] value) => _values.TryGetValue(key, out value!);
    }

    [Fact]
    public async Task LastFavoriteSlot_HasOneConcurrentWinner_AndGuestMergeCannotExceedLimit()
    {
        var user = await fixture.AddUserAsync();
        await using var db = fixture.CreateContext();
        var products = Enumerable.Range(0, CommerceLimits.MaxAuthenticatedFavorites + 1).Select(i => new Product { Name = "Favorite " + i, CategoryId = 1, Price = 1 }).ToList();
        db.Products.AddRange(products); await db.SaveChangesAsync();
        db.UserFavorites.AddRange(products.Take(CommerceLimits.MaxAuthenticatedFavorites-1).Select(p => new UserFavorite { UserId = user.Id, ProductId = p.Id, CreatedAtUtc = DateTime.UtcNow }));
        await db.SaveChangesAsync();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id)], "test"));
        async Task<bool> Add(int productId)
        {
            await using var context = fixture.CreateContext();
            var service = new FavoritesService(context, new CommerceTransactionRunner(fixture.Factory));
            return (await service.ToggleFavoriteAsync(productId, principal, new Session())).Success;
        }
        var results = await Task.WhenAll(products.TakeLast(2).Select(p => Add(p.Id)));
        Assert.Single(results, x => x);
        var session = new Session();
        session.SetString("Favorites", System.Text.Json.JsonSerializer.Serialize(products.TakeLast(2).Select(p => p.Id)));
        await new FavoritesService(db, new CommerceTransactionRunner(fixture.Factory)).MergeSessionFavoritesAsync(user.Id, session);
        Assert.Equal(CommerceLimits.MaxAuthenticatedFavorites, await db.UserFavorites.CountAsync(x => x.UserId == user.Id));
        Assert.False(session.TryGetValue("Favorites", out _));
    }
}
