(function () {
  'use strict';
  var root = document.documentElement;
  root.classList.remove('no-js');
  root.classList.add('js');

  // Printing shows every section: open the collapsed ones and close them again afterwards.
  var opened = [];
  window.addEventListener('beforeprint', function () {
    var all = document.querySelectorAll('details:not([open])');
    for (var i = 0; i < all.length; i++) { all[i].open = true; opened.push(all[i]); }
  });
  window.addEventListener('afterprint', function () {
    for (var i = 0; i < opened.length; i++) { opened[i].open = false; }
    opened = [];
  });

  var table = document.getElementById('achados');
  if (!table || !table.tBodies.length) { return; }
  var tbody = table.tBodies[0];
  var rows = Array.prototype.slice.call(tbody.rows);
  var total = rows.length;

  function fold(text) {
    return (text || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
  }

  var keys = rows.map(function (row) { return fold(row.textContent); });
  var search = document.getElementById('f-busca');
  var sev = document.getElementById('f-gravidade');
  var cat = document.getElementById('f-categoria');
  var tab = document.getElementById('f-tabela');
  var clear = document.getElementById('f-limpar');
  var count = document.getElementById('f-count');
  var empty = document.getElementById('f-vazio');
  var number = new Intl.NumberFormat('pt-BR');

  function apply() {
    var terms = fold(search ? search.value : '').split(/\s+/).filter(Boolean);
    var s = sev ? sev.value : '';
    var c = cat ? cat.value : '';
    var t = tab ? tab.value : '';
    var shown = 0;
    for (var i = 0; i < rows.length; i++) {
      var row = rows[i];
      var ok = (!s || row.getAttribute('data-sev') === s)
        && (!c || row.getAttribute('data-cat') === c)
        && (!t || row.getAttribute('data-table') === t);
      for (var j = 0; ok && j < terms.length; j++) { ok = keys[i].indexOf(terms[j]) >= 0; }
      if (row.hidden === ok) { row.hidden = !ok; }
      if (ok) { shown++; }
    }
    if (empty) { empty.hidden = shown > 0; }
    if (count) {
      // Same text as the page has without the script, so the live region stays quiet on load.
      count.textContent = shown === total
        ? (total === 1 ? 'Mostrando 1 achado' : 'Mostrando todos os ' + number.format(total) + ' achados')
        : 'Mostrando ' + number.format(shown) + ' de ' + number.format(total) + (total === 1 ? ' achado' : ' achados');
    }
  }

  var timer = 0;
  if (search) {
    search.addEventListener('input', function () {
      clearTimeout(timer);
      timer = setTimeout(apply, 150);
    });
  }
  [sev, cat, tab].forEach(function (select) {
    if (select) { select.addEventListener('change', apply); }
  });
  if (clear) {
    clear.addEventListener('click', function () {
      if (search) { search.value = ''; }
      [sev, cat, tab].forEach(function (select) { if (select) { select.value = ''; } });
      apply();
      if (search) { search.focus(); }
    });
  }

  // Sorting moves the existing rows; nothing is ever written as markup.
  var collator = new Intl.Collator('pt-BR', { sensitivity: 'base', numeric: true });
  var headers = Array.prototype.slice.call(table.tHead.rows[0].cells);
  var order = rows.map(function (row, i) { return i; });

  function sortBy(column, descending) {
    var numeric = headers[column].getAttribute('data-sort') === 'sev';
    var values = rows.map(function (row) {
      return numeric ? Number(row.getAttribute('data-sev')) : row.cells[column].textContent;
    });
    order.sort(function (a, b) {
      var r = numeric ? values[a] - values[b] : collator.compare(values[a], values[b]);
      if (descending) { r = -r; }
      return r || a - b;
    });
    var fragment = document.createDocumentFragment();
    for (var i = 0; i < order.length; i++) { fragment.appendChild(rows[order[i]]); }
    tbody.appendChild(fragment);
  }

  headers.forEach(function (th, column) {
    var button = th.querySelector('button');
    if (!button) { return; }
    button.disabled = false; // Disabled in the page: without the script, sorting does not exist.
    button.addEventListener('click', function () {
      // First click: most severe first for the severity, A to Z for text; then it alternates.
      var current = th.getAttribute('aria-sort');
      var descending = current === null
        ? th.getAttribute('data-sort') === 'sev'
        : current === 'ascending';
      headers.forEach(function (other) { if (other !== th) { other.removeAttribute('aria-sort'); } });
      th.setAttribute('aria-sort', descending ? 'descending' : 'ascending');
      sortBy(column, descending);
    });
  });

  apply();
})();
