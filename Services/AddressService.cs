using System.ComponentModel.DataAnnotations;
using EcommerceApp.Data;
using EcommerceApp.Models;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class AddressService(CommerceTransactionRunner transactions)
{
    private static async Task LockUser(AppDbContext db, string userId, CancellationToken ct)
    {
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {userId}").SingleOrDefaultAsync(ct);
        if (user == null || user.LockoutEnd > DateTimeOffset.UtcNow) throw new CommerceRuleException("الحساب غير متاح.");
    }

    public Task<int> CreateAsync(string userId, Address input, Guid key, CancellationToken ct = default) => transactions.ExecuteAsync(async db =>
    {
        await LockUser(db, userId, ct);
        var existing = await db.Addresses.SingleOrDefaultAsync(x => x.UserId == userId && x.CreationKey == key, ct);
        if (existing != null) return existing.Id;
        var errors = new List<ValidationResult>();
        if (key == Guid.Empty || !Validator.TryValidateObject(input, new ValidationContext(input), errors, true)) throw new CommerceRuleException("راجع بيانات العنوان.");
        var count = await db.Addresses.CountAsync(x => x.UserId == userId, ct);
        if (count >= 100) throw new CommerceRuleException("يمكن حفظ 100 عنوان بحد أقصى. احذف عنوانًا قديمًا قبل إضافة عنوان جديد.");
        var isDefault = input.IsDefault || count == 0;
        if (isDefault) await db.Addresses.Where(x => x.UserId == userId && x.IsDefault).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsDefault, false), ct);
        var address = new Address { UserId = userId, CreationKey = key, City = input.City.Trim(), Area = input.Area.Trim(), Street = input.Street.Trim(), Building = input.Building.Trim(), Notes = input.Notes?.Trim() ?? "", IsDefault = isDefault };
        db.Addresses.Add(address); await db.SaveChangesAsync(ct); return address.Id;
    }, ct);

    public Task<int> SetDefaultAsync(string userId, int id, CancellationToken ct = default) => transactions.ExecuteAsync(async db =>
    {
        await LockUser(db, userId, ct);
        var address = await db.Addresses.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct) ?? throw new CommerceRuleException("العنوان غير موجود.");
        await db.Addresses.Where(x => x.UserId == userId && x.IsDefault && x.Id != id).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsDefault, false), ct);
        address.IsDefault = true; return id;
    }, ct);

    public Task<int> DeleteAsync(string userId, int id, CancellationToken ct = default) => transactions.ExecuteAsync(async db =>
    {
        await LockUser(db, userId, ct);
        var address = await db.Addresses.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (address == null) return 0;
        db.Addresses.Remove(address); await db.SaveChangesAsync(ct);
        if (address.IsDefault)
        {
            var replacement = await db.Addresses.Where(x => x.UserId == userId).OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
            if (replacement != null) replacement.IsDefault = true;
        }
        return id;
    }, ct);
}
