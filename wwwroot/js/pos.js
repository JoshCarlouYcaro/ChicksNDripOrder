/* Chicks N' Drip - Point of sale (plain ES5) */
(function () {
  'use strict';
  var $ = function (id) { return document.getElementById(id); };
  var esc = CND.esc, money = CND.money;

  var app = $('posApp');
  var baseTitle = document.title;

  var state = {
    menu: null,
    cat: 0,
    cart: [],
    type: 'Dine-In',
    pay: 'Cash',
    soldMode: false,
    pick: null,
    pickOpt: null,
    pickQty: 1,
    mode: 'manual',
    view: 'active',
    posting: false,
    alertsOn: CND.store.get('cnd.alerts') !== 'off',
    latestId: null,
    waiting: 0,
    orders: [],
    audioCtx: null,
    receiptOpen: false
  };

  function round2(x) { return Math.round((x + 1e-9) * 100) / 100; }

  /* ================================================================ menu */
  function loadMenu() {
    return CND.api('/Pos/Menu').then(function (m) {
      state.menu = m;
      renderMenu();
      renderCart();
    }, function (e) {
      if (!e || e.handled) return;
      $('menuBody').innerHTML = '<div class="empty">Could not load the menu. ' + esc(e.message || '') + '</div>';
    });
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

  function poolQtyFor(key) {
    var all = allProducts();
    for (var i = 0; i < all.length; i++) if (all[i].poolKey === key) return all[i].poolQty;
    return 0;
  }

  function usedPieces(key) {
    var n = 0;
    state.cart.forEach(function (l) { if (l.poolKey === key) n += l.pieces * l.qty; });
    return n;
  }

  function remainingFor(p) {
    return poolQtyFor(p.poolKey) - usedPieces(p.poolKey);
  }

  function cartQtyOf(productId) {
    var n = 0;
    state.cart.forEach(function (l) { if (l.productId === productId) n += l.qty; });
    return n;
  }

  function renderMenu() {
    var tabs = $('catTabs');
    var body = $('menuBody');
    var cats = state.menu ? state.menu.categories : [];
    if (cats.length === 0) {
      tabs.innerHTML = '';
      body.innerHTML = '<div class="empty">No menu items available yet. Ask the Admin to add categories and products.</div>';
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
    var disabled = !state.soldMode && (p.status === 'na' || p.status === 'out');
    var badges = '';
    if (p.isTest) badges += '<span class="badge badge-test">TEST</span>';
    if (p.status === 'na') badges += '<span class="badge badge-danger">Not available</span>';
    else if (p.status === 'out') badges += '<span class="badge badge-danger">Out of stock</span>';
    else if (p.status === 'low') badges += '<span class="badge badge-warn">' + p.left + ' left</span>';
    else badges += '<span class="badge">' + p.left + ' left</span>';
    var q = cartQtyOf(p.id);
    var img = p.image
      ? '<img class="pcard-img" src="' + esc(p.image) + '" alt="" loading="lazy">'
      : '<div class="pcard-tile">' + esc(p.initials) + '</div>';
    var title;
    if (p.flavor) title = '<div class="pcard-name">' + esc(p.name) + '</div><div class="pcard-flavor">' + esc(p.flavor) + '</div>';
    else title = '<div class="pcard-flavor">' + esc(p.name) + '</div>';
    var price = (p.hasOptions ? 'From ' : '') + money(p.price);
    var hint = '';
    if (state.soldMode) hint = '<div class="pcard-hint">' + (p.status === 'na' ? 'Tap to make Available' : 'Tap to mark Sold out') + '</div>';
    return '<button type="button" class="pcard" data-pid="' + p.id + '"' + (disabled ? ' disabled' : '') + '>' +
      img + '<div class="pcard-badges">' + badges + '</div>' + (q > 0 && !state.soldMode ? '<span class="qty-pill">' + q + '</span>' : '') +
      '<div class="pcard-body">' + title + '<div class="pcard-price">' + price + '</div>' + hint + '</div></button>';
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
    if (state.soldMode) {
      CND.api('/Pos/ToggleAvailability', 'POST', { productId: p.id }).then(function (r) {
        CND.toast(p.label + (r.isAvailable ? ' is available again' : ' marked as sold out'));
        loadMenu();
      }, function (er) { CND.toast(er.message || 'Could not update'); });
      return;
    }
    if (p.hasOptions) openPicker(p);
    else addToCart(p, null, 1);
  });

  $('soldBtn').addEventListener('click', function () {
    state.soldMode = !state.soldMode;
    $('soldBanner').hidden = !state.soldMode;
    $('soldBtn').classList.toggle('btn-red', state.soldMode);
    renderMenu();
  });

  /* ================================================================ size picker */
  function openPicker(p) {
    state.pick = p;
    state.pickQty = 1;
    state.pickOpt = null;
    var rem = remainingFor(p);
    for (var i = 0; i < p.options.length; i++) {
      var o = p.options[i];
      if (o.ok && rem >= o.pieces) { state.pickOpt = o.id; break; }
    }
    $('sizeTitle').textContent = p.label;
    renderPicker();
    CND.openModal($('sizeModal'));
  }

  function pickedOption() {
    var p = state.pick;
    if (!p) return null;
    for (var i = 0; i < p.options.length; i++) if (p.options[i].id === state.pickOpt) return p.options[i];
    return null;
  }

  function renderPicker() {
    var p = findProduct(state.pick.id) || state.pick;
    state.pick = p;
    var rem = remainingFor(p);
    var html = '';
    p.options.forEach(function (o) {
      var dis = !o.ok || rem < o.pieces;
      var sel = o.id === state.pickOpt;
      html += '<label class="size-opt' + (sel ? ' sel' : '') + (dis ? ' dis' : '') + '">' +
        '<input type="radio" name="sizeopt" value="' + o.id + '"' + (sel ? ' checked' : '') + (dis ? ' disabled' : '') + '>' +
        '<span class="lbl">' + esc(o.label) + '</span><span class="pr">' + money(o.price) + '</span></label>';
    });
    $('sizeOptions').innerHTML = html;
    var opt = pickedOption();
    var max = opt ? Math.max(0, Math.floor(rem / opt.pieces)) : 0;
    if (state.pickQty > max) state.pickQty = Math.max(1, max);
    $('sizeQty').textContent = state.pickQty;
    var add = $('sizeAdd');
    if (opt && max >= 1) {
      add.disabled = false;
      add.textContent = 'Add ' + money(opt.price * state.pickQty);
    } else {
      add.disabled = true;
      add.textContent = 'Not enough stock';
    }
  }

  $('sizeOptions').addEventListener('change', function (e) {
    if (e.target && e.target.name === 'sizeopt') {
      state.pickOpt = parseInt(e.target.value, 10);
      state.pickQty = 1;
      renderPicker();
    }
  });
  $('sizeMinus').addEventListener('click', function () { if (state.pickQty > 1) { state.pickQty--; renderPicker(); } });
  $('sizePlus').addEventListener('click', function () {
    var opt = pickedOption();
    if (!opt) return;
    var max = Math.floor(remainingFor(state.pick) / opt.pieces);
    if (state.pickQty < max) { state.pickQty++; renderPicker(); } else CND.toast('No more stock for this size');
  });
  $('sizeAdd').addEventListener('click', function () {
    var opt = pickedOption();
    if (!opt) return;
    if (addToCart(state.pick, opt, state.pickQty)) CND.closeModal($('sizeModal'));
  });

  /* ================================================================ cart */
  function addToCart(p, opt, qty) {
    var pieces = opt ? opt.pieces : p.pieces;
    var rem = remainingFor(p);
    if (pieces * qty > rem) {
      CND.toast('Not enough stock for ' + p.label);
      return false;
    }
    var optId = opt ? opt.id : null;
    var line = null;
    state.cart.forEach(function (l) { if (l.productId === p.id && l.optionId === optId) line = l; });
    if (line) line.qty += qty;
    else state.cart.push({
      productId: p.id, optionId: optId, name: p.name, flavor: p.flavor || '', label: p.label,
      size: opt ? opt.label : '', unitPrice: opt ? opt.price : p.price, pieces: pieces, poolKey: p.poolKey, qty: qty
    });
    renderMenu();
    renderCart();
    return true;
  }

  function totals() {
    var sub = 0;
    state.cart.forEach(function (l) { sub += l.unitPrice * l.qty; });
    sub = round2(sub);
    var disc = $('discountSel').value;
    var d = disc === 'None' ? 0 : round2(sub * 0.2);
    var fee = round2(Math.max(0, parseFloat($('feeInput').value) || 0));
    return { sub: sub, disc: d, fee: fee, total: round2(sub - d + fee), count: state.cart.reduce(function (a, l) { return a + l.qty; }, 0) };
  }

  function renderCart() {
    var box = $('cartLines');
    if (state.cart.length === 0) {
      box.innerHTML = '<div class="cart-empty">Tap a product to start an order.</div>';
    } else {
      var html = '';
      state.cart.forEach(function (l, i) {
        var sub = [];
        if (l.size) sub.push(esc(l.size));
        sub.push(money(l.unitPrice) + ' each');
        html += '<div class="cart-line"><div><div class="nm">' + esc(l.name) + (l.flavor ? ' - ' + esc(l.flavor) : '') + '</div>' +
          '<div class="sub">' + sub.join(' | ') + '</div></div><div class="lt">' + money(l.unitPrice * l.qty) + '</div>' +
          '<div class="qty-ctl"><button type="button" data-act="minus" data-i="' + i + '" aria-label="Less">-</button><span class="q">' + l.qty +
          '</span><button type="button" data-act="plus" data-i="' + i + '" aria-label="More">+</button></div>' +
          '<div style="text-align:right"><button type="button" class="btn btn-ghost-danger btn-sm" data-act="del" data-i="' + i + '"><span class="material-symbols-outlined" style="font-size:18px">close</span> Remove</button></div></div>';
      });
      box.innerHTML = html;
    }
    var t = totals();
    $('sumSub').textContent = money(t.sub);
    $('rowDisc').hidden = t.disc <= 0;
    $('sumDisc').textContent = '-' + money(t.disc);
    $('rowFee').hidden = t.fee <= 0;
    $('sumFee').textContent = money(t.fee);
    $('sumTotal').textContent = money(t.total);
    $('barCount').textContent = t.count;
    $('barTotal').textContent = money(t.total);
    $('cashBox').hidden = state.pay !== 'Cash';
    $('bankBox').hidden = state.pay !== 'Online Bank';

    var change = $('changeLine');
    var valid = state.cart.length > 0;
    if (state.pay === 'Cash') {
      var recv = parseFloat($('cashInput').value);
      if (isNaN(recv)) { change.textContent = ''; valid = false; }
      else if (recv + 1e-9 < t.total) { change.innerHTML = '<span class="neg-text">Short by ' + money(t.total - recv) + '</span>'; valid = false; }
      else change.innerHTML = '<span class="pos-text">Change: ' + money(recv - t.total) + '</span>';
    } else {
      change.textContent = '';
      if (state.pay === 'Online Bank' && !$('bankInput').value.trim()) valid = false;
    }
    $('checkoutBtn').disabled = !valid || state.posting;
  }

  $('cartLines').addEventListener('click', function (e) {
    var b = e.target.closest('[data-act]');
    if (!b) return;
    var i = parseInt(b.getAttribute('data-i'), 10);
    var l = state.cart[i];
    if (!l) return;
    var act = b.getAttribute('data-act');
    if (act === 'del') state.cart.splice(i, 1);
    else if (act === 'minus') { l.qty--; if (l.qty < 1) state.cart.splice(i, 1); }
    else if (act === 'plus') {
      var p = findProduct(l.productId);
      var rem = p ? remainingFor(p) : 0;
      if (l.pieces > rem) { CND.toast('No more stock for ' + l.label); return; }
      l.qty++;
    }
    renderMenu();
    renderCart();
  });

  $('clearCart').addEventListener('click', function () {
    state.cart = [];
    $('cashInput').value = '';
    renderMenu();
    renderCart();
  });

  $('typeSeg').addEventListener('click', function (e) {
    var b = e.target.closest('[data-type]');
    if (!b) return;
    state.type = b.getAttribute('data-type');
    Array.prototype.forEach.call($('typeSeg').children, function (c) { c.classList.toggle('active', c === b); });
  });

  $('paySeg').addEventListener('click', function (e) {
    var b = e.target.closest('[data-pay]');
    if (!b) return;
    state.pay = b.getAttribute('data-pay');
    Array.prototype.forEach.call($('paySeg').children, function (c) { c.classList.toggle('active', c === b); });
    renderCart();
  });

  $('quickCash').addEventListener('click', function (e) {
    var b = e.target.closest('[data-cash]');
    if (!b) return;
    var v = b.getAttribute('data-cash');
    $('cashInput').value = v === 'exact' ? totals().total.toFixed(2) : v;
    renderCart();
  });

  ['discountSel', 'feeInput', 'cashInput', 'bankInput'].forEach(function (id) {
    $(id).addEventListener('input', renderCart);
    $(id).addEventListener('change', renderCart);
  });

  $('openCart').addEventListener('click', function () { $('cartPane').classList.add('open'); });
  $('closeCart').addEventListener('click', function () { $('cartPane').classList.remove('open'); });

  /* ================================================================ checkout + receipt */
  $('checkoutBtn').addEventListener('click', function () {
    if (state.posting) return;
    var t = totals();
    var body = {
      orderType: state.type,
      discount: $('discountSel').value,
      deliveryFee: t.fee,
      paymentMethod: state.pay,
      bankName: state.pay === 'Online Bank' ? $('bankInput').value.trim() : null,
      cashReceived: state.pay === 'Cash' ? parseFloat($('cashInput').value) : null,
      lines: state.cart.map(function (l) { return { productId: l.productId, variantOptionId: l.optionId, quantity: l.qty }; })
    };
    state.posting = true;
    $('cartError').hidden = true;
    renderCart();
    CND.api('/Pos/Checkout', 'POST', body).then(function (r) {
      state.posting = false;
      showReceipt(r.receipt);
      loadMenu();
    }, function (er) {
      state.posting = false;
      if (er && er.handled) return;
      $('cartError').textContent = (er && er.message) || 'Could not complete the order.';
      $('cartError').hidden = false;
      renderCart();
      loadMenu();
    });
  });

  function showReceipt(r) {
    var h = '<div class="rc-center"><h3>' + esc(r.shop) + '</h3><div>Order ' + esc(r.orderNumber) + '</div><div>' + esc(r.date) + '</div></div><hr>';
    if (r.isTest) h += '<div class="rc-test">TEST ORDER</div>';
    h += '<div class="rc-row"><span>Cashier</span><span>' + esc(r.cashier) + '</span></div>';
    h += '<div class="rc-row"><span>Type</span><span>' + esc(r.orderType) + '</span></div><hr>';
    r.lines.forEach(function (l) {
      h += '<div class="rc-line">' + esc(l.name) + (l.size ? ' (' + esc(l.size) + ')' : '') + '</div>';
      h += '<div class="rc-row"><span>' + l.qty + ' x ' + money(l.unitPrice) + '</span><span>' + money(l.subtotal) + '</span></div>';
    });
    h += '<hr><div class="rc-row"><span>Subtotal</span><span>' + money(r.subtotal) + '</span></div>';
    if (r.discount > 0) h += '<div class="rc-row"><span>Discount (' + esc(r.discountType) + ' 20%)</span><span>-' + money(r.discount) + '</span></div>';
    if (r.deliveryFee > 0) h += '<div class="rc-row"><span>Delivery fee</span><span>' + money(r.deliveryFee) + '</span></div>';
    h += '<div class="rc-row"><strong>TOTAL</strong><strong>' + money(r.total) + '</strong></div><hr>';
    h += '<div class="rc-row"><span>Payment</span><span>' + esc(r.paymentMethod) + (r.bankName ? ' - ' + esc(r.bankName) : '') + '</span></div>';
    if (r.paymentMethod === 'Cash') {
      h += '<div class="rc-row"><span>Cash</span><span>' + money(r.cash) + '</span></div>';
      h += '<div class="rc-row"><span>Change</span><span>' + money(r.change) + '</span></div>';
    }
    h += '<hr><div class="rc-center">Thank you! Come again.</div>';
    $('receiptBody').innerHTML = h;
    state.receiptOpen = true;
    CND.openModal($('receiptModal'));
  }

  $('printBtn').addEventListener('click', function () { window.print(); });
  $('newOrderBtn').addEventListener('click', function () {
    CND.closeModal($('receiptModal'));
    state.receiptOpen = false;
    state.cart = [];
    $('cashInput').value = '';
    $('feeInput').value = '';
    $('bankInput').value = '';
    $('discountSel').value = 'None';
    $('cartPane').classList.remove('open');
    renderMenu();
    renderCart();
  });

  /* ================================================================ mode tabs */
  function switchMode(mode) {
    state.mode = mode;
    $('tabManual').classList.toggle('active', mode === 'manual');
    $('tabOnline').classList.toggle('active', mode === 'online');
    $('manualView').hidden = mode !== 'manual';
    $('mobileCartbar').hidden = mode !== 'manual';
    $('onlineView').hidden = mode !== 'online';
    $('soldBtn').hidden = mode !== 'manual';
    if (mode === 'online') { pollOnline(); }
    try {
      var url = mode === 'online' ? '/Pos?tab=online' : '/Pos';
      window.history.replaceState(null, '', url);
    } catch (e) { }
  }
  $('tabManual').addEventListener('click', function () { switchMode('manual'); });
  $('tabOnline').addEventListener('click', function () { switchMode('online'); $('newOrderBanner').hidden = true; });
  $('bannerOpen').addEventListener('click', function () { switchMode('online'); $('newOrderBanner').hidden = true; });

  /* ================================================================ online orders */
  var FSTEPS = [['Waiting', 'Waiting'], ['Preparing', 'Preparing'], ['OnTheWay', 'On the way'], ['Delivered', 'Delivered']];

  function fIndex(f) { for (var i = 0; i < FSTEPS.length; i++) if (FSTEPS[i][0] === f) return i; return 0; }

  function paymentLine(o) {
    if (o.paymentMethod === 'Cash') {
      if (o.change > 0) return 'Cash: customer pays ' + money(o.cashTendered) + ', bring change ' + money(o.change);
      return 'Cash: exact amount ' + money(o.total);
    }
    var line = esc(o.paymentMethod) + (o.bankName ? ' - ' + esc(o.bankName) : '') + (o.reference ? ' - Ref: ' + esc(o.reference) : '');
    if (o.receipt) line += ' <a class="btn btn-secondary btn-sm" href="' + esc(o.receipt) + '" target="_blank" rel="noopener"><span class="material-symbols-outlined" style="font-size:18px">receipt_long</span> View receipt</a>';
    else line += ' - no receipt uploaded';
    return line;
  }

  function orderCard(o, finished) {
    var cls = 'ocard' + (!finished && o.fulfillment === 'Waiting' ? ' waiting' : '');
    var badge;
    if (o.status === 'Completed') badge = '<span class="badge badge-ok">Delivered</span>';
    else if (o.status === 'Cancelled') badge = '<span class="badge badge-danger">Cancelled</span>';
    else if (o.fulfillment === 'Waiting') badge = '<span class="badge badge-warn">Waiting</span>';
    else if (o.fulfillment === 'Preparing') badge = '<span class="badge badge-online">Preparing</span>';
    else badge = '<span class="badge badge-online">On the way</span>';
    var h = '<div class="' + cls + '"><div class="ocard-head"><span class="no">' + esc(o.number) + '</span>' +
      (o.isTest ? '<span class="badge badge-test">TEST</span>' : '') + badge +
      '<span class="spacer"></span><span class="small muted">' + esc(o.createdAt.substring(11)) + ' | ' + o.minutesAgo + ' min ago</span></div>';
    h += '<div><strong>' + esc(o.customerName) + '</strong><br>' +
      '<a href="tel:' + esc(o.phone) + '"><span class="material-symbols-outlined" style="font-size:18px">call</span> ' + esc(o.phone) + '</a></div>';
    h += '<div><span class="material-symbols-outlined" style="font-size:18px">location_on</span> ' + esc(o.address) + '</div>';
    if (o.notes) h += '<div class="small"><span class="material-symbols-outlined" style="font-size:18px">sticky_note_2</span> ' + esc(o.notes) + '</div>';
    h += '<div class="items">';
    o.items.forEach(function (i) {
      h += '<div>' + i.qty + ' x ' + esc(i.name) + (i.size ? ' (' + esc(i.size) + ')' : '') + '</div>';
    });
    h += '</div>';
    h += '<div class="sum-row"><span>Delivery fee</span><span>' + money(o.deliveryFee) + '</span></div>';
    h += '<div class="sum-row total" style="font-size:18px"><span>Total</span><span>' + money(o.total) + '</span></div>';
    h += '<div class="small"><strong>' + paymentLine(o) + '</strong></div>';
    if (!finished) {
      var cur = fIndex(o.fulfillment);
      h += '<div class="steps4">';
      FSTEPS.forEach(function (s, i) {
        var c = 'step-btn' + (i === cur ? ' current' : (i < cur ? ' done' : ''));
        h += '<button type="button" class="' + c + '" data-oid="' + o.id + '" data-st="' + s[0] + '" data-no="' + esc(o.number) + '">' + s[1] + '</button>';
      });
      h += '</div>';
      h += '<button type="button" class="btn btn-ghost-danger btn-sm" data-cancel="' + o.id + '" data-no="' + esc(o.number) + '">Cancel order</button>';
    }
    return h + '</div>';
  }

  function renderOrders() {
    var grid = $('ooGrid');
    if (!state.orders.length) {
      grid.innerHTML = '<div class="empty" style="grid-column:1/-1">' + (state.view === 'active' ? 'No online orders in progress.' : 'No finished online orders today.') + '</div>';
      return;
    }
    grid.innerHTML = state.orders.map(function (o) { return orderCard(o, state.view === 'done'); }).join('');
  }

  $('viewActive').addEventListener('click', function () { setView('active'); });
  $('viewDone').addEventListener('click', function () { setView('done'); });
  function setView(v) {
    state.view = v;
    $('viewActive').classList.toggle('active', v === 'active');
    $('viewDone').classList.toggle('active', v === 'done');
    state.orders = [];
    renderOrders();
    pollOnline();
  }

  $('ooGrid').addEventListener('click', function (e) {
    var st = e.target.closest('[data-st]');
    if (st) {
      var status = st.getAttribute('data-st');
      var oid = parseInt(st.getAttribute('data-oid'), 10);
      if (status === 'Delivered' && !window.confirm('Mark order ' + st.getAttribute('data-no') + ' as delivered? This records the sale.')) return;
      sendStatus(oid, status);
      return;
    }
    var c = e.target.closest('[data-cancel]');
    if (c) {
      if (!window.confirm('Cancel order ' + c.getAttribute('data-no') + '? The stock will be returned.')) return;
      sendStatus(parseInt(c.getAttribute('data-cancel'), 10), 'Cancelled');
    }
  });

  function sendStatus(orderId, status) {
    CND.api('/Pos/SetOnlineStatus', 'POST', { orderId: orderId, status: status }).then(function () {
      pollOnline();
      if (status === 'Delivered' || status === 'Cancelled') loadMenu();
    }, function (er) {
      CND.toast((er && er.message) || 'Could not update the order');
      pollOnline();
    });
  }

  var polling = false;
  function pollOnline() {
    if (polling) return;
    polling = true;
    var view = state.mode === 'online' ? state.view : 'counts';
    CND.api('/Pos/OnlineOrders?view=' + view).then(function (r) {
      polling = false;
      applyCounts(r);
      if (state.mode === 'online' && r.orders) {
        state.orders = r.orders;
        renderOrders();
      }
    }, function () { polling = false; });
  }

  function applyCounts(r) {
    var c = r.counts;
    state.waiting = c.waiting;
    $('cWaiting').textContent = c.waiting;
    $('cPreparing').textContent = c.preparing;
    $('cOnTheWay').textContent = c.onTheWay;
    var badge = $('onlineBadge');
    badge.textContent = c.waiting;
    badge.hidden = c.waiting <= 0;
    document.title = (c.waiting > 0 ? '(' + c.waiting + ') ' : '') + baseTitle;

    if (state.latestId === null) {
      state.latestId = r.latestId;
    } else if (r.latestId > state.latestId) {
      state.latestId = r.latestId;
      newOrderAlert();
    }
  }

  setInterval(function () { if (!document.hidden) pollOnline(); }, 5000);

  /* ================================================================ alerts */
  function unlockAudio() {
    try {
      if (!state.audioCtx) {
        var AC = window.AudioContext || window.webkitAudioContext;
        if (AC) state.audioCtx = new AC();
      }
      if (state.audioCtx && state.audioCtx.state === 'suspended') state.audioCtx.resume();
    } catch (e) { }
  }
  document.addEventListener('click', unlockAudio);
  document.addEventListener('touchstart', unlockAudio);

  function beep() {
    if (!state.alertsOn || !state.audioCtx) return;
    try {
      var ctx = state.audioCtx;
      var freqs = [880, 1100, 1320];
      freqs.forEach(function (f, i) {
        var osc = ctx.createOscillator();
        var gain = ctx.createGain();
        osc.type = 'sine';
        osc.frequency.value = f;
        var t0 = ctx.currentTime + i * 0.22;
        gain.gain.setValueAtTime(0.0001, t0);
        gain.gain.exponentialRampToValueAtTime(0.4, t0 + 0.03);
        gain.gain.exponentialRampToValueAtTime(0.0001, t0 + 0.2);
        osc.connect(gain);
        gain.connect(ctx.destination);
        osc.start(t0);
        osc.stop(t0 + 0.22);
      });
    } catch (e) { }
  }

  function newOrderAlert() {
    if (state.mode !== 'online') $('newOrderBanner').hidden = false;
    if (!state.alertsOn) return;
    beep();
    try { if (navigator.vibrate) navigator.vibrate([250, 120, 250, 120, 250]); } catch (e) { }
  }

  setInterval(function () {
    if (state.alertsOn && state.waiting > 0 && !document.hidden) beep();
  }, 20000);

  function paintBell() {
    $('bellIcon').textContent = state.alertsOn ? 'notifications_active' : 'notifications_off';
    $('bellBtn').title = state.alertsOn ? 'Alerts on' : 'Alerts off';
  }

  function b64ToBytes(b64) {
    var pad = '='.repeat((4 - b64.length % 4) % 4);
    var raw = window.atob((b64 + pad).replace(/-/g, '+').replace(/_/g, '/'));
    var out = new Uint8Array(raw.length);
    for (var i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
    return out;
  }

  function syncPush(askPermission) {
    if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) {
      if (askPermission) CND.toast('Phone notifications are not supported here. Sound alerts still work.');
      return Promise.resolve();
    }
    var permission = askPermission ? Notification.requestPermission() : Promise.resolve(Notification.permission);
    return permission.then(function (perm) {
      if (perm !== 'granted') {
        if (askPermission) CND.toast('Notifications are blocked. Allow them in the browser settings.');
        return null;
      }
      return navigator.serviceWorker.register('/sw.js').then(function () { return navigator.serviceWorker.ready; })
        .then(function (reg) {
          return CND.api('/Pos/PushKey').then(function (k) {
            return reg.pushManager.getSubscription().then(function (sub) {
              return sub || reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64ToBytes(k.key) });
            });
          });
        })
        .then(function (sub) {
          var j = sub.toJSON();
          return CND.api('/Pos/Subscribe', 'POST', { endpoint: j.endpoint, keys: { p256dh: j.keys.p256dh, auth: j.keys.auth } });
        })
        .then(function () { if (askPermission) CND.toast('Phone alerts are on'); });
    }).catch(function () { if (askPermission) CND.toast('Could not turn on phone notifications'); });
  }

  function dropPush() {
    if (!('serviceWorker' in navigator)) return;
    navigator.serviceWorker.getRegistration('/sw.js').then(function (reg) {
      if (!reg) return;
      return reg.pushManager.getSubscription().then(function (sub) {
        if (!sub) return;
        var ep = sub.endpoint;
        return sub.unsubscribe().then(function () { return CND.api('/Pos/Unsubscribe', 'POST', { endpoint: ep, keys: null }); });
      });
    }).catch(function () { });
  }

  $('bellBtn').addEventListener('click', function () {
    unlockAudio();
    state.alertsOn = !state.alertsOn;
    CND.store.set('cnd.alerts', state.alertsOn ? 'on' : 'off');
    paintBell();
    if (state.alertsOn) { beep(); syncPush(true); CND.toast('Alerts on'); }
    else { dropPush(); CND.toast('Alerts off'); }
  });

  /* ================================================================ boot */
  paintBell();
  switchMode(app.getAttribute('data-tab') === 'online' ? 'online' : 'manual');
  loadMenu();
  pollOnline();
  if (state.alertsOn && window.Notification && Notification.permission === 'granted') syncPush(false);

  setInterval(function () { if (state.mode === 'manual' && !document.hidden && !state.receiptOpen) loadMenu(); }, 15000);
  window.addEventListener('focus', function () { if (state.mode === 'manual' && !state.receiptOpen) loadMenu(); });
})();
