/* Admin pages: menu toggle, safe-delete modal, product form helpers */
(function () {
  'use strict';

  var toggle = document.getElementById('menuToggle');
  var sidebar = document.getElementById('sidebar');
  if (toggle && sidebar) {
    toggle.addEventListener('click', function () { sidebar.classList.toggle('open'); });
  }

  /* ------------------------------------------------------------ safe delete modal */
  var modal = document.getElementById('removeModal');
  if (modal) {
    var kind = document.getElementById('rmKind');
    var id = document.getElementById('rmId');
    var ret = document.getElementById('rmReturn');
    var nameEl = document.getElementById('rmName');
    var noteEl = document.getElementById('rmNote');
    var confirmEl = document.getElementById('rmConfirm');
    var reasonEl = document.getElementById('rmReason');
    var submit = document.getElementById('rmSubmit');

    var check = function () { submit.disabled = confirmEl.value !== 'REMOVE'; };
    confirmEl.addEventListener('input', check);

    document.addEventListener('click', function (e) {
      var b = e.target.closest ? e.target.closest('[data-remove]') : null;
      if (!b) return;
      e.preventDefault();
      kind.value = b.getAttribute('data-kind') || '';
      id.value = b.getAttribute('data-id') || '0';
      ret.value = window.location.pathname + window.location.search;
      nameEl.textContent = b.getAttribute('data-name') || '';
      noteEl.textContent = b.getAttribute('data-note') || 'This cannot be undone.';
      confirmEl.value = '';
      reasonEl.value = '';
      check();
      CND.openModal(modal);
      setTimeout(function () { try { confirmEl.focus(); } catch (er) { } }, 50);
    });

    modal.querySelector('form').addEventListener('submit', function (e) {
      if (confirmEl.value !== 'REMOVE') e.preventDefault();
    });
  }

  /* ------------------------------------------------------------ sub-category manager modal */
  var subsModal = document.getElementById('subsModal');
  if (subsModal) {
    document.addEventListener('click', function (e) {
      var b = e.target.closest ? e.target.closest('[data-subs]') : null;
      if (!b) return;
      var src = document.getElementById('subs-' + b.getAttribute('data-subs'));
      var body = document.getElementById('subsBody');
      body.innerHTML = src ? src.innerHTML : '';
      document.getElementById('subsTitle').textContent = 'Sub-categories: ' + (b.getAttribute('data-name') || '');
      CND.openModal(subsModal);
      CND.labelTables(body);
    });
  }

  /* ------------------------------------------------------------ product form */
  var pf = document.getElementById('productForm');
  if (pf) {
    var cat = document.getElementById('pfCategory');
    var sub = document.getElementById('pfSub');
    var subs = [];
    try { subs = JSON.parse(document.getElementById('pfSubData').textContent); } catch (er) { subs = []; }

    var refreshSubs = function () {
      var current = sub.getAttribute('data-current') || sub.value;
      var cid = parseInt(cat.value, 10);
      var html = '<option value="">(none - show directly under the category)</option>';
      for (var i = 0; i < subs.length; i++) {
        if (subs[i].c === cid) {
          html += '<option value="' + subs[i].i + '"' + (String(subs[i].i) === String(current) ? ' selected' : '') + '>' + CND.esc(subs[i].n) + '</option>';
        }
      }
      sub.innerHTML = html;
      sub.removeAttribute('data-current');
    };
    cat.addEventListener('change', function () { sub.setAttribute('data-current', ''); refreshSubs(); });
    refreshSubs();

    var src = pf.querySelectorAll('input[name="StockSource"]');
    var ownBox = document.getElementById('pfOwn');
    var poolBox = document.getElementById('pfPool');
    var refreshSource = function () {
      var v = 'own';
      for (var i = 0; i < src.length; i++) if (src[i].checked) v = src[i].value;
      if (ownBox) ownBox.hidden = v !== 'own';
      poolBox.hidden = v !== 'pool';
    };
    for (var s = 0; s < src.length; s++) src[s].addEventListener('change', refreshSource);
    refreshSource();

    var file = document.getElementById('pfImage');
    var preview = document.getElementById('pfPreview');
    var removeImg = document.getElementById('pfRemoveImage');
    if (file) {
      file.addEventListener('change', function () {
        var f = file.files && file.files[0];
        if (!f) return;
        if (f.size > 5 * 1024 * 1024) {
          CND.toast('Image is larger than 5 MB');
          file.value = '';
          return;
        }
        var reader = new FileReader();
        reader.onload = function (ev) {
          preview.src = ev.target.result;
          preview.hidden = false;
          var ph = document.getElementById('pfNoImage');
          if (ph) ph.hidden = true;
          if (removeImg) removeImg.checked = false;
        };
        reader.readAsDataURL(f);
      });
    }
    if (removeImg) {
      removeImg.addEventListener('change', function () {
        if (removeImg.checked) {
          preview.hidden = true;
          var ph = document.getElementById('pfNoImage');
          if (ph) ph.hidden = false;
          if (file) file.value = '';
        } else if (preview.getAttribute('src')) {
          preview.hidden = false;
          var ph2 = document.getElementById('pfNoImage');
          if (ph2) ph2.hidden = true;
        }
      });
    }
  }

  /* ------------------------------------------------------------ custom range toggle */
  var customToggle = document.getElementById('customRangeToggle');
  var customBox = document.getElementById('customRange');
  if (customToggle && customBox) {
    customToggle.addEventListener('click', function (e) {
      e.preventDefault();
      customBox.hidden = !customBox.hidden;
    });
  }

  /* ------------------------------------------------------------ test data confirm fields */
  var wipeInput = document.getElementById('wipeConfirm');
  var wipeBtn = document.getElementById('wipeBtn');
  if (wipeInput && wipeBtn) {
    wipeInput.addEventListener('input', function () { wipeBtn.disabled = wipeInput.value !== 'RESET'; });
  }
  var clearInput = document.getElementById('clearConfirm');
  var clearBtn = document.getElementById('clearBtn');
  if (clearInput && clearBtn) {
    clearInput.addEventListener('input', function () { clearBtn.disabled = clearInput.value !== 'REMOVE'; });
  }
})();
