using System.Security.Claims;
using System.Text.Json;
using EcommerceApp.Constants;
using EcommerceApp.Data;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services
{
    public class FavoritesService : IFavoritesService
    {
        private const string SessionKey = "Favorites";
        private readonly AppDbContext _context;
        private readonly CommerceTransactionRunner _transactions;

        public FavoritesService(AppDbContext context, CommerceTransactionRunner transactions)
        {
            _context = context;
            _transactions = transactions;
        }

        public async Task<List<int>> GetFavoriteProductIdsAsync(ClaimsPrincipal? user, ISession session)
        {
            var userId = GetAuthenticatedUserId(user);
            if (userId != null)
            {
                return await _context.UserFavorites
                    .AsNoTracking()
                    .Where(favorite => favorite.UserId == userId)
                    .Select(favorite => favorite.ProductId)
                    .ToListAsync();
            }

            return GetSessionFavorites(session);
        }

        public async Task<int> GetFavoriteCountAsync(ClaimsPrincipal? user, ISession session)
        {
            var userId = GetAuthenticatedUserId(user);
            return userId != null
                ? await _context.UserFavorites.CountAsync(favorite => favorite.UserId == userId)
                : GetSessionFavorites(session).Count;
        }

        public async Task<List<Product>> GetFavoriteProductsAsync(ClaimsPrincipal? user, ISession session)
        {
            var favoriteIds = await GetFavoriteProductIdsAsync(user, session);
            if (favoriteIds.Count == 0)
            {
                return [];
            }

            var favoriteProducts = await _context.Products
                .AsNoTracking()
                .Where(product => favoriteIds.Contains(product.Id))
                .OrderBy(product => product.Name)
                .ToListAsync();

            favoriteProducts.ForEach(product => product.IsFavorite = true);
            return favoriteProducts;
        }

        public async Task<(bool Success, string? Message, bool IsFavorite, int Count)> ToggleFavoriteAsync(
            int productId,
            ClaimsPrincipal? user,
            ISession session)
        {
            if (!await _context.Products.AnyAsync(product => product.Id == productId))
            {
                return (false, "المنتج غير موجود.", false, await GetFavoriteCountAsync(user, session));
            }

            var userId = GetAuthenticatedUserId(user);
            if (userId == null)
            {
                return ToggleSessionFavorite(productId, session);
            }

            var intendedState = !await _context.UserFavorites.AsNoTracking().AnyAsync(x => x.UserId == userId && x.ProductId == productId);
            return await _transactions.ExecuteAsync(async db =>
            {
                var account = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync();
                if (account == null || account.LockoutEnd > DateTimeOffset.UtcNow) return (false, "الحساب غير متاح.", false, 0);
                var existing = await db.UserFavorites.SingleOrDefaultAsync(x => x.UserId == userId && x.ProductId == productId);
                var count = await db.UserFavorites.CountAsync(x => x.UserId == userId);
                if (intendedState && existing == null)
                {
                    if (!await db.Products.AnyAsync(x => x.Id == productId)) return (false, "المنتج غير موجود.", false, count);
                    if (count >= CommerceLimits.MaxAuthenticatedFavorites) return (false, "تم بلوغ الحد الأقصى للمفضلة.", false, count);
                    db.UserFavorites.Add(new UserFavorite { UserId = userId, ProductId = productId, CreatedAtUtc = DateTime.UtcNow });
                    count++;
                }
                else if (!intendedState && existing != null) { db.UserFavorites.Remove(existing); count--; }
                return (true, (string?)null, intendedState, count);
            });
        }

        public async Task MergeSessionFavoritesAsync(string userId, ISession session)
        {
            if (string.IsNullOrWhiteSpace(userId)) return;
            var sessionFavorites = GetSessionFavorites(session);
            if (sessionFavorites.Count == 0) { session.Remove(SessionKey); return; }
            await _transactions.ExecuteAsync(async db =>
            {
                var account = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync();
                if (account == null || account.LockoutEnd > DateTimeOffset.UtcNow) return 0;
                var existingIds = await db.UserFavorites.Where(x => x.UserId == userId).Select(x => x.ProductId).ToListAsync();
                var candidateIds = sessionFavorites.Except(existingIds).Take(Math.Max(0, CommerceLimits.MaxAuthenticatedFavorites - existingIds.Count)).ToList();
                var validIds = await db.Products.Where(x => candidateIds.Contains(x.Id)).Select(x => x.Id).ToListAsync();
                foreach (var id in validIds) db.UserFavorites.Add(new UserFavorite { UserId = userId, ProductId = id, CreatedAtUtc = DateTime.UtcNow });
                return validIds.Count;
            });
            session.Remove(SessionKey);
        }
        private static string? GetAuthenticatedUserId(ClaimsPrincipal? user) =>
            user?.Identity?.IsAuthenticated == true
                ? user.FindFirstValue(ClaimTypes.NameIdentifier)
                : null;

        private static List<int> GetSessionFavorites(ISession session)
        {
            var sessionData = session.GetString(SessionKey);
            if (string.IsNullOrWhiteSpace(sessionData))
            {
                return [];
            }

            try
            {
                return (JsonSerializer.Deserialize<List<int>>(sessionData) ?? [])
                    .Distinct()
                    .Take(CommerceLimits.MaxAnonymousFavorites)
                    .ToList();
            }
            catch (JsonException)
            {
                session.Remove(SessionKey);
                return [];
            }
        }

        private static void SaveSessionFavorites(ISession session, List<int> favorites)
        {
            session.SetString(SessionKey, JsonSerializer.Serialize(favorites));
        }

        private static (bool Success, string? Message, bool IsFavorite, int Count) ToggleSessionFavorite(
            int productId,
            ISession session)
        {
            var favorites = GetSessionFavorites(session);
            if (favorites.Remove(productId))
            {
                SaveSessionFavorites(session, favorites);
                return (true, null, false, favorites.Count);
            }

            if (favorites.Count >= CommerceLimits.MaxAnonymousFavorites)
            {
                return (
                    false,
                    $"الحد الأقصى للمفضلة هو {CommerceLimits.MaxAnonymousFavorites}.",
                    false,
                    favorites.Count);
            }

            favorites.Add(productId);
            SaveSessionFavorites(session, favorites);
            return (true, null, true, favorites.Count);
        }
    }
}
