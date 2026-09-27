(() => {
    const summary = document.querySelector('[data-order-summary-url]');
    if (!summary) return;
    let stopped = false;
    const refresh = async () => {
        if (stopped) return;
        if (!document.hidden) {
            try {
                const response = await fetch(summary.dataset.orderSummaryUrl, {
                    credentials: 'same-origin', cache: 'no-store', headers: { 'X-Requested-With': 'XMLHttpRequest' }
                });
                if (response.status === 401 || response.status === 403) { stopped = true; return; }
                if (!response.ok) throw new Error('refresh');
                const counts = await response.json();
                document.querySelectorAll('[data-status-count]').forEach(node => { node.textContent = counts[node.dataset.statusCount]; });
                document.querySelectorAll('[data-staff-unread]').forEach(node => { node.textContent = counts.unread; node.hidden = counts.unread === 0; });
                document.querySelectorAll('[data-staff-bell]').forEach(node => {
                    node.dataset.notificationCount = counts.unread;
                    node.setAttribute('aria-label', `الإشعارات: ${counts.unread} غير مقروءة`);
                });
                document.querySelectorAll('[data-pending-message]').forEach(node => { node.textContent = counts.pending > 0 ? 'بانتظار المراجعة والتأكيد' : 'لا توجد طلبات جديدة'; });
                document.querySelectorAll('[data-order-refresh-status]').forEach(node => { node.textContent = 'الأعداد محدثة. افتح الطلبات الجديدة للمراجعة.'; });
            } catch {
                document.querySelectorAll('[data-order-refresh-status]').forEach(node => { node.textContent = 'تعذر تحديث الأعداد. أعد تحميل الصفحة أو انتظر المحاولة التالية.'; });
            }
        }
        window.setTimeout(refresh, 30000);
    };
    window.setTimeout(refresh, 30000);
})();
