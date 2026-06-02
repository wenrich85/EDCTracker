(function () {
  const root = document.documentElement;
  const cookieMatch = document.cookie.match(/(?:^|;\s*)edc-theme=(light|dark)/);
  const stored = cookieMatch ? cookieMatch[1] : null;
  const prefers = window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  const initial = stored || prefers;
  root.setAttribute('data-theme', initial);

  function paintIcon(theme) {
    const btn = document.getElementById('theme-toggle');
    if (!btn) return;
    btn.innerHTML = theme === 'dark'
      ? '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.41-1.41M17.66 6.34l1.41-1.41"/></svg>'
      : '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z"/></svg>';
  }

  function setTheme(next) {
    root.setAttribute('data-theme', next);
    document.cookie = 'edc-theme=' + next + '; max-age=31536000; path=/; samesite=lax';
    paintIcon(next);
  }

  paintIcon(initial);
  document.addEventListener('click', function (e) {
    const t = e.target.closest('#theme-toggle');
    if (!t) return;
    setTheme(root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark');
  });
})();
