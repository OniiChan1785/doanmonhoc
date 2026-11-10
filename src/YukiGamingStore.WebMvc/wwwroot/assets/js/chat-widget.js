/* ==========================================
   #region CHATBOT TƯ VẤN MUA HÀNG
   Widget góc dưới phải: gọi POST /chat/ask, hiển thị lời tư vấn + thẻ sản phẩm.
   Lịch sử chat lưu sessionStorage — mất khi đóng tab, giữ tối đa 30 tin gần nhất.
========================================== */
(function () {
    var HISTORY_KEY = 'yuki_chat_history';
    var MAX_HISTORY = 30;
    var MAX_CONTEXT = 8;
    var GREETING = 'Xin chào! Tôi là Yuki AI 🎮 Bạn cần tư vấn gear gaming gì?';
    var FALLBACK_IMAGE = '/assets/images/library/logo.png';

    var root = document.getElementById('chatWidget');
    if (!root) return;

    var fab = root.querySelector('[data-chat-fab]');
    var panel = root.querySelector('[data-chat-panel]');
    var closeBtn = root.querySelector('[data-chat-close]');
    var body = root.querySelector('[data-chat-body]');
    var form = root.querySelector('[data-chat-form]');
    var input = root.querySelector('[data-chat-input]');
    var sendBtn = root.querySelector('[data-chat-send]');

    function loadHistory() {
        try {
            var raw = sessionStorage.getItem(HISTORY_KEY);
            return raw ? JSON.parse(raw) : [];
        } catch (e) { return []; }
    }

    // Giữ tối đa MAX_HISTORY tin gần nhất rồi mới lưu — tránh sessionStorage phình to vô hạn.
    function saveHistory(history) {
        try {
            var trimmed = history.length > MAX_HISTORY ? history.slice(history.length - MAX_HISTORY) : history;
            sessionStorage.setItem(HISTORY_KEY, JSON.stringify(trimmed));
            return trimmed;
        } catch (e) { return history; }
    }

    function scrollToBottom() {
        body.scrollTop = body.scrollHeight;
    }

    // Toàn bộ nội dung từ API (text, tên sản phẩm...) chỉ gán qua textContent/thuộc tính DOM,
    // KHÔNG dùng innerHTML với dữ liệu đó — tránh XSS dù server đã có kiểm soát riêng.
    function appendMessage(role, text, products, isError) {
        var msg = document.createElement('div');
        msg.className = 'chat-msg chat-msg--' + role + (isError ? ' chat-msg--error' : '');
        var bubble = document.createElement('div');
        bubble.className = 'chat-msg__bubble';
        bubble.textContent = text;
        msg.appendChild(bubble);
        body.appendChild(msg);

        if (products && products.length) {
            var list = document.createElement('div');
            list.className = 'chat-product-list';
            products.forEach(function (p) {
                list.appendChild(buildProductCard(p));
            });
            body.appendChild(list);
        }
        scrollToBottom();
    }

    function resolveImage(src) {
        if (!src) return FALLBACK_IMAGE;
        // Chấp nhận cả đường dẫn tương đối lẫn tuyệt đối; thiếu "/" ở đầu thì tự thêm vào.
        if (/^https?:\/\//i.test(src) || src.charAt(0) === '/') return src;
        return '/' + src;
    }

    function buildProductCard(p) {
        var card = document.createElement('div');
        card.className = 'chat-product-card';

        var img = document.createElement('img');
        img.className = 'chat-product-card__img';
        img.src = resolveImage(p.mainImage);
        img.alt = '';
        img.onerror = function () { img.onerror = null; img.src = FALLBACK_IMAGE; };
        card.appendChild(img);

        var info = document.createElement('div');
        info.className = 'chat-product-card__info';

        var name = document.createElement('p');
        name.className = 'chat-product-card__name';
        name.textContent = p.name || '';
        name.title = p.name || '';
        info.appendChild(name);

        var price = document.createElement('span');
        price.className = 'chat-product-card__price';
        price.textContent = p.priceFormatted || formatVnd(p.price);
        info.appendChild(price);

        card.appendChild(info);

        var cta = document.createElement('a');
        cta.className = 'chat-product-card__cta';
        cta.href = '/products/' + encodeURIComponent(p.slug || '');
        cta.textContent = 'Xem';
        card.appendChild(cta);

        return card;
    }

    function formatVnd(n) {
        if (typeof n !== 'number') return '';
        return n.toLocaleString('vi-VN') + 'đ';
    }

    // Gửi kèm vài lượt chat gần nhất để AI hiểu câu hỏi nối tiếp ("tại sao", "rẻ hơn thì sao").
    // Bỏ các tin báo lỗi; tin của bot kèm tên sản phẩm đã gợi ý để AI biết khách đang nói về món nào.
    function buildContext(history) {
        return history
            .filter(function (h) { return !h.isError && h.text; })
            .slice(-MAX_CONTEXT)
            .map(function (h) {
                var text = h.text;
                if (h.products && h.products.length) {
                    text += ' (Sản phẩm đã gợi ý: ' + h.products.map(function (p) { return p.name; }).join(', ') + ')';
                }
                return { role: h.role === 'user' ? 'user' : 'bot', text: text.slice(0, 500) };
            });
    }

    function renderHistory() {
        body.innerHTML = '';
        var history = loadHistory();
        if (history.length === 0) {
            history = saveHistory([{ role: 'bot', text: GREETING }]);
        }
        history.forEach(function (item) {
            appendMessage(item.role, item.text, item.products, item.isError);
        });
    }

    function addLoading() {
        var loading = document.createElement('div');
        loading.className = 'chat-widget__loading';
        loading.setAttribute('data-chat-loading', '');
        var label = document.createElement('span');
        label.textContent = 'Yuki đang suy nghĩ';
        loading.appendChild(label);
        for (var i = 0; i < 3; i++) {
            var dot = document.createElement('span');
            dot.className = 'dot';
            loading.appendChild(dot);
        }
        body.appendChild(loading);
        scrollToBottom();
        return loading;
    }

    function openPanel() {
        root.classList.add('is-open');
        panel.setAttribute('aria-hidden', 'false');
        fab.setAttribute('aria-expanded', 'true');
        setTimeout(function () { input.focus(); }, 200);
    }

    function closePanel() {
        root.classList.remove('is-open');
        panel.setAttribute('aria-hidden', 'true');
        fab.setAttribute('aria-expanded', 'false');
    }

    fab.addEventListener('click', function () {
        if (root.classList.contains('is-open')) closePanel(); else openPanel();
    });
    closeBtn.addEventListener('click', closePanel);
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape' && root.classList.contains('is-open')) closePanel();
    });

    form.addEventListener('submit', function (e) {
        e.preventDefault();
        var text = input.value.trim();
        if (!text || sendBtn.disabled) return;

        var history = loadHistory();
        var context = buildContext(history);
        history.push({ role: 'user', text: text });
        saveHistory(history);
        appendMessage('user', text);
        input.value = '';
        input.disabled = true;
        sendBtn.disabled = true;
        var loading = addLoading();

        fetch('/chat/ask', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
            credentials: 'same-origin',
            body: JSON.stringify({ message: text, history: context })
        })
        .then(function (r) {
            return r.json().then(function (data) { return { ok: r.ok, data: data || {} }; });
        })
        .then(function (res) {
            loading.remove();
            var h = loadHistory();
            var entry = res.ok
                ? { role: 'bot', text: res.data.advice || 'Mình chưa rõ ý bạn, thử hỏi cụ thể hơn nhé.', products: res.data.products }
                : { role: 'bot', text: res.data.error || 'Có lỗi xảy ra, thử lại nhé.', isError: true };
            h.push(entry);
            h = saveHistory(h);
            appendMessage(entry.role, entry.text, entry.products, entry.isError);
        })
        .catch(function () {
            loading.remove();
            var h = loadHistory();
            var entry = { role: 'bot', text: 'Không kết nối được máy chủ. Vui lòng thử lại.', isError: true };
            h.push(entry);
            saveHistory(h);
            appendMessage('bot', entry.text, null, true);
        })
        .finally(function () {
            input.disabled = false;
            sendBtn.disabled = false;
            input.focus();
        });
    });

    renderHistory();
})();
/* #endregion */
