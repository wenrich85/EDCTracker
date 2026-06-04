(function () {
    function showToast(message, type, durationMs) {
        if (!message) return;
        var toast = document.createElement('div');
        toast.className = 'toast ' + (type === 'error' ? 'is-error' : 'is-success');
        toast.setAttribute('role', type === 'error' ? 'alert' : 'status');
        toast.setAttribute('aria-live', type === 'error' ? 'assertive' : 'polite');
        toast.textContent = message;
        document.body.appendChild(toast);
        var duration = durationMs || (type === 'error' ? 6000 : 2600);
        setTimeout(function () {
            toast.classList.add('is-dismissing');
            setTimeout(function () { toast.remove(); }, 320);
        }, duration);
    }

    function init() {
        var data = document.getElementById('toast-data');
        if (!data) return;
        var err = data.getAttribute('data-error');
        var info = data.getAttribute('data-info');
        if (err && err.length > 0) showToast(err, 'error');
        if (info && info.length > 0) showToast(info, 'success');
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    window.showToast = showToast;
})();
