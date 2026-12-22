// Auto-scroll ("follow") helper for the virtualized deployment-log pane.
//
// Why state lives here: whether the user was at the bottom must be known
// BEFORE a new row is appended. Measuring after the append (the old
// behaviour) fails as soon as one long line pushes the bottom out of reach.
// So we track "follow" from scroll events and only act on it afterwards.
//
// Contract with DeploymentDetail.razor:
//   init(el, dotNetRef, follow)  - attach scroll listener
//   setFollow(el, follow)        - toggle; enabling jumps to the latest row
//   onRowsAppended(el)           - call after render; scrolls only if following
//   dispose(el)                  - detach
//   downloadText(filename, text) - browser download of plain text
// When the user scrolls UP while following, follow is switched off and
// dotNetRef.OnUserScrolledUp() is invoked so the UI switch follows suit.
window.deployPortalLog = (function () {
  var states = new WeakMap();
  var TOLERANCE_PX = 48;

  function atBottom(el) {
    return el.scrollHeight - el.scrollTop - el.clientHeight <= TOLERANCE_PX;
  }

  function scrollToBottom(el) {
    if (!el) return;
    // requestAnimationFrame: let Virtualize lay out the new row first.
    requestAnimationFrame(function () {
      el.scrollTop = el.scrollHeight;
      var s = states.get(el);
      if (s) s.lastTop = el.scrollTop;
    });
  }

  function init(el, dotNetRef, follow) {
    if (!el) return;
    dispose(el);
    var s = { follow: !!follow, lastTop: el.scrollTop, ref: dotNetRef, handler: null };
    s.handler = function () {
      var top = el.scrollTop;
      var movedUp = top < s.lastTop - 2;
      s.lastTop = top;
      // Only a real upward user scroll turns follow off; content growth or
      // spacer re-layout never lowers scrollTop by itself.
      if (s.follow && movedUp && !atBottom(el)) {
        s.follow = false;
        if (s.ref) s.ref.invokeMethodAsync('OnUserScrolledUp').catch(function () { });
      }
    };
    el.addEventListener('scroll', s.handler, { passive: true });
    states.set(el, s);
    if (s.follow) scrollToBottom(el);
  }

  function setFollow(el, follow) {
    var s = el && states.get(el);
    if (!s) return;
    s.follow = !!follow;
    if (s.follow) scrollToBottom(el);
  }

  function onRowsAppended(el) {
    var s = el && states.get(el);
    if (s && s.follow) scrollToBottom(el);
  }

  function dispose(el) {
    var s = el && states.get(el);
    if (!s) return;
    el.removeEventListener('scroll', s.handler);
    s.ref = null;
    states.delete(el);
  }

  // Saves plain text as a file through a temporary object URL.
  function downloadText(filename, text) {
    var blob = new Blob([text], { type: 'text/plain;charset=utf-8' });
    var url = URL.createObjectURL(blob);
    var a = document.createElement('a');
    a.href = url;
    a.download = filename;
    a.style.display = 'none';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(function () { URL.revokeObjectURL(url); }, 0);
  }

  return {
    downloadText: downloadText,
    init: init,
    setFollow: setFollow,
    onRowsAppended: onRowsAppended,
    dispose: dispose,
    scrollToBottom: scrollToBottom
  };
})();
