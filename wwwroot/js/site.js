$(document).ready(function () {
    // Content is visible without JS. Reveal once, only when motion is welcome.
    var reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    document.querySelectorAll('[data-product-image]').forEach(function (image) {
        function showPlaceholder() {
            image.hidden = true;
            image.parentElement.querySelector('.product-image-placeholder').hidden = false;
        }
        image.addEventListener('error', showPlaceholder);
        if (image.complete && image.naturalWidth === 0) showPlaceholder();
    });
    // Native scrolling supports touch and keyboard without cloning cards or changing tab order.
    document.querySelectorAll('.product-row').forEach(function (row) {
        var controls = row.closest('.catalog-section').querySelector('.product-row-controls');
        var previous = controls.querySelector('[data-row-step="-1"]');
        var next = controls.querySelector('[data-row-step="1"]');
        var rtl = getComputedStyle(row).direction === 'rtl';
        function updateControls() {
            var max = row.scrollWidth - row.clientWidth;
            controls.hidden = max <= 1;
            var position = Math.abs(row.scrollLeft);
            // Keep controls focusable at the ends so keyboard focus survives scrolling.
            previous.setAttribute('aria-disabled', position <= 1 ? 'true' : 'false');
            next.setAttribute('aria-disabled', position >= max - 1 ? 'true' : 'false');
        }
        controls.querySelectorAll('button').forEach(function (button) {
            button.addEventListener('click', function () {
                if (button.getAttribute('aria-disabled') === 'true') return;
                row.scrollBy({ left: Number(button.dataset.rowStep) * (rtl ? -1 : 1) * row.clientWidth * .85,
                    behavior: reducedMotion.matches ? 'instant' : 'smooth' });
            });
        });
        row.addEventListener('scroll', updateControls, { passive: true });
        if ('ResizeObserver' in window) new ResizeObserver(updateControls).observe(row);
        else window.addEventListener('resize', updateControls);
        updateControls();
    });
    if ('IntersectionObserver' in window && !reducedMotion.matches) {
        var revealObserver = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (entry.isIntersecting) {
                    entry.target.classList.add('is-revealed');
                    revealObserver.unobserve(entry.target);
                }
            });
        }, { threshold: 0.08 });
        document.querySelectorAll('[data-reveal]').forEach(function (section) { revealObserver.observe(section); });
        reducedMotion.addEventListener('change', function (event) { if (event.matches) revealObserver.disconnect(); });
    }
    var homeProductCards = Array.from(document.querySelectorAll('.home-page .catalog-card'));
    if (homeProductCards.length && 'IntersectionObserver' in window && !reducedMotion.matches) {
        function finishProductReveal(card) {
            card.classList.remove('is-reveal-pending', 'is-revealed');
            card.style.removeProperty('--product-reveal-delay');
        }
        var productRevealObserver = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (!entry.isIntersecting) return;
                var card = entry.target;
                function handleRevealEnd(event) {
                    if (event.target !== card || event.propertyName !== 'opacity') return;
                    card.removeEventListener('transitionend', handleRevealEnd);
                    finishProductReveal(card);
                }
                card.addEventListener('transitionend', handleRevealEnd);
                card.classList.add('is-revealed');
                productRevealObserver.unobserve(card);
                window.setTimeout(function () {
                    card.removeEventListener('transitionend', handleRevealEnd);
                    finishProductReveal(card);
                }, 700);
            });
        }, { threshold: 0.12, rootMargin: '0px 0px -5% 0px' });

        homeProductCards.forEach(function (card) {
            var siblings = Array.from(card.parentElement.children);
            var position = Math.max(0, siblings.indexOf(card));
            card.style.setProperty('--product-reveal-delay', Math.min(position, 5) * 55 + 'ms');
            card.classList.add('is-reveal-pending');
            productRevealObserver.observe(card);
        });

        reducedMotion.addEventListener('change', function (event) {
            if (!event.matches) return;
            productRevealObserver.disconnect();
            homeProductCards.forEach(finishProductReveal);
        });
    }
    $(document).on('submit', 'form[data-confirm]', function (event) {
        if (!window.confirm($(this).data('confirm'))) {
            event.preventDefault();
        }
    });

    $(document).on('change', 'select[data-auto-submit]', function () {
        this.form.requestSubmit();
    });

    function formatCurrency(value) {
        return Number(value).toFixed(2) + ' ج.م';
    }

    function handleAjaxFailure(xhr) {
        if (xhr.status === 401) {
            window.location.href = xhr.getResponseHeader('Location') || '/Account/Login';
            return;
        }

        if (xhr.status === 403) {
            alert('غير مصرح بتنفيذ هذا الإجراء.');
            return;
        }

        alert('حدث خطأ في الاتصال');
    }
    // Setup Anti-Forgery token header for all AJAX POST requests
    var token = $('input[name="__RequestVerificationToken"]').val();
    if (token) {
        $.ajaxSetup({
            headers: {
                'RequestVerificationToken': token
            }
        });
    }

    // Favorites Toggle
    $(document).on('click', '.favorite-btn', function (e) {
        e.preventDefault();
        var btn = $(this);
        var productId = btn.data('id');

        if (!productId) {
            console.error("Product ID not found");
            return;
        }

        btn.prop('disabled', true);
        $.post('/Favorites/Toggle', { id: productId }, function (response) {
            if (response.success) {
                var matchingButtons = $('.favorite-btn').filter(function () { return $(this).data('id') === productId; });
                matchingButtons.attr('aria-pressed', response.isFavorite ? 'true' : 'false');
                $('.bi-heart').next('.badge').text(response.count);

                if (response.isFavorite) {
                    matchingButtons.addClass('text-danger').removeClass('text-muted');
                    matchingButtons.find('i').removeClass('bi-heart').addClass('bi-heart-fill');
                } else {
                    matchingButtons.removeClass('text-danger').addClass('text-muted');
                    matchingButtons.find('i').removeClass('bi-heart-fill').addClass('bi-heart');

                    if (window.location.pathname.toLowerCase().includes('favorites')) {
                        btn.closest('.col').fadeOut();
                    }
                }
            } else {
                if (response.message) {
                    alert(response.message);
                }
            }
        }).fail(function (xhr) {
            handleAjaxFailure(xhr);
        }).always(function () {
            btn.prop('disabled', false);
        });
    });

    // Add To Cart
    $(document).on('click', '.add-to-cart-btn', function (e) {
        var btn = $(this);
        var productId = btn.data('id');

        if (productId) {
            var icon = btn.find('i');
            var isNewBtn = icon.hasClass('bi-cart-plus');
            var originalIconClass = isNewBtn ? 'bi-cart-plus' : 'bi-plus-lg';

            btn.prop('disabled', true);

            $.post('/Cart/AddToCart', { id: productId }, function (response) {
                if (response.success) {
                    icon.removeClass(originalIconClass).addClass('bi-check-lg');
                    $('#cart-feedback').text('تمت إضافة المنتج إلى السلة. عدد المنتجات في السلة: ' + response.count);
                    $('.bi-cart3').next('.badge').text(response.count);
                    setTimeout(function () {
                        icon.removeClass('bi-check-lg').addClass(originalIconClass);
                    }, 1000);
                } else {
                    icon.removeClass('bi-check-lg').addClass(originalIconClass);
                    if (response.message) {
                        alert(response.message);
                    }
                    if (response.redirect) {
                        window.location.href = response.redirect;
                    }
                }
            }).fail(function (xhr) {
                icon.removeClass('bi-check-lg').addClass(originalIconClass);
                handleAjaxFailure(xhr);
            }).always(function () {
                btn.prop('disabled', false);
            });
        }
    });

    // Update Quantity
    $(document).on('click', '.btn-update-qty', function () {
        var btn = $(this);
        var row = btn.closest('.cart-item');
        var productId = row.data('id');
        var change = parseInt(btn.data('change'));
        var input = row.find('.qty-input');
        var currentQty = parseInt(input.val());
        var newQty = currentQty + change;

        if (newQty < 1) return;

        btn.prop('disabled', true);
        $.post('/Cart/UpdateQuantity', { id: productId, qty: newQty }, function (response) {
            if (response.success) {
                input.val(newQty);
                row.find('.item-total').text(formatCurrency(response.itemTotal));
                $('#cart-subtotal').text(formatCurrency(response.cartTotal));
                $('#cart-total').text(formatCurrency(response.finalTotal));
                $('#cart-count').text(response.count);
                $('.bi-cart3').next('.badge').text(response.count);
            } else if (response.message) {
                alert(response.message);
            }
        }).fail(function (xhr) {
            handleAjaxFailure(xhr);
        }).always(function () {
            btn.prop('disabled', false);
        });
    });

    // Remove from Cart
    $(document).on('click', '.btn-remove', function () {
        var row = $(this).closest('.cart-item');
        var productId = row.data('id');

        row.find('.btn-remove').prop('disabled', true);
        $.post('/Cart/RemoveFromCart', { id: productId }, function (response) {
            if (response.success) {
                row.fadeOut(function () {
                    $(this).remove();
                    if ($('.cart-item').length === 0) location.reload();
                });
                $('#cart-subtotal').text(formatCurrency(response.cartTotal));
                $('#cart-total').text(formatCurrency(response.finalTotal));
                $('.bi-cart3').next('.badge').text(response.count);
                $('#cart-count').text(response.count);
            }
        }).fail(function (xhr) {
            row.find('.btn-remove').prop('disabled', false);
            handleAjaxFailure(xhr);
        });
    });
});
