using EcommerceApp.Data;
using EcommerceApp.Extensions;
using EcommerceApp.Helpers;
using EcommerceApp.Models;
using EcommerceApp.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services
{
    public interface INotificationService
    {
        void AddOrderNotifications(Order order, string userId);
        void AddOrderStatusNotification(Order order);
        void AddPharmacyStatusNotification(PharmacyRequest request);
        Task<PagedResult<Notification>> GetAdminNotificationsPagedAsync(string adminUserId, int page = 1, int pageSize = 20);
        Task<PagedResult<Notification>> GetUserNotificationsPagedAsync(string userId, int page = 1, int pageSize = 20);
        Task<int> GetUnreadCountAsync(string? userId, bool isAdmin);
        Task<Notification?> FindAccessibleAsync(int id, string userId, bool isAdmin);
        Task MarkAsReadAsync(int notificationId, string? userId, bool isAdmin);
        Task MarkAllAsReadAsync(string userId, bool isAdmin, CancellationToken cancellationToken = default);
    }

    public class NotificationService : INotificationService
    {
        private readonly AppDbContext _context;

        public NotificationService(AppDbContext context)
        {
            _context = context;
        }

        public async Task MarkAllAsReadAsync(string userId, bool isAdmin, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(userId)) return;
            if (!isAdmin)
            {
                await _context.Notifications.Where(n => n.UserId == userId && !n.IsForAdmin && !n.IsRead)
                    .ExecuteUpdateAsync(update => update.SetProperty(n => n.IsRead, true), cancellationToken);
                return;
            }

            // One atomic, parameterized insert. Range locks protect the unique per-admin key
            // against another bulk or single-read request; shared notifications stay unchanged.
            var access = await AdminAccessAsync(userId);
            if (!access.Allowed) return;
            var orderOnly = access.OrderOnly;
            var readAt = DateTime.UtcNow;
            await _context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [NotificationReads] ([NotificationId], [UserId], [ReadAtUtc])
                SELECT n.[Id], {userId}, {readAt} FROM [Notifications] n
                WHERE n.[IsForAdmin] = 1 AND ({orderOnly} = 0 OR (n.[OrderId] IS NOT NULL AND n.[PharmacyRequestId] IS NULL)) AND NOT EXISTS (
                    SELECT 1 FROM [NotificationReads] r WITH (UPDLOCK, HOLDLOCK)
                    WHERE r.[NotificationId] = n.[Id] AND r.[UserId] = {userId})
                """, cancellationToken);
        }

        public void AddOrderNotifications(Order order, string userId)
        {
            _context.Notifications.AddRange(
                new Notification
                {
                    Title = $"طلب جديد #{order.Id}",
                    Message = $"{order.FullName} · الإجمالي {order.Total:N2} ج.م · تم استلام الطلب ويحتاج إلى متابعة.",
                    IsForAdmin = true,
                    Order = order,
                    CreatedAt = order.CreatedAt
                },
                new Notification
                {
                    Title = "تم استلام طلبك",
                    Message = "تم استلام طلبك وسيتم التواصل معك قريبًا.",
                    UserId = userId,
                    IsForAdmin = false,
                    Order = order,
                    CreatedAt = DateTime.UtcNow
                });
        }

        public void AddOrderStatusNotification(Order order)
        {
            if (string.IsNullOrWhiteSpace(order.UserId))
            {
                return;
            }

            _context.Notifications.Add(new Notification
            {
                Title = "تحديث حالة الطلب",
                Message = $"تم تحديث حالة الطلب #{order.Id} إلى: {order.Status.GetDisplayName()}",
                UserId = order.UserId,
                IsForAdmin = false,
                OrderId = order.Id,
                CreatedAt = DateTime.UtcNow
            });
        }

        public void AddPharmacyStatusNotification(PharmacyRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.UserId))
            {
                return;
            }

            _context.Notifications.Add(new Notification
            {
                Title = "تحديث حالة طلب الصيدلية",
                Message = $"تم تحديث حالة طلب الصيدلية #{request.Id} إلى: {request.Status.GetDisplayName()}",
                UserId = request.UserId,
                IsForAdmin = false,
                PharmacyRequestId = request.Id,
                CreatedAt = DateTime.UtcNow
            });
        }

        public async Task<PagedResult<Notification>> GetAdminNotificationsPagedAsync(
            string adminUserId,
            int page = 1,
            int pageSize = 20)
        {
            var result = await (await AdminInboxAsync(adminUserId))
                .AsNoTracking()
                .Include(notification => notification.Order)
                .OrderByDescending(notification => notification.CreatedAt)
                .ThenByDescending(notification => notification.Id)
                .ToPagedListAsync(page, pageSize, defaultPageSize: 20, maxPageSize: 100);

            await ApplyAdminReadStateAsync(result.Items, adminUserId);
            return result;
        }

        public async Task<PagedResult<Notification>> GetUserNotificationsPagedAsync(
            string userId,
            int page = 1,
            int pageSize = 20)
        {
            return await _context.Notifications
                .AsNoTracking()
                .Where(notification => notification.UserId == userId && !notification.IsForAdmin)
                .Include(notification => notification.Order)
                .OrderByDescending(notification => notification.CreatedAt)
                .ThenByDescending(notification => notification.Id)
                .ToPagedListAsync(page, pageSize, defaultPageSize: 20, maxPageSize: 100);
        }

        public async Task<int> GetUnreadCountAsync(string? userId, bool isAdmin)
        {
            if (string.IsNullOrWhiteSpace(userId))
            {
                return 0;
            }

            if (isAdmin)
            {
                return await (await AdminInboxAsync(userId)).CountAsync(notification =>
                    !notification.Reads.Any(read => read.UserId == userId));
            }

            return await _context.Notifications.CountAsync(notification =>
                notification.UserId == userId &&
                !notification.IsForAdmin &&
                !notification.IsRead);
        }

        public async Task MarkAsReadAsync(int notificationId, string? userId, bool isAdmin)
        {
            if (string.IsNullOrWhiteSpace(userId))
            {
                return;
            }

            var notification = await FindAccessibleAsync(notificationId, userId, isAdmin);

            if (notification == null)
            {
                return;
            }

            if (isAdmin && notification.IsForAdmin)
            {
                if (!await _context.NotificationReads.AnyAsync(read =>
                        read.NotificationId == notificationId && read.UserId == userId))
                {
                    _context.NotificationReads.Add(new NotificationRead
                    {
                        NotificationId = notificationId,
                        UserId = userId,
                        ReadAtUtc = DateTime.UtcNow
                    });

                    try
                    {
                        await _context.SaveChangesAsync();
                    }
                    catch (DbUpdateException)
                    {
                        var addedRead = _context.ChangeTracker.Entries<NotificationRead>()
                            .FirstOrDefault(entry => entry.State == EntityState.Added);
                        if (addedRead != null)
                        {
                            addedRead.State = EntityState.Detached;
                        }

                        var persisted = await _context.NotificationReads
                            .AsNoTracking()
                            .AnyAsync(read =>
                                read.NotificationId == notificationId &&
                                read.UserId == userId);
                        if (!persisted)
                        {
                            throw;
                        }
                    }
                }

                return;
            }

            if (!notification.IsForAdmin && notification.UserId == userId && !notification.IsRead)
            {
                notification.IsRead = true;
                await _context.SaveChangesAsync();
            }
        }

        private async Task<(bool Allowed, bool OrderOnly)> AdminAccessAsync(string userId)
        {
            var roles = await (from membership in _context.UserRoles
                               join role in _context.Roles on membership.RoleId equals role.Id
                               where membership.UserId == userId
                               select role.Name).ToListAsync();
            var administrator = roles.Contains(AppRoles.Admin) || roles.Contains(AppRoles.SuperAdmin) || roles.Contains(AppRoles.OperationsAdmin);
            return (administrator || roles.Contains(AppRoles.OrderOperations), !administrator);
        }

        private async Task<IQueryable<Notification>> AdminInboxAsync(string userId)
        {
            var access = await AdminAccessAsync(userId);
            return _context.Notifications.Where(n => access.Allowed && n.IsForAdmin &&
                (!access.OrderOnly || (n.OrderId != null && n.PharmacyRequestId == null)));
        }

        public async Task<Notification?> FindAccessibleAsync(int id, string userId, bool isAdmin)
        {
            var query = isAdmin ? await AdminInboxAsync(userId)
                : _context.Notifications.Where(n => !n.IsForAdmin && n.UserId == userId);
            return await query.SingleOrDefaultAsync(n => n.Id == id);
        }

        private async Task ApplyAdminReadStateAsync(
            IEnumerable<Notification> notifications,
            string adminUserId)
        {
            var materialized = notifications.ToList();
            var notificationIds = materialized.Select(notification => notification.Id).ToList();
            if (notificationIds.Count == 0)
            {
                return;
            }

            var readIds = await _context.NotificationReads
                .AsNoTracking()
                .Where(read => read.UserId == adminUserId && notificationIds.Contains(read.NotificationId))
                .Select(read => read.NotificationId)
                .ToListAsync();

            var readSet = readIds.ToHashSet();
            materialized.ForEach(notification => notification.IsRead = readSet.Contains(notification.Id));
        }
    }
}
