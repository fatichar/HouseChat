// Two small navigation behaviours the server-rendered pages can't express in markup.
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
