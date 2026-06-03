(function () {
    function bindInput(input) {
        var wrap = input.closest('.file-input');
        if (!wrap) return;
        var nameEl = wrap.querySelector('.file-input-name');
        if (!nameEl) return;
        var placeholder = nameEl.dataset.placeholder || nameEl.textContent || 'No file chosen';
        nameEl.dataset.placeholder = placeholder;
        input.addEventListener('change', function () {
            if (input.files && input.files.length > 0) {
                var f = input.files[0];
                nameEl.textContent = f.name + ' (' + formatBytes(f.size) + ')';
                wrap.classList.add('has-file');
            } else {
                nameEl.textContent = placeholder;
                wrap.classList.remove('has-file');
            }
        });
    }
    function formatBytes(n) {
        if (n < 1000) return n + ' B';
        if (n < 1000000) return (n / 1000).toFixed(1) + ' KB';
        return (n / 1000000).toFixed(1) + ' MB';
    }
    function bindAll() {
        document.querySelectorAll('.file-input > input[type="file"]').forEach(bindInput);
    }
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', bindAll);
    } else {
        bindAll();
    }
})();
