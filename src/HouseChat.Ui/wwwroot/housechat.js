// Small behaviours the server-rendered pages can't express in markup (navigation, the composer's Enter key,
// live chat scrolling).
//
// 1. Back (a[data-back]): go to the previous page in this tab's history when that page is on this
//    site, like a phone's back button. With no such history (a link opened from WhatsApp), the
//    link's href is followed instead: the page's logical parent.
// 2. Switching tabs or topics inside a page (a[data-replace]): replace the current history entry
//    rather than adding one, so back leaves the page section in one step instead of replaying
//    every tab the reader looked at.
//
// Capture phase, so these run before Blazor's own link handling.
(function () {
    function plainClick(e) {
        return e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey;
    }

    function hasSameSiteHistory() {
        var nav = window.navigation;
        // The Navigation API only lists same-origin entries, so index > 0 means the previous page is ours.
        return !!(nav && nav.currentEntry && nav.currentEntry.index > 0);
    }

    // 4. Dropdown menus built on <details> (the city picker): close on a click outside or Escape.
    document.addEventListener('click', function (e) {
        document.querySelectorAll('details.hc-city[open]').forEach(function (d) {
            if (!d.contains(e.target)) d.removeAttribute('open');
        });
    });
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') document.querySelectorAll('details.hc-city[open]').forEach(function (d) { d.removeAttribute('open'); });
    });

    // 3. Photo carousel arrows: scroll the track by one slide (swiping needs no script).
    document.addEventListener('click', function (e) {
        var btn = e.target.closest('[data-carousel]');
        if (!btn) return;
        var track = btn.closest('.hc-carousel').querySelector('.hc-carousel-track');
        var step = track.clientWidth * Number(btn.getAttribute('data-carousel'));
        var atEnd = track.scrollLeft + track.clientWidth >= track.scrollWidth - 2;
        var atStart = track.scrollLeft <= 2;
        if (step > 0 && atEnd) track.scrollTo({ left: 0, behavior: 'smooth' });
        else if (step < 0 && atStart) track.scrollTo({ left: track.scrollWidth, behavior: 'smooth' });
        else track.scrollBy({ left: step, behavior: 'smooth' });
    });

    document.addEventListener('click', function (e) {
        if (!plainClick(e)) return;
        var back = e.target.closest('a[data-back]');
        if (back) {
            if (hasSameSiteHistory()) {
                e.preventDefault();
                e.stopPropagation();
                history.back();
            }
            return;
        }
        var replace = e.target.closest('a[data-replace]');
        if (replace && window.Blazor && typeof window.Blazor.navigateTo === 'function') {
            e.preventDefault();
            e.stopPropagation();
            window.Blazor.navigateTo(replace.getAttribute('href'), { replaceHistoryEntry: true });
        }
    }, true);

    // 7. Invite/share button (button[data-share]): the system share dialog where the browser has one
    //    (phones, Safari, Edge), otherwise copy the link.
    document.addEventListener('click', function (e) {
        var btn = e.target.closest('button[data-share]');
        if (!btn) return;
        var url = new URL(btn.getAttribute('data-share'), location.origin).href;
        var title = btn.getAttribute('data-share-title') || document.title;
        var data = { title: title, text: 'Join the discussion about ' + title + ' on HouseChat', url: url };
        function copy() {
            if (!navigator.clipboard) { window.prompt('Copy this link', url); return; }
            navigator.clipboard.writeText(url).then(function () {
                var old = btn.getAttribute('aria-label');
                btn.setAttribute('aria-label', 'Link copied'); btn.title = 'Link copied';
                setTimeout(function () { btn.setAttribute('aria-label', old); btn.removeAttribute('title'); }, 2000);
            });
        }
        if (navigator.share && (!navigator.canShare || navigator.canShare(data))) {
            navigator.share(data).catch(function (err) { if (err && err.name !== 'AbortError') copy(); });
        } else copy();
    });

    // 6. Composer: Enter sends on a desktop (a real keyboard); Shift+Enter, and Enter on a phone, add a new line.
    document.addEventListener('keydown', function (e) {
        var box = e.target && e.target.closest && e.target.closest('textarea[data-enter-send]');
        if (!box || e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
        if (!window.matchMedia('(hover: hover) and (pointer: fine)').matches) return;
        e.preventDefault();
        var send = box.closest('.hc-composer') && box.closest('.hc-composer').querySelector('[data-send]');
        if (!send) return;
        // Typed quickly, the server may not have enabled the button yet: give it a moment rather than dropping the Enter.
        var tries = 0;
        (function trySend() {
            if (!send.disabled) send.click();
            else if (box.value.trim() && ++tries < 10) setTimeout(trySend, 100);
        })();
    });

    // 7. Live chat scrolling (ChatRoom). The scroller is column-reverse, so scrollTop is 0 at the newest message and
    //    negative above it. The chat asks whether the reader is at the bottom before adding a message, and hears when
    //    they scroll back down so it can hide its "New messages" pill.
    var watched = new WeakMap();
    // Topic tabs: scroll the bar (not the page) so the open tab is fully visible. Runs on load, after enhanced navigation,
    // and shortly after a tab is tapped (the router swaps the page in a moment later).
    function revealTab() {
        var bar = document.querySelector('.hc-strip');
        var tab = bar && bar.querySelector('[aria-current="page"]');
        if (!tab) return;
        var left = tab.offsetLeft - 16, right = tab.offsetLeft + tab.offsetWidth + 16;
        if (left < bar.scrollLeft) bar.scrollLeft = Math.max(0, left);
        else if (right > bar.scrollLeft + bar.clientWidth) bar.scrollLeft = right - bar.clientWidth;
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', revealTab); else revealTab();
    window.addEventListener('load', revealTab);
    document.addEventListener('click', function (e) {
        if (e.target.closest && e.target.closest('.hc-tab')) { setTimeout(revealTab, 80); setTimeout(revealTab, 400); }
    });
    var waitBlazor = setInterval(function () {
        if (window.Blazor && Blazor.addEventListener) { clearInterval(waitBlazor); Blazor.addEventListener('enhancedload', revealTab); }
    }, 200);
    setTimeout(function () { clearInterval(waitBlazor); }, 10000);

    window.hcChat = {
        atBottom: function (el) { return !el || Math.abs(el.scrollTop) < 48; },
        toBottom: function (el) { if (el) el.scrollTo({ top: 0, behavior: 'smooth' }); },
        watch: function (el, dotnet) {
            if (!el || watched.has(el)) return;
            var was = true;
            var onScroll = function () {
                var now = Math.abs(el.scrollTop) < 48;
                if (now && !was) dotnet.invokeMethodAsync('ReachedBottom').catch(function () { });
                was = now;
            };
            el.addEventListener('scroll', onScroll, { passive: true });
            watched.set(el, onScroll);
        },
        unwatch: function (el) {
            var fn = el && watched.get(el);
            if (fn) { el.removeEventListener('scroll', fn); watched.delete(el); }
        },
    };

    // 5. Sign in with Google (the /signin page). Firebase signs in in the browser; the server only
    //    receives the resulting ID token, verifies it and sets its own cookie. The Firebase SDK is
    //    loaded only on this page, and only when the button is clicked.
    var FIREBASE = 'https://www.gstatic.com/firebasejs/10.12.2/';
    document.addEventListener('click', async function (e) {
        var btn = e.target.closest('#hc-google-signin');
        if (!btn) return;
        var error = document.querySelector('.hc-signin-error');
        btn.disabled = true;
        if (error) error.hidden = true;
        try {
            var app = await import(FIREBASE + 'firebase-app.js');
            var auth = await import(FIREBASE + 'firebase-auth.js');
            var fb = app.getApps().length ? app.getApp() : app.initializeApp({
                apiKey: btn.dataset.apiKey, authDomain: btn.dataset.authDomain, projectId: btn.dataset.projectId,
            });
            var cred = await auth.signInWithPopup(auth.getAuth(fb), new auth.GoogleAuthProvider());
            var token = await cred.user.getIdToken();
            var res = await fetch('/auth/session', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', 'X-HouseChat': '1' },
                body: JSON.stringify({ idToken: token }),
            });
            if (!res.ok) throw new Error('The server could not verify the sign-in (' + res.status + ').');
            await auth.signOut(auth.getAuth(fb)); // the server cookie is the session from here on
            location.assign(btn.dataset.return || '/');
        } catch (err) {
            if (error) {
                error.textContent = err && err.code === 'auth/popup-closed-by-user'
                    ? 'The sign-in window was closed. Try again.'
                    : 'Sign-in didn’t work. ' + (err && err.message ? err.message : '');
                error.hidden = false;
            }
            btn.disabled = false;
        }
    });
})();

// Account menu (<details>): close it on a click outside or on Escape.
document.addEventListener('click', e => {
    document.querySelectorAll('details.hc-account-menu[open]').forEach(d => { if (!d.contains(e.target)) d.open = false; });
});
document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    document.querySelectorAll('details.hc-account-menu[open]').forEach(d => { d.open = false; d.querySelector('summary')?.focus(); });
});

// Light / dark: the sun / moon button by the account menu. With no choice stored the page follows the device; a choice
// is kept on this device as hc-theme (App.razor applies it before the page paints). Picking what the device already
// shows clears the choice, so the page goes back to following the device.
(function () {
    var root = document.documentElement, deviceDark = window.matchMedia('(prefers-color-scheme: dark)');
    function device() { return deviceDark.matches ? 'dark' : 'light'; }
    function stored() {
        try { var t = localStorage.getItem('hc-theme'); return t === 'light' || t === 'dark' ? t : null; } catch (e) { return null; }
    }
    function labels() {
        var label = (root.dataset.theme || device()) === 'dark' ? 'Switch to light mode' : 'Switch to dark mode';
        document.querySelectorAll('[data-hc-theme-toggle]').forEach(function (b) { b.setAttribute('aria-label', label); b.title = label; });
    }
    function apply() {
        var t = stored();
        if (t) root.dataset.theme = t;
        else if (!root.hasAttribute('data-hc-theme-unsaved')) delete root.dataset.theme;
        labels();
    }
    document.addEventListener('click', function (e) {
        if (!e.target.closest || !e.target.closest('[data-hc-theme-toggle]')) return;
        var next = (root.dataset.theme || device()) === 'dark' ? 'light' : 'dark';
        try {
            if (next === device()) localStorage.removeItem('hc-theme'); else localStorage.setItem('hc-theme', next);
            root.removeAttribute('data-hc-theme-unsaved');
        } catch (err) {
            root.setAttribute('data-hc-theme-unsaved', ''); // storage blocked: still switch, for this page
        }
        if (next === device() && !root.hasAttribute('data-hc-theme-unsaved')) delete root.dataset.theme; else root.dataset.theme = next;
        labels();
    });
    if (deviceDark.addEventListener) deviceDark.addEventListener('change', labels);
    apply();
    // Enhanced navigation swaps the page in place: put the choice back and label the new page's button.
    var waitBlazor = setInterval(function () {
        if (window.Blazor && Blazor.addEventListener) { clearInterval(waitBlazor); Blazor.addEventListener('enhancedload', apply); }
    }, 200);
    setTimeout(function () { clearInterval(waitBlazor); }, 10000);
})();
