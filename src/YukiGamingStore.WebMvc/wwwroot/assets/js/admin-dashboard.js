/* ==========================================
   #region ADMIN DASHBOARD
   Dữ liệu ban đầu nhúng trong #dashboardData; sau đó gọi /admin/dashboard-data mỗi 30 giây
   (chỉ khi tab đang mở) để số liệu, biểu đồ và đơn mới tự cập nhật.
   Mọi chữ lấy từ dữ liệu (tên khách, tên sản phẩm...) chỉ gán bằng textContent để tránh XSS.
========================================== */
(function () {
    var dataEl = document.getElementById('dashboardData');
    if (!dataEl || !window.Chart) return;

    var REFRESH_MS = 30000;
    var STATUS_COLORS = {
        cho_xac_nhan: '#ffb703', dang_chuan_bi: '#00e5ff', dang_giao: '#7b61ff',
        da_giao: '#39ff14', da_huy: '#ff003c', da_hoan_tien: '#ff7ab6'
    };
    var STATUS_BADGES = {
        cho_xac_nhan: 'admin-badge--pending', dang_chuan_bi: 'admin-badge--prep', dang_giao: 'admin-badge--shipping',
        da_giao: 'admin-badge--done', da_huy: 'admin-badge--cancel', da_hoan_tien: 'admin-badge--cancel'
    };
    var RANGE_NOTES = { '7d': '7 ngày qua', '30d': '30 ngày qua', '90d': '90 ngày qua', '12m': '12 tháng qua' };

    var state = JSON.parse(dataEl.textContent);
    var range = state.range;
    var loading = false;

    // ===== Định dạng số =====
    function vnd(n) { return Math.round(n || 0).toLocaleString('vi-VN') + 'đ'; }
    function compactVnd(n) {
        var abs = Math.abs(n);
        if (abs >= 1e9) return (n / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + ' tỷ';
        if (abs >= 1e6) return (n / 1e6).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + ' tr';
        if (abs >= 1e3) return (n / 1e3).toLocaleString('vi-VN', { maximumFractionDigits: 0 }) + 'k';
        return n.toLocaleString('vi-VN') + 'đ';
    }
    function count(n) { return Math.round(n || 0).toLocaleString('vi-VN'); }
    function timeAgo(iso) {
        if (!iso) return '';
        var diff = (Date.now() - new Date(iso).getTime()) / 1000;
        if (diff < 60) return 'vừa xong';
        if (diff < 3600) return Math.floor(diff / 60) + ' phút trước';
        if (diff < 86400) return Math.floor(diff / 3600) + ' giờ trước';
        if (diff < 86400 * 30) return Math.floor(diff / 86400) + ' ngày trước';
        return new Date(iso).toLocaleDateString('vi-VN');
    }

    // Số đếm chạy từ giá trị cũ tới giá trị mới cho cảm giác "sống" khi dữ liệu đổi.
    function animateValue(el, to, format) {
        var from = parseFloat(el.dataset.current || '0');
        el.dataset.current = to;
        if (from === to || window.matchMedia('(prefers-reduced-motion: reduce)').matches) { el.textContent = format(to); return; }
        var start = null;
        function step(ts) {
            if (start === null) start = ts;
            var p = Math.min((ts - start) / 700, 1);
            var eased = 1 - Math.pow(1 - p, 3);
            el.textContent = format(from + (to - from) * eased);
            if (p < 1) requestAnimationFrame(step);
        }
        requestAnimationFrame(step);
    }

    // ===== KPI =====
    var KPI_FORMATS = { revenue: vnd, orders: count, averageOrder: vnd, newCustomers: count };
    function renderKpis(data) {
        Object.keys(KPI_FORMATS).forEach(function (key) {
            var card = document.querySelector('[data-kpi="' + key + '"]');
            if (!card) return;
            var kpi = data[key];
            animateValue(card.querySelector('[data-value]'), kpi.value, KPI_FORMATS[key]);
            var trend = card.querySelector('[data-trend]');
            var cls = 'dash-trend dash-trend--flat';
            var text;
            if (kpi.changePercent === null) {
                text = kpi.value > 0 ? 'Mới' : '—';
            } else {
                var pct = Math.abs(kpi.changePercent).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + '%';
                if (kpi.changePercent > 0) { text = '▲ ' + pct; cls = 'dash-trend dash-trend--up'; }
                else if (kpi.changePercent < 0) { text = '▼ ' + pct; cls = 'dash-trend dash-trend--down'; }
                else text = '0%';
            }
            trend.textContent = text;
            trend.className = cls;
            trend.title = 'So với kỳ trước: ' + KPI_FORMATS[key](kpi.previous);
        });
    }

    function renderTodo(todo) {
        Object.keys(todo).forEach(function (key) {
            var item = document.querySelector('[data-todo="' + key + '"]');
            if (!item) return;
            item.querySelector('.dash-todo__count').textContent = count(todo[key]);
            item.classList.toggle('is-alert', todo[key] > 0);
        });
    }

    // ===== Biểu đồ =====
    function themeColors() {
        var light = document.body.getAttribute('data-theme') === 'light';
        return {
            text: getComputedStyle(document.body).getPropertyValue('--text-muted').trim() || '#8b92a5',
            grid: light ? 'rgba(0,0,0,.08)' : 'rgba(255,255,255,.07)',
            center: light ? '#16181d' : '#ffffff'
        };
    }

    var colors = themeColors();
    var trendChart = new Chart(document.getElementById('trendChart'), {
        data: {
            labels: [],
            datasets: [
                {
                    type: 'line', label: 'Doanh thu (đơn đã giao)', data: [], yAxisID: 'yRevenue', order: 1,
                    borderColor: '#ff003c', backgroundColor: 'rgba(255,0,60,.12)', fill: true, tension: .35,
                    cubicInterpolationMode: 'monotone',
                    pointBackgroundColor: '#ff003c', pointRadius: 3, pointHoverRadius: 6, borderWidth: 2
                },
                {
                    type: 'bar', label: 'Số đơn đặt', data: [], yAxisID: 'yOrders', order: 2,
                    backgroundColor: 'rgba(0,229,255,.35)', hoverBackgroundColor: 'rgba(0,229,255,.6)',
                    borderRadius: 4, maxBarThickness: 28
                }
            ]
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            interaction: { mode: 'index', intersect: false },
            plugins: {
                legend: { labels: { color: colors.text, usePointStyle: true, boxWidth: 8 } },
                tooltip: {
                    callbacks: {
                        label: function (ctx) {
                            return ctx.dataset.yAxisID === 'yRevenue'
                                ? ' Doanh thu: ' + vnd(ctx.parsed.y)
                                : ' Số đơn: ' + ctx.parsed.y;
                        }
                    }
                }
            },
            scales: {
                x: { grid: { color: colors.grid }, ticks: { color: colors.text, maxRotation: 0, autoSkip: true, maxTicksLimit: 12 } },
                // Trục không bao giờ âm; khi chưa có doanh thu vẫn hiện thang 0 - 1 triệu thay vì -1 → 1.
                yRevenue: {
                    position: 'left', beginAtZero: true, suggestedMax: 1000000, grid: { color: colors.grid },
                    ticks: { color: colors.text, callback: function (v) { return compactVnd(v); } }
                },
                yOrders: {
                    position: 'right', beginAtZero: true, suggestedMax: 4, grid: { drawOnChartArea: false },
                    ticks: { color: colors.text, precision: 0 }
                }
            }
        }
    });

    // Ghi tổng số đơn vào giữa biểu đồ tròn.
    var centerText = {
        id: 'centerText',
        afterDraw: function (chart) {
            var meta = chart.getDatasetMeta(0);
            if (!meta.data.length) return;
            var total = chart.data.datasets[0].data.reduce(function (a, b) { return a + b; }, 0);
            var ctx = chart.ctx, x = meta.data[0].x, y = meta.data[0].y;
            ctx.save();
            ctx.textAlign = 'center';
            ctx.fillStyle = themeColors().center;
            ctx.font = '700 26px Rajdhani, sans-serif';
            ctx.fillText(count(total), x, y + 4);
            ctx.fillStyle = themeColors().text;
            ctx.font = '500 12px "Be Vietnam Pro", sans-serif';
            ctx.fillText('đơn hàng', x, y + 22);
            ctx.restore();
        }
    };

    var statusChart = new Chart(document.getElementById('statusChart'), {
        type: 'doughnut',
        data: { labels: [], datasets: [{ data: [], backgroundColor: [], borderWidth: 0, hoverOffset: 8 }] },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            cutout: '62%',
            plugins: {
                legend: { position: 'bottom', labels: { color: colors.text, usePointStyle: true, boxWidth: 8 } },
                tooltip: { callbacks: { label: function (ctx) { return ' ' + ctx.label + ': ' + ctx.parsed + ' đơn'; } } }
            },
            onClick: function (evt, elements) {
                if (!elements.length) return;
                var code = statusChart.$codes[elements[0].index];
                window.location.href = '/admin/don-hang?status=' + encodeURIComponent(code);
            },
            onHover: function (evt, elements) {
                evt.native.target.style.cursor = elements.length ? 'pointer' : 'default';
            }
        },
        plugins: [centerText]
    });

    function renderCharts(data) {
        trendChart.data.labels = data.chartLabels;
        trendChart.data.datasets[0].data = data.chartRevenue;
        trendChart.data.datasets[1].data = data.chartOrders;
        trendChart.data.datasets[0].pointRadius = data.chartLabels.length > 31 ? 0 : 3;
        trendChart.update();

        var hasData = data.chartOrders.some(function (n) { return n > 0; });
        document.getElementById('trendEmpty').hidden = hasData;
        document.getElementById('dashRangeNote').textContent = RANGE_NOTES[data.range] || '';

        var statuses = data.statuses.filter(function (s) { return s.count > 0; });
        statusChart.$codes = statuses.map(function (s) { return s.code; });
        statusChart.data.labels = statuses.map(function (s) { return s.label; });
        statusChart.data.datasets[0].data = statuses.map(function (s) { return s.count; });
        statusChart.data.datasets[0].backgroundColor = statuses.map(function (s) { return STATUS_COLORS[s.code] || '#888'; });
        statusChart.update();
    }

    // ===== Bảng đơn mới & top sản phẩm =====
    function el(tag, className, text) {
        var node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    }

    function renderOrders(orders, newIds) {
        var body = document.getElementById('recentOrders');
        body.textContent = '';
        if (!orders.length) {
            var row = el('tr'); var cell = el('td', 'dash-muted', 'Chưa có đơn hàng nào.'); cell.colSpan = 5;
            row.appendChild(cell); body.appendChild(row); return;
        }
        orders.forEach(function (o) {
            var row = el('tr', 'admin-table__row' + (newIds.indexOf(o.id) >= 0 ? ' is-new' : ''));
            var codeCell = el('td'); var link = el('a', 'admin-table__edit-link', o.code); link.href = '/admin/don-hang/' + o.id;
            codeCell.appendChild(link); row.appendChild(codeCell);
            row.appendChild(el('td', '', o.customer));
            var time = el('td', 'dash-muted', timeAgo(o.createdAt));
            if (o.createdAt) time.title = new Date(o.createdAt).toLocaleString('vi-VN');
            row.appendChild(time);
            row.appendChild(el('td', 'admin-table__price', vnd(o.total)));
            var statusCell = el('td'); statusCell.appendChild(el('span', 'admin-badge ' + (STATUS_BADGES[o.status] || ''), o.statusText));
            row.appendChild(statusCell);
            body.appendChild(row);
        });
    }

    function renderTopProducts(products) {
        var list = document.getElementById('topProducts');
        list.textContent = '';
        if (!products.length) {
            list.appendChild(el('li', 'dash-top__empty', 'Chưa bán được sản phẩm nào trong khoảng này.'));
            return;
        }
        var maxQty = Math.max.apply(null, products.map(function (p) { return p.quantity; }));
        products.forEach(function (p, i) {
            var item = el('li', 'dash-top__item');
            var link = el('a', 'dash-top__link'); link.href = '/admin/san-pham/' + p.id + '/sua';
            link.appendChild(el('span', 'dash-top__rank', String(i + 1)));
            var img = el('img', 'dash-top__img'); img.src = p.image; img.alt = '';
            img.onerror = function () { img.onerror = null; img.src = '/assets/images/library/logo.png'; };
            link.appendChild(img);
            var info = el('span', 'dash-top__info');
            info.appendChild(el('span', 'dash-top__name', p.name));
            var bar = el('span', 'dash-top__bar'); var fill = el('span', 'dash-top__fill');
            fill.style.width = Math.max(8, Math.round(p.quantity / maxQty * 100)) + '%';
            bar.appendChild(fill); info.appendChild(bar);
            link.appendChild(info);
            var meta = el('span', 'dash-top__meta');
            meta.appendChild(el('strong', '', p.quantity + ' cái'));
            meta.appendChild(el('small', '', compactVnd(p.revenue)));
            link.appendChild(meta);
            item.appendChild(link);
            list.appendChild(item);
        });
    }

    function renderTotals(data) {
        document.getElementById('dashTotals').textContent =
            'Từ trước tới nay: ' + vnd(data.totalRevenue) + ' doanh thu đã giao · ' +
            count(data.totalOrders) + ' đơn hàng · ' + count(data.productCount) + ' sản phẩm';
        document.getElementById('dashUpdated').textContent = new Date(data.generatedAt).toLocaleTimeString('vi-VN');
    }

    var toastTimer;
    function toast(message) {
        var box = document.getElementById('dashToast');
        box.textContent = '';
        box.appendChild(el('i', 'fa-solid fa-cart-shopping'));
        box.appendChild(document.createTextNode(' ' + message));
        box.hidden = false;
        box.classList.remove('is-show'); void box.offsetWidth; box.classList.add('is-show');
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { box.classList.remove('is-show'); box.hidden = true; }, 6000);
    }

    function render(data, previous) {
        var newIds = [];
        if (previous && data.latestOrderId > previous.latestOrderId) {
            newIds = data.recentOrders.filter(function (o) { return o.id > previous.latestOrderId; }).map(function (o) { return o.id; });
            toast(newIds.length > 1 ? 'Có ' + newIds.length + ' đơn hàng mới!' : 'Có đơn hàng mới: ' + (data.recentOrders[0] || {}).code);
        }
        renderKpis(data);
        renderTodo(data.todo);
        renderCharts(data);
        renderOrders(data.recentOrders, newIds);
        renderTopProducts(data.topProducts);
        renderTotals(data);
    }

    // ===== Tải lại dữ liệu =====
    var live = document.getElementById('dashLive');
    // Mốc thời gian admin đang chọn (có thể khác "range" = mốc của số liệu đang hiển thị khi đang tải dở).
    // Trước đây bấm đổi mốc đúng lúc đang tự làm mới thì nút đã đổi nhưng load() bỏ qua, số liệu vẫn là mốc cũ.
    var wanted = range;
    function load(nextRange) {
        wanted = nextRange;
        if (loading) return; // lượt tải đang chạy xong sẽ tự tải tiếp mốc "wanted" (xem finally)
        loading = true;
        live.classList.add('is-loading');
        fetch('/admin/dashboard-data?range=' + encodeURIComponent(nextRange), {
            headers: { 'Accept': 'application/json' }, credentials: 'same-origin'
        })
        .then(function (r) {
            // Hết phiên đăng nhập thì server chuyển hướng sang trang HTML đăng nhập.
            var type = r.headers.get('content-type') || '';
            if (!r.ok || type.indexOf('application/json') < 0) throw new Error(r.redirected ? 'session' : 'http');
            return r.json();
        })
        .then(function (data) {
            if (nextRange !== wanted) return; // admin đã chọn mốc khác trong lúc chờ: bỏ số liệu cũ, tải lại ở finally
            var previous = data.range === state.range ? state : null;
            state = data;
            range = data.range;
            render(data, previous);
            live.classList.remove('is-error');
            live.title = 'Số liệu tự làm mới mỗi 30 giây';
        })
        .catch(function (err) {
            live.classList.add('is-error');
            live.title = err.message === 'session' ? 'Phiên đăng nhập đã hết, hãy tải lại trang.' : 'Không tải được số liệu mới, sẽ thử lại.';
        })
        .finally(function () {
            loading = false;
            live.classList.remove('is-loading');
            // Chỉ tải tiếp khi admin đổi mốc trong lúc chờ (không tự thử lại liên tục khi lỗi mạng).
            if (wanted !== nextRange) load(wanted);
        });
    }

    document.querySelectorAll('.dash-range__btn').forEach(function (btn) {
        btn.addEventListener('click', function () {
            if (btn.dataset.range === wanted) return;
            document.querySelectorAll('.dash-range__btn').forEach(function (b) { b.classList.toggle('is-active', b === btn); });
            try { history.replaceState(null, '', '/admin?range=' + btn.dataset.range); } catch (e) {}
            load(btn.dataset.range);
        });
    });

    setInterval(function () { if (document.visibilityState === 'visible') load(wanted); }, REFRESH_MS);
    document.addEventListener('visibilitychange', function () { if (document.visibilityState === 'visible') load(wanted); });

    // Đổi chế độ sáng/tối của admin thì tô lại màu chữ/lưới của biểu đồ.
    new MutationObserver(function () {
        var c = themeColors();
        [trendChart, statusChart].forEach(function (chart) {
            chart.options.plugins.legend.labels.color = c.text;
            Object.keys(chart.options.scales || {}).forEach(function (k) {
                var s = chart.options.scales[k];
                if (s.ticks) s.ticks.color = c.text;
                if (s.grid && s.grid.drawOnChartArea !== false) s.grid.color = c.grid;
            });
            chart.update();
        });
    }).observe(document.body, { attributes: true, attributeFilter: ['data-theme'] });

    render(state, null);
})();
/* #endregion */
