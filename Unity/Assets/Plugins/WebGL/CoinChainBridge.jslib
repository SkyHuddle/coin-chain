mergeInto(LibraryManager.library, {
  CC_CopyText: function (ptr) {
    var text = UTF8ToString(ptr);
    window.__coinchainLastCopy = text;
    function fallback() {
      try {
        var ta = document.createElement('textarea');
        ta.value = text;
        ta.setAttribute('readonly', '');
        ta.style.position = 'fixed';
        ta.style.top = '-1000px';
        document.body.appendChild(ta);
        ta.select();
        document.execCommand('copy');
        document.body.removeChild(ta);
      } catch (e) { console.warn('CoinChain copy fallback failed', e); }
    }
    try {
      if (navigator.clipboard && window.isSecureContext) {
        navigator.clipboard.writeText(text).catch(fallback);
      } else {
        fallback();
      }
    } catch (e) { fallback(); }
  },
  CC_Vibrate: function (ptr) {
    try {
      var p = UTF8ToString(ptr).split(',').map(Number);
      window.__ccVibrations = (window.__ccVibrations || 0) + 1;
      // only after a user gesture (Chrome blocks and logs an error otherwise)
      var active = !navigator.userActivation || navigator.userActivation.hasBeenActive;
      if (navigator.vibrate && active) navigator.vibrate(p);
    } catch (e) { }
  },
  CC_DevicePixelRatio: function () {
    return Math.min(window.devicePixelRatio || 1, 3);
  },
  CC_SafeInsets: function () {
    // CSS env(safe-area-inset-*) in CSS px: "top,right,bottom,left" (viewport-fit=cover is set in the page)
    try {
      var d = document.getElementById('cc-safe');
      if (!d) {
        d = document.createElement('div');
        d.id = 'cc-safe';
        d.style.cssText = 'position:fixed;left:0;top:0;width:0;height:0;visibility:hidden;pointer-events:none;' +
          'padding-top:env(safe-area-inset-top);padding-right:env(safe-area-inset-right);padding-bottom:env(safe-area-inset-bottom);padding-left:env(safe-area-inset-left)';
        document.body.appendChild(d);
      }
      var cs = getComputedStyle(d);
      var s = [cs.paddingTop, cs.paddingRight, cs.paddingBottom, cs.paddingLeft].map(function (v) { return parseFloat(v) || 0; }).join(',');
      var len = lengthBytesUTF8(s) + 1, buf = _malloc(len);
      stringToUTF8(s, buf, len);
      return buf;
    } catch (e) { return 0; }
  },
  CC_Publish: function (ptr) {
    try { window.__coinchain = JSON.parse(UTF8ToString(ptr)); } catch (e) { }
  }
});
