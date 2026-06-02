(function () {
  const state = { search: '', phase: 'all', owner: 'all', pipeline: 'all', blockedOnly: false };

  function apply() {
    const q = state.search.trim().toLowerCase();
    document.querySelectorAll('.column').forEach(function (col) {
      const cards = col.querySelectorAll('.kcard');
      let visible = 0;
      cards.forEach(function (card) {
        let show = true;
        if (q && card.dataset.name.indexOf(q) === -1) show = false;
        if (show && state.phase !== 'all' && card.dataset.phase !== state.phase) show = false;
        if (show && state.owner !== 'all' && card.dataset.owner !== state.owner) show = false;
        if (show && state.pipeline !== 'all' && card.dataset.lenderStatus !== state.pipeline) show = false;
        if (show && state.blockedOnly && card.dataset.blocked !== 'true') show = false;
        card.classList.toggle('is-hidden', !show);
        if (show) visible += 1;
      });
      const emptyOrig = col.querySelector('.column-empty:not(.column-empty-filtered)');
      const emptyFiltered = col.querySelector('.column-empty-filtered');
      if (emptyOrig) emptyOrig.hidden = visible > 0 || cards.length === 0;
      if (emptyFiltered) emptyFiltered.hidden = !(visible === 0 && cards.length > 0);
    });
    const countEls = document.querySelectorAll('.column');
    countEls.forEach(function (col) {
      const visible = col.querySelectorAll('.kcard:not(.is-hidden)').length;
      const counter = col.querySelector('.column-count');
      if (counter) counter.textContent = visible;
    });
  }

  function init() {
    const search = document.getElementById('kanban-search');
    if (search) search.addEventListener('input', function (e) { state.search = e.target.value; apply(); });

    const seg = document.querySelector('.seg[data-filter="phase"]');
    if (seg) {
      seg.addEventListener('click', function (e) {
        const btn = e.target.closest('button');
        if (!btn) return;
        seg.querySelectorAll('button').forEach(function (b) { b.setAttribute('aria-pressed', 'false'); });
        btn.setAttribute('aria-pressed', 'true');
        state.phase = btn.dataset.value;
        apply();
      });
    }

    const owner = document.getElementById('kanban-owner');
    if (owner) owner.addEventListener('change', function (e) { state.owner = e.target.value; apply(); });

    const pipeline = document.getElementById('kanban-pipeline');
    if (pipeline) pipeline.addEventListener('change', function (e) { state.pipeline = e.target.value; apply(); });

    const blocked = document.getElementById('kanban-blocked-only');
    if (blocked) blocked.addEventListener('click', function () {
      state.blockedOnly = !state.blockedOnly;
      blocked.setAttribute('aria-pressed', state.blockedOnly ? 'true' : 'false');
      apply();
    });

    const clear = document.getElementById('kanban-clear');
    if (clear) clear.addEventListener('click', function () {
      state.search = ''; state.phase = 'all'; state.owner = 'all'; state.pipeline = 'all'; state.blockedOnly = false;
      if (search) search.value = '';
      if (seg) {
        seg.querySelectorAll('button').forEach(function (b) { b.setAttribute('aria-pressed', b.dataset.value === 'all' ? 'true' : 'false'); });
      }
      if (owner) owner.value = 'all';
      if (pipeline) pipeline.value = 'all';
      if (blocked) blocked.setAttribute('aria-pressed', 'false');
      apply();
    });

    apply();
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
