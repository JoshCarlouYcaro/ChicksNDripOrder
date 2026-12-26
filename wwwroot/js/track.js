/* Chicks N' Drip - order tracking (plain ES5) */
(function () {
  'use strict';
  var app = document.getElementById('trackApp');
  if (!app) return;
  var token = app.getAttribute('data-token');
  var STEPS = ['Waiting', 'Preparing', 'OnTheWay'];
  var MSG = {
    Waiting: 'We got your order. Please wait while the shop confirms it.',
    Preparing: 'Your order is being prepared. It will be hot and fresh!',
    OnTheWay: 'Your order is on the way. Please get ready to receive it.'
  };
  var timer = null;

  function paint(status, fulfillment) {
    var finished = status === 'Completed' || status === 'Cancelled' || status === 'Voided';
    var idx = STEPS.indexOf(fulfillment);
    if (finished && status === 'Completed') idx = STEPS.length; // all steps done
    var nodes = document.querySelectorAll('#trackSteps .track-step');
    Array.prototype.forEach.call(nodes, function (n, i) {
      n.classList.remove('done', 'current');
      if (status === 'Cancelled' || status === 'Voided') return;
      if (i < idx) n.classList.add('done');
      else if (i === idx && !finished) n.classList.add('current');
    });

    var note = document.getElementById('finalNote');
    var msg = document.getElementById('trackMsg');
    if (status === 'Completed') {
      note.hidden = false;
      note.className = 'final-note delivered';
      note.textContent = 'Delivered. Enjoy your meal!';
      msg.textContent = 'Thank you for ordering from Chicks N\' Drip.';
    } else if (status === 'Cancelled' || status === 'Voided') {
      note.hidden = false;
      note.className = 'final-note cancelled';
      note.textContent = 'This order was cancelled.';
      msg.textContent = 'Sorry about that. You can place a new order anytime.';
    } else {
      note.hidden = true;
      msg.textContent = MSG[fulfillment] || MSG.Waiting;
    }
    return finished;
  }

  function poll() {
    fetch('/Order/Status/' + encodeURIComponent(token), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
      .then(function (r) { return r.ok ? r.json() : null; })
      .then(function (d) {
        if (!d) return;
        if (paint(d.status, d.fulfillment) && timer) { clearInterval(timer); timer = null; }
      })
      .catch(function () { });
  }

  var done = paint(app.getAttribute('data-status'), app.getAttribute('data-fulfillment'));
  if (!done) timer = setInterval(function () { if (!document.hidden) poll(); }, 5000);
})();
