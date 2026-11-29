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
})();
