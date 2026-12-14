/*
 * 交互轨迹采集：捕获阶段监听 click / change / submit，记录“用户点了哪个元素”，
 * 推送到 .NET 的 UiBreadcrumbStore（环形缓冲），出错时随日志一起输出，用于定位触发源。
 * 隐私：不采集输入框的值，仅采集标签、id、class、按钮文字（截断）、链接/图片地址（去 query）。
 * 元素文字不足以表达语义时（如纯图标/图片），在标签上加 data-track="业务名称" 即可。
 */
(function () {
    if (window.UiTrace) {
        return;
    }

    var DOTNET_ASSEMBLY = 'Masa.Stack.Components.OpenTelemetry';
    var MAX_TEXT = 30;
    var EVENT_TYPES = ['click', 'change', 'submit'];
    var INTERACTIVE = 'button,a,[role="button"],[role="tab"],[role="menuitem"],[onclick],.m-btn,.m-list-item,.m-card--link,.m-chip,.m-tab,img,label,input,select,textarea,summary,[data-track]';

    function clean(value, max) {
        if (!value) {
            return '';
        }
        var text = String(value).replace(/\s+/g, ' ').trim();
        return text.length > max ? text.substring(0, max) + '…' : text;
    }

    function stripQuery(url) {
        if (!url) {
            return '';
        }
        var s = String(url);
        if (s.indexOf('data:') === 0) {
            return 'data:...';
        }
        var i = s.search(/[?#]/);
        return i >= 0 ? s.substring(0, i) : s;
    }

    function lastSegments(url, count) {
        var s = stripQuery(url);
        var parts = s.split('/').filter(Boolean);
        return parts.slice(-count).join('/');
    }

    function classOf(el) {
        var cls = el.getAttribute && el.getAttribute('class');
        if (!cls || typeof cls !== 'string') {
            return '';
        }
        return cls.split(/\s+/).filter(Boolean).slice(0, 3).join(' ');
    }

    function pathOf(el) {
        var parts = [];
        var node = el;
        for (var i = 0; node && node.nodeType === 1 && i < 5; i++) {
            var seg = node.tagName.toLowerCase();
            var cls = classOf(node).split(' ')[0];
            if (cls) {
                seg += '.' + cls;
            }
            parts.unshift(seg);
            node = node.parentElement;
        }
        return parts.join('>');
    }

    function describe(e) {
        var target = e.target;
        if (!target || target.nodeType !== 1) {
            target = target && target.parentElement;
        }
        if (!target) {
            return null;
        }
        var el = target.closest ? (target.closest(INTERACTIVE) || target) : target;
        var tag = el.tagName.toLowerCase();
        var isField = tag === 'input' || tag === 'textarea' || tag === 'select';
        var trackEl = el.closest ? el.closest('[data-track]') : null;
        var text;
        if (isField) {
            text = clean(el.getAttribute('placeholder') || el.getAttribute('name') || el.getAttribute('type'), MAX_TEXT);
        } else {
            text = clean(el.getAttribute('aria-label') || el.getAttribute('title') || el.getAttribute('alt') || el.textContent, MAX_TEXT);
        }
        return {
            type: e.type,
            tag: tag,
            id: el.id || '',
            class: classOf(el),
            text: text,
            href: tag === 'a' ? stripQuery(el.getAttribute('href')) : '',
            src: tag === 'img' ? lastSegments(el.getAttribute('src'), 2) : '',
            track: trackEl ? clean(trackEl.getAttribute('data-track'), MAX_TEXT) : '',
            path: pathOf(el)
        };
    }

    function push(payload) {
        try {
            if (window.DotNet && window.DotNet.invokeMethodAsync) {
                window.DotNet.invokeMethodAsync(DOTNET_ASSEMBLY, 'PushUiBreadcrumb', payload).catch(function () { });
            }
        } catch (err) {
            // 采集失败不影响业务
        }
    }

    function handler(e) {
        try {
            var payload = describe(e);
            if (payload) {
                push(payload);
            }
        } catch (err) {
            // 采集失败不影响业务
        }
    }

    EVENT_TYPES.forEach(function (type) {
        window.addEventListener(type, handler, { capture: true, passive: true });
    });

    window.UiTrace = {
        disable: function () {
            EVENT_TYPES.forEach(function (type) {
                window.removeEventListener(type, handler, { capture: true });
            });
        }
    };
})();
