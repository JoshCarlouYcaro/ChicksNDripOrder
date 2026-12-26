/* Chicks N' Drip - guest ordering (plain ES5) */
(function () {
  'use strict';
  var $ = function (id) { return document.getElementById(id); };
  var esc = CND.esc, money = CND.money;
  var KEY = 'cnd.cust';

  var state = { menu: null, cat: 0, cart: [], pay: 'Cash', acct: null, pick: null, pickOpt: null, pickQty: 1, placing: false };

  function round2(x) { return Math.round((x + 1e-9) * 100) / 100; }

  /* ------------------------------------------------------------ persistence */
  function save() {
    CND.store.set(KEY, JSON.stringify({
      cart: state.cart, pay: state.pay, acct: state.acct,
      name: $('fName').value, phone: $('fPhone').value, address: $('fAddress').value, notes: $('fNotes').value
    }));
  }
  function restore() {
    var raw = CND.store.get(KEY);
    if (!raw) return;
    try {
      var d = JSON.parse(raw);
      if (d.cart && d.cart.length) state.cart = d.cart;
      if (d.pay === 'Online' && d.acct) { state.pay = 'Online'; state.acct = d.acct; }
      $('fName').value = d.name || '';
      $('fPhone').value = d.phone || '';
      $('fAddress').value = d.address || '';
      $('fNotes').value = d.notes || '';
    } catch (e) { }
  }

  var last = CND.store.get('cnd.lastOrder');
  if (last) {
    var my = $('myOrderBtn');
    my.href = '/Order/Track/' + encodeURIComponent(last);
    my.hidden = false;
  }

  /* ------------------------------------------------------------ menu */
  function loadMenu() {
    return CND.api('/Order/Menu').then(function (m) {
      state.menu = m;
      m.payments = m.payments || [];
      if (state.pay === 'Online' && !acctById(state.acct)) { state.pay = 'Cash'; state.acct = null; }
      $('closedBanner').hidden = !!m.open;
      syncCartWithMenu();
      renderMenu();
      renderCart();
    }, function (e) {
      if (state.menu) return;
      $('menuBody').innerHTML = '<div class="empty">Could not load the menu. Please check your connection.</div>';
    });
  }

  function acctById(id) {
    var list = state.menu ? state.menu.payments || [] : [];
    for (var i = 0; i < list.length; i++) if (list[i].id === id) return list[i];
    return null;
  }

  function allProducts() {
    var out = [];
    if (!state.menu) return out;
    state.menu.categories.forEach(function (c) {
      c.sections.forEach(function (s) { s.products.forEach(function (p) { out.push(p); }); });
    });
    return out;
  }
  function findProduct(id) {
    var all = allProducts();
    for (var i = 0; i < all.length; i++) if (all[i].id === id) return all[i];
    return null;
  }
  function unavailable(p) { return !state.menu.open || p.status === 'na' || p.status === 'out'; }

  /* Keeps prices current and drops lines that are no longer sold. */
  function syncCartWithMenu() {
    var changed = false;
    var keep = [];
    state.cart.forEach(function (l) {
      var p = findProduct(l.productId);
      if (!p || p.status === 'na' || p.status === 'out') { changed = true; return; }
      if (l.optionId !== null && l.optionId !== undefined) {
        var opt = null;
        p.options.forEach(function (o) { if (o.id === l.optionId) opt = o; });
        if (!opt || !opt.ok) { changed = true; return; }
        if (opt.price !== l.unitPrice) { l.unitPrice = opt.price; changed = true; }
        l.size = opt.label;
      } else if (p.hasOptions) { changed = true; return; }
      else if (p.price !== l.unitPrice) { l.unitPrice = p.price; changed = true; }
      l.label = p.label;
      keep.push(l);
    });
    state.cart = keep;
    if (changed) { CND.toast('Your order was updated to match the current menu'); save(); }
  }

  function cartQtyOf(id) {
    var n = 0;
    state.cart.forEach(function (l) { if (l.productId === id) n += l.qty; });
    return n;
  }

  function renderMenu() {
    var tabs = $('catTabs');
    var body = $('menuBody');
    var cats = state.menu ? state.menu.categories : [];
    if (cats.length === 0) {
      tabs.innerHTML = '';
      body.innerHTML = '<div class="empty">No menu items available yet. Please check back soon.</div>';
      return;
    }
    var found = state.cat === 0;
    var html = '<button type="button" class="chip' + (state.cat === 0 ? ' active' : '') + '" data-cat="0">All</button>';
    cats.forEach(function (c) {
      if (c.id === state.cat) found = true;
      html += '<button type="button" class="chip' + (c.id === state.cat ? ' active' : '') + '" data-cat="' + c.id + '">' + esc(c.name) + '</button>';
    });
    if (!found) { state.cat = 0; return renderMenu(); }
    tabs.innerHTML = html;

    var out = '';
    cats.forEach(function (c) {
      if (state.cat !== 0 && c.id !== state.cat) return;
      if (state.cat === 0) out += '<div class="cat-title">' + esc(c.name) + '</div>';
      c.sections.forEach(function (s) {
        if (s.name) out += '<div class="sec-title">' + esc(s.name) + '</div>';
        out += '<div class="product-grid">';
        s.products.forEach(function (p) { out += cardHtml(p); });
        out += '</div>';
      });
    });
    body.innerHTML = out;
  }

  function cardHtml(p) {
    var dis = unavailable(p);
    var img = p.image
      ? '<img class="pcard-img" src="' + esc(p.image) + '" alt="" loading="lazy">'
      : '<div class="pcard-tile">' + esc(p.initials) + '</div>';
    var title;
    if (p.flavor) title = '<div class="pcard-name">' + esc(p.name) + '</div><div class="pcard-flavor">' + esc(p.flavor) + '</div>';
    else title = '<div class="pcard-flavor">' + esc(p.name) + '</div>';
    var q = cartQtyOf(p.id);
    return '<button type="button" class="pcard" data-pid="' + p.id + '"' + (dis ? ' disabled' : '') + '>' + img +
      (dis ? '<div class="pcard-badges"><span class="badge badge-danger">Not available</span></div>' : '') +
      (q > 0 ? '<span class="qty-pill">' + q + '</span>' : '') +
      '<div class="pcard-body">' + title + '<div class="pcard-price">' + (p.hasOptions ? 'From ' : '') + money(p.price) + '</div></div></button>';
  }

  $('catTabs').addEventListener('click', function (e) {
    var b = e.target.closest('[data-cat]');
    if (!b) return;
    state.cat = parseInt(b.getAttribute('data-cat'), 10);
    renderMenu();
  });

  $('menuBody').addEventListener('click', function (e) {
    var b = e.target.closest('.pcard');
    if (!b || b.disabled) return;
    var p = findProduct(parseInt(b.getAttribute('data-pid'), 10));
    if (!p) return;
    if (p.hasOptions) openPicker(p);
    else addToCart(p, null, 1);
  });

  /* ------------------------------------------------------------ size picker */
  function openPicker(p) {
    state.pick = p;
    state.pickQty = 1;
    state.pickOpt = null;
    for (var i = 0; i < p.options.length; i++) if (p.options[i].ok) { state.pickOpt = p.options[i].id; break; }
    $('sizeTitle').textContent = p.label;
    renderPicker();
    CND.openModal($('sizeModal'));
  }
  function pickedOption() {
    var p = state.pick;
    for (var i = 0; i < p.options.length; i++) if (p.options[i].id === state.pickOpt) return p.options[i];
    return null;
  }
  function renderPicker() {
    var p = state.pick;
    var html = '';
    p.options.forEach(function (o) {
      var sel = o.id === state.pickOpt;
      html += '<label class="size-opt' + (sel ? ' sel' : '') + (!o.ok ? ' dis' : '') + '">' +
        '<input type="radio" name="sizeopt" value="' + o.id + '"' + (sel ? ' checked' : '') + (!o.ok ? ' disabled' : '') + '>' +
        '<span class="lbl">' + esc(o.label) + '</span><span class="pr">' + money(o.price) + '</span></label>';
    });
    $('sizeOptions').innerHTML = html;
    $('sizeQty').textContent = state.pickQty;
    var opt = pickedOption();
    var add = $('sizeAdd');
    add.disabled = !opt;
    add.textContent = opt ? 'Add ' + money(opt.price * state.pickQty) : 'Choose a size';
  }
  $('sizeOptions').addEventListener('change', function (e) {
    if (e.target && e.target.name === 'sizeopt') { state.pickOpt = parseInt(e.target.value, 10); renderPicker(); }
  });
  $('sizeMinus').addEventListener('click', function () { if (state.pickQty > 1) { state.pickQty--; renderPicker(); } });
  $('sizePlus').addEventListener('click', function () { if (state.pickQty < 50) { state.pickQty++; renderPicker(); } });
  $('sizeAdd').addEventListener('click', function () {
    var opt = pickedOption();
    if (!opt) return;
    addToCart(state.pick, opt, state.pickQty);
    CND.closeModal($('sizeModal'));
  });

  /* ------------------------------------------------------------ cart */
  function addToCart(p, opt, qty) {
    var optId = opt ? opt.id : null;
    var line = null;
    state.cart.forEach(function (l) { if (l.productId === p.id && l.optionId === optId) line = l; });
    if (line) line.qty = Math.min(50, line.qty + qty);
    else state.cart.push({ productId: p.id, optionId: optId, label: p.label, size: opt ? opt.label : '', unitPrice: opt ? opt.price : p.price, qty: qty });
    save();
    renderMenu();
    renderCart();
    CND.toast('Added to your order');
  }

  function totals() {
    var sub = 0, count = 0;
    state.cart.forEach(function (l) { sub += l.unitPrice * l.qty; count += l.qty; });
    sub = round2(sub);
    var fee = state.menu ? round2(Number(state.menu.deliveryFee) || 0) : 0;
    return { sub: sub, fee: fee, total: round2(sub + fee), count: count };
  }

  function renderCart() {
    var t = totals();
    $('cartbar').hidden = state.cart.length === 0 || $('checkoutSheet').hidden === false;
    $('barCount').textContent = t.count;
    $('barTotal').textContent = money(t.total);

    var box = $('cartLines');
    if (state.cart.length === 0) {
      box.innerHTML = '<div class="cart-empty">Your order is empty. Pick something from the menu.</div>';
    } else {
      var html = '';
      state.cart.forEach(function (l, i) {
        html += '<div class="cart-line"><div><div class="nm">' + esc(l.label) + '</div><div class="sub">' + (l.size ? esc(l.size) + ' | ' : '') + money(l.unitPrice) + ' each</div></div>' +
          '<div class="lt">' + money(l.unitPrice * l.qty) + '</div>' +
          '<div class="qty-ctl"><button type="button" data-act="minus" data-i="' + i + '" aria-label="Less">-</button><span class="q">' + l.qty +
          '</span><button type="button" data-act="plus" data-i="' + i + '" aria-label="More">+</button></div>' +
          '<div style="text-align:right"><button type="button" class="btn btn-ghost-danger btn-sm" data-act="del" data-i="' + i + '">Remove</button></div></div>';
      });
      box.innerHTML = html;
    }

    $('sumSub').textContent = money(t.sub);
    $('rowFee').hidden = t.fee <= 0;
    $('sumFee').textContent = money(t.fee);
    $('sumTotal').textContent = money(t.total);

    $('cashBox').hidden = state.pay !== 'Cash';
    $('onlineBox').hidden = state.pay !== 'Online';
    renderPayOpts();

    // quick cash buttons below the total are disabled
    Array.prototype.forEach.call($('quickCash').children, function (b) {
      var v = b.getAttribute('data-cash');
      b.disabled = v !== 'exact' && Number(v) + 1e-9 < t.total;
    });
    var cashEl = $('fCash');
    var recv = parseFloat(cashEl.value);
    var change = $('changeLine');
    if (state.pay === 'Cash') {
      if (isNaN(recv)) change.textContent = '';
      else if (recv + 1e-9 < t.total) change.innerHTML = '<span class="neg-text">Amount is lower than the total of ' + money(t.total) + '</span>';
      else change.innerHTML = '<span class="pos-text">The rider brings change: ' + money(recv - t.total) + '</span>';
    }
    if (state.pay === 'Online') renderPayInfo(t);
    $('placeBtn').disabled = state.placing || state.cart.length === 0 || !(state.menu && state.menu.open);
  }

  /* Payment options: Cash plus every active GCash / bank account the admin added. */
  function renderPayOpts() {
    var list = state.menu ? state.menu.payments || [] : [];
    var key = 'Cash|' + list.map(function (a) { return a.id + ':' + a.label; }).join(',') + '|' + state.pay + '|' + state.acct;
    var box = $('payOpts');
    if (box.getAttribute('data-key') === key) return;
    box.setAttribute('data-key', key);
    var html = '<button type="button" class="chip' + (state.pay === 'Cash' ? ' active' : '') + '" data-pay="Cash">Cash</button>';
    list.forEach(function (a) {
      var on = state.pay === 'Online' && state.acct === a.id;
      html += '<button type="button" class="chip' + (on ? ' active' : '') + '" data-pay="Online" data-acct="' + a.id + '">' + esc(a.label) + '</button>';
    });
    box.innerHTML = html;
  }

  var lastInfoKey = '';
  function renderPayInfo(t) {
    var a = acctById(state.acct);
    var box = $('payInfo');
    if (!a) { box.innerHTML = ''; return; }
    var key = a.id + '|' + t.total;
    if (key === lastInfoKey) return;
    lastInfoKey = key;
    var h = '';
    if (a.qr) h += '<a href="' + esc(a.qr) + '" target="_blank" rel="noopener"><img class="pay-qr" src="' + esc(a.qr) + '" alt="QR code for ' + esc(a.label) + '"></a><div class="small muted" style="text-align:center">Tap the QR code to enlarge it</div>';
    h += '<div class="pay-line"><span>Pay to</span><strong>' + esc(a.label) + '</strong></div>';
    if (a.accountName) h += '<div class="pay-line"><span>Account name</span><strong>' + esc(a.accountName) + '</strong></div>';
    h += '<div class="pay-line"><span>Number</span><strong>' + esc(a.accountNumber) + '</strong></div>';
    h += '<div class="pay-line pay-amount"><span>Amount to send</span><strong>' + esc(money(t.total)) + '</strong></div>';
    box.innerHTML = h;
  }

  $('fReceipt').addEventListener('change', function () {
    var f = this.files && this.files[0];
    var prev = $('receiptPreview');
    if (!f) { prev.hidden = true; return; }
    if (f.size > 5 * 1024 * 1024) {
      this.value = '';
      prev.hidden = true;
      return showError('The receipt image is too large. Maximum size is 5 MB.');
    }
    $('placeError').hidden = true;
    try {
      $('receiptImg').src = URL.createObjectURL(f);
      prev.hidden = false;
    } catch (e) { prev.hidden = true; }
  });

  $('cartLines').addEventListener('click', function (e) {
    var b = e.target.closest('[data-act]');
    if (!b) return;
    var i = parseInt(b.getAttribute('data-i'), 10);
    var l = state.cart[i];
    if (!l) return;
    var act = b.getAttribute('data-act');
    if (act === 'del') state.cart.splice(i, 1);
    else if (act === 'minus') { l.qty--; if (l.qty < 1) state.cart.splice(i, 1); }
    else if (act === 'plus') { if (l.qty < 50) l.qty++; }
    save();
    renderMenu();
    renderCart();
  });

  $('payOpts').addEventListener('click', function (e) {
    var b = e.target.closest('[data-pay]');
    if (!b) return;
    state.pay = b.getAttribute('data-pay');
    state.acct = state.pay === 'Online' ? parseInt(b.getAttribute('data-acct'), 10) : null;
    lastInfoKey = '';
    save();
    renderCart();
  });
  $('quickCash').addEventListener('click', function (e) {
    var b = e.target.closest('[data-cash]');
    if (!b || b.disabled) return;
    var v = b.getAttribute('data-cash');
    $('fCash').value = v === 'exact' ? totals().total.toFixed(2) : v;
    renderCart();
  });
  $('fCash').addEventListener('input', renderCart);
  ['fName', 'fPhone', 'fAddress', 'fNotes'].forEach(function (id) { $(id).addEventListener('input', save); });

  $('openCheckout').addEventListener('click', function () {
    $('checkoutSheet').hidden = false;
    document.body.style.overflow = 'hidden';
    renderCart();
  });
  function closeSheet() {
    $('checkoutSheet').hidden = true;
    document.body.style.overflow = '';
    renderCart();
  }
  $('closeCheckout').addEventListener('click', closeSheet);
  $('checkoutSheet').addEventListener('click', function (e) { if (e.target === $('checkoutSheet')) closeSheet(); });

  /* ------------------------------------------------------------ place order */
  function showError(msg) {
    var el = $('placeError');
    el.textContent = msg;
    el.hidden = false;
    el.scrollIntoView({ block: 'center', behavior: 'smooth' });
  }

  $('placeBtn').addEventListener('click', function () {
    if (state.placing) return;
    $('placeError').hidden = true;
    var t = totals();
    var name = $('fName').value.trim();
    var phone = $('fPhone').value.replace(/[\s-]/g, '');
    var address = $('fAddress').value.trim();
    if (state.cart.length === 0) return showError('Your order is empty.');
    if (name.length < 2) return showError('Please enter your name.');
    if (!/^\+?[0-9]{10,13}$/.test(phone)) return showError('Please enter a valid mobile number (10 to 13 digits).');
    if (address.length < 5) return showError('Please enter your delivery address (block and lot).');
    var cash = null;
    if (state.pay === 'Cash') {
      cash = parseFloat($('fCash').value);
      if (isNaN(cash)) return showError('Please tell us how much you will pay the rider.');
      if (cash + 1e-9 < t.total) return showError('The amount must be at least the total of ' + money(t.total) + '.');
      if (cash > 100000) return showError('The cash amount is too large.');
    }
    var receipt = null;
    if (state.pay === 'Online') {
      if (!acctById(state.acct)) return showError('Please choose a GCash or bank account to pay to.');
      receipt = $('fReceipt').files && $('fReceipt').files[0];
      if (!receipt) return showError('Please upload a screenshot or photo of your payment receipt.');
    }
    var payload = {
      name: name, phone: phone, address: address, notes: $('fNotes').value.trim(),
      paymentMethod: state.pay, paymentAccountId: state.pay === 'Online' ? state.acct : null,
      cashAmount: cash, reference: $('fRef').value.trim(),
      lines: state.cart.map(function (l) { return { productId: l.productId, variantOptionId: l.optionId, quantity: l.qty }; })
    };
    var body = new FormData();
    body.append('__RequestVerificationToken', CND.token());
    body.append('payload', JSON.stringify(payload));
    if (receipt) body.append('receipt', receipt, receipt.name);
    state.placing = true;
    $('placeBtn').disabled = true;
    CND.api('/Order/Place', 'POST', body).then(function (r) {
      CND.store.set('cnd.lastOrder', r.token);
      state.cart = [];
      save();
      window.location.href = '/Order/Track/' + encodeURIComponent(r.token);
    }, function (er) {
      state.placing = false;
      renderCart();
      showError((er && er.message) || 'Could not place the order. Please try again.');
      loadMenu();
    });
  });

  /* ------------------------------------------------------------ boot */
  restore();
  renderCart();
  loadMenu();
  setInterval(function () { if (!document.hidden && $('checkoutSheet').hidden) loadMenu(); }, 20000);
  window.addEventListener('focus', function () { if ($('checkoutSheet').hidden) loadMenu(); });
})();
