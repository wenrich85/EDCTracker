(function () {
    var ACCENTS = ['forest', 'slate', 'indigo', 'bronze', 'graphite'];
    var root = document.documentElement;

    function getCookie(name) {
        var m = document.cookie.match(new RegExp('(?:^|;\\s*)' + name + '=([^;]+)'));
        return m ? m[1] : null;
    }
    function setCookie(name, value) {
        document.cookie = name + '=' + encodeURIComponent(value) + '; max-age=31536000; path=/; samesite=lax';
    }

    function applyAccent(accent) {
        if (accent === 'forest' || !ACCENTS.includes(accent)) {
            root.removeAttribute('data-accent');
        } else {
            root.setAttribute('data-accent', accent);
        }
    }

    function applyDensity(density) {
        if (density === 'compact') {
            root.setAttribute('data-density', 'compact');
            document.querySelectorAll('.board').forEach(function (b) { b.classList.add('board-compact'); });
        } else {
            root.removeAttribute('data-density');
            document.querySelectorAll('.board').forEach(function (b) { b.classList.remove('board-compact'); });
        }
    }

    function init() {
        // Apply persisted choices first (before user interaction)
        var savedAccent = getCookie('edc-accent') || 'forest';
        var savedDensity = getCookie('edc-density') || 'regular';
        applyAccent(savedAccent);
        applyDensity(savedDensity);

        var btn = document.getElementById('tweaks-toggle');
        if (!btn) return;

        var panel = null;
        function openPanel() {
            if (panel) return;
            panel = document.createElement('div');
            panel.className = 'tweaks-panel';
            panel.innerHTML = buildPanelHtml(savedAccent, savedDensity);
            document.body.appendChild(panel);
            bindPanelEvents();
            // Close when clicking outside
            setTimeout(function () {
                document.addEventListener('click', onOutsideClick);
            }, 0);
        }
        function closePanel() {
            if (!panel) return;
            document.removeEventListener('click', onOutsideClick);
            panel.remove();
            panel = null;
        }
        function onOutsideClick(e) {
            if (panel && !panel.contains(e.target) && e.target !== btn && !btn.contains(e.target)) {
                closePanel();
            }
        }
        function bindPanelEvents() {
            panel.querySelectorAll('.tweak-swatch').forEach(function (sw) {
                sw.addEventListener('click', function () {
                    var accent = sw.dataset.accent;
                    savedAccent = accent;
                    setCookie('edc-accent', accent);
                    applyAccent(accent);
                    panel.querySelectorAll('.tweak-swatch').forEach(function (s) {
                        s.setAttribute('aria-pressed', s.dataset.accent === accent ? 'true' : 'false');
                    });
                });
            });
            panel.querySelectorAll('.tweak-seg button').forEach(function (b) {
                b.addEventListener('click', function () {
                    var density = b.dataset.density;
                    savedDensity = density;
                    setCookie('edc-density', density);
                    applyDensity(density);
                    panel.querySelectorAll('.tweak-seg button').forEach(function (bb) {
                        bb.setAttribute('aria-pressed', bb.dataset.density === density ? 'true' : 'false');
                    });
                });
            });
        }

        btn.addEventListener('click', function (e) {
            e.stopPropagation();
            if (panel) closePanel(); else openPanel();
        });
    }

    function buildPanelHtml(accent, density) {
        var swatches = ACCENTS.map(function (a) {
            var pressed = a === accent ? 'true' : 'false';
            var labels = { forest: 'Forest', slate: 'Slate', indigo: 'Indigo', bronze: 'Bronze', graphite: 'Graphite' };
            return '<button type="button" class="tweak-swatch is-' + a + '" data-accent="' + a + '" title="' + labels[a] + '" aria-pressed="' + pressed + '"></button>';
        }).join('');
        var regPressed = density === 'compact' ? 'false' : 'true';
        var cmpPressed = density === 'compact' ? 'true' : 'false';
        return '' +
            '<div class="tweaks-group">' +
                '<div class="tweaks-label">Accent</div>' +
                '<div class="tweaks-row">' + swatches + '</div>' +
            '</div>' +
            '<div class="tweaks-group">' +
                '<div class="tweaks-label">Board density</div>' +
                '<div class="tweak-seg">' +
                    '<button type="button" data-density="regular" aria-pressed="' + regPressed + '">Regular</button>' +
                    '<button type="button" data-density="compact" aria-pressed="' + cmpPressed + '">Compact</button>' +
                '</div>' +
            '</div>';
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
