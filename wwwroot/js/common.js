/* Chicks N' Drip - shared helpers (plain ES5, no framework) */
(function () {
  'use strict';
  var CND = window.CND = window.CND || {};
  CND.peso = '\u20B1';

  CND.esc = function (s) {
    if (s === null || s === undefined) return '';
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
  };
  window.esc = CND.esc;

  CND.money = function (n) {
    n = Number(n) || 0;
    var neg = n < 0; n = Math.abs(n);
    var s = n.toFixed(2).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    return (neg ? '-' : '') + CND.peso + s;
  };

  CND.token = function () {
    var el = document.querySelector('input[name="__RequestVerificationToken"]');
    return el ? el.value : '';
  };

  /* fetch + JSON wrapper. Rejects with {message}. */
  CND.api = function (url, method, body) {
    method = method || 'GET';
    var opts = {
      method: method,
      credentials: 'same-origin',
      headers: { 'X-Requested-With': 'fetch', 'Accept': 'application/json' }
    };
    if (method !== 'GET') opts.headers['X-CSRF-Token'] = CND.token();
    if (body !== undefined) {
      if (typeof FormData !== 'undefined' && body instanceof FormData) {
        opts.body = body; // the browser sets the multipart boundary itself
      } else {
        opts.headers['Content-Type'] = 'application/json';
        opts.body = JSON.stringify(body);
      }
    }
    return fetch(url, opts).then(function (res) {
      if (res.status === 401) {
        window.location.href = '/';
        return new Promise(function () {});
      }
      if (res.status === 429) {
        return Promise.reject({ message: 'Too many orders from this device. Please wait a few minutes and try again.', status: 429 });
      }
      return res.text().then(function (txt) {
        var data = null;
        try { data = txt ? JSON.parse(txt) : null; } catch (e) { data = null; }
        if (!res.ok) {
          return Promise.reject({ message: (data && data.error) || ('Something went wrong (' + res.status + ').'), status: res.status });
        }
        return data;
      });
    });
  };

  CND.toast = function (msg) {
    var t = document.createElement('div');
    t.className = 'toast';
    t.textContent = msg;
    document.body.appendChild(t);
    setTimeout(function () { if (t.parentNode) t.parentNode.removeChild(t); }, 2800);
  };

  CND.store = {
    get: function (k) { try { return window.localStorage.getItem(k); } catch (e) { return null; } },
    set: function (k, v) { try { window.localStorage.setItem(k, v); } catch (e) { } },
    del: function (k) { try { window.localStorage.removeItem(k); } catch (e) { } }
  };

  /* ------------------------------------------------------------ modals */
  CND.openModal = function (el) { if (el) { el.hidden = false; document.body.style.overflow = 'hidden'; } };
  CND.closeModal = function (el) {
    if (!el) return;
    el.hidden = true;
    var open = document.querySelector('.modal-backdrop:not([hidden])');
    if (!open) document.body.style.overflow = '';
  };

  function fillModal(modal, btn) {
    var form = modal.querySelector('form');
    if (form) form.reset();
    var title = btn.getAttribute('data-title');
    var tEl = modal.querySelector('.modal-title');
    if (title && tEl) tEl.textContent = title;
    if (!form) return;
    var attrs = btn.attributes;
    var i, j;
    // defaults for hidden id fields
    var ids = form.querySelectorAll('input[type=hidden][name="id"]');
    for (i = 0; i < ids.length; i++) ids[i].value = '0';
    for (i = 0; i < attrs.length; i++) {
      var an = attrs[i].name;
      if (an.indexOf('data-f-') !== 0) continue;
      var key = an.substring(7);
      var val = attrs[i].value;
      var fields = form.querySelectorAll('[name]');
      for (j = 0; j < fields.length; j++) {
        var f = fields[j];
        if (f.name.toLowerCase() !== key) continue;
        if (f.type === 'checkbox') f.checked = (val === 'true' || val === 'True');
        else if (f.type === 'hidden' && f.previousElementSibling && f.previousElementSibling.type === 'checkbox' && f.previousElementSibling.name === f.name) continue;
        else f.value = val;
      }
    }
  }

  document.addEventListener('click', function (e) {
    var t = e.target;
    var openBtn = t.closest ? t.closest('[data-modal-open]') : null;
    if (openBtn) {
      var m = document.getElementById(openBtn.getAttribute('data-modal-open'));
      if (m) {
        fillModal(m, openBtn);
        CND.openModal(m);
        var first = m.querySelector('input[type=text]:not([type=hidden]), input[type=number]');
        if (first && window.innerWidth > 900) { try { first.focus(); } catch (er) { } }
        var ev = document.createEvent('Event'); ev.initEvent('cnd:modalopen', true, true); m.dispatchEvent(ev);
      }
      return;
    }
    var closeBtn = t.closest ? t.closest('[data-modal-close]') : null;
    if (closeBtn) {
      CND.closeModal(closeBtn.closest('.modal-backdrop'));
      return;
    }
    if (t.classList && t.classList.contains('modal-backdrop') && !t.hasAttribute('data-static')) {
      CND.closeModal(t);
    }
  });

  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape' || e.keyCode === 27) {
      var open = document.querySelectorAll('.modal-backdrop:not([hidden]):not([data-static])');
      if (open.length) CND.closeModal(open[open.length - 1]);
    }
  });

  /* ------------------------------------------------------------ copy button */
  document.addEventListener('click', function (e) {
    var b = e.target.closest ? e.target.closest('[data-copy]') : null;
    if (!b) return;
    var src = document.getElementById(b.getAttribute('data-copy'));
    if (!src) return;
    var text = src.value || src.textContent;
    var done = function () { CND.toast('Link copied'); };
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(done, function () { src.select && src.select(); });
    } else {
      src.select && src.select();
      try { document.execCommand('copy'); done(); } catch (er) { }
    }
  });

  /* ------------------------------------------------------------ stacked tables on phones */
  CND.labelTables = function (root) {
    var tables = (root || document).querySelectorAll('table.tbl');
    for (var t = 0; t < tables.length; t++) {
      var table = tables[t];
      var heads = [];
      var ths = table.querySelectorAll('thead th');
      for (var h = 0; h < ths.length; h++) heads.push(ths[h].textContent.replace(/\s+/g, ' ').trim());
      var rows = table.querySelectorAll('tbody tr, tfoot tr');
      for (var r = 0; r < rows.length; r++) {
        var cells = rows[r].children;
        var col = 0;
        for (var c = 0; c < cells.length; c++) {
          var cell = cells[c];
          var span = parseInt(cell.getAttribute('colspan') || '1', 10);
          if (!cell.hasAttribute('data-label')) {
            var label = heads[col] || '';
            if (span > 1 && cell.parentNode.parentNode.tagName === 'TFOOT') label = '';
            cell.setAttribute('data-label', label);
          }
          col += span;
        }
      }
    }
  };
  document.addEventListener('DOMContentLoaded', function () { CND.labelTables(); });
})();
