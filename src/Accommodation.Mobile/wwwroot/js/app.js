// Tiny JS helpers for the BlazorWebView. Everything else is Blazor state.
window.app = {
    // Reports whether the window is at or above the Bootstrap "lg" breakpoint and
    // keeps the .NET side informed when that changes (resizable desktop windows, tablet rotation).
    watchWide(dotnetRef) {
        const mq = window.matchMedia('(min-width: 992px)');
        mq.addEventListener('change', e => dotnetRef.invokeMethodAsync('OnWideChanged', e.matches));
        return mq.matches;
    },

    setDirection(dir, lang) {
        try {
            localStorage.setItem('app_dir', dir);
            if (lang) localStorage.setItem('app_lang', lang);
        } catch (e) { }
        document.documentElement.setAttribute('dir', dir);
        if (lang) document.documentElement.setAttribute('lang', lang);
        const link = document.getElementById('bs-css');
        const want = dir === 'rtl' ? 'lib/bootstrap/dist/css/bootstrap.rtl.min.css' : 'lib/bootstrap/dist/css/bootstrap.min.css';
        if (link && !link.getAttribute('href').endsWith(want)) link.setAttribute('href', want);
    },

    setTheme(theme) {
        try { localStorage.setItem('app_theme', theme); } catch (e) { }
        document.documentElement.setAttribute('data-bs-theme', theme);
    },

    // Real document reload of the host page. NavigationManager.NavigateTo(forceLoad: true)
    // does NOT reload the document inside a BlazorWebView, so culture/theme restarts go through here.
    reload() { window.location.replace('/'); },

    // Overlays (bottom sheets, modals) and the system back button. An open overlay pushes a history
    // entry; a back press pops that entry (closing the overlay) before it ever pops a page.
    overlays: [],
    _ignorePop: false,
    _lastBack: 0,

    // Called from MainPage.OnBackButtonPressed through BackButtonBridge. Returns true when the
    // press was consumed. Debounced: the platform can deliver one press twice (key + gesture path).
    systemBack() {
        const now = Date.now();
        if (now - window.app._lastBack < 400) return true;
        window.app._lastBack = now;
        if (window.app.overlays.length > 0) { window.history.back(); return true; }   // popstate closes it
        const canGoBack = (typeof navigation !== 'undefined' && navigation) ? navigation.canGoBack : window.history.length > 1;
        if (canGoBack) { window.history.back(); return true; }
        return false;                                                                 // start of history: leave the app
    },
    pushOverlay(ref) {
        window.history.pushState(Object.assign({}, window.history.state || {}, { appOverlay: true }), '');
        window.app.overlays.push(ref);
    },
    popOverlay(ref) {
        const i = window.app.overlays.lastIndexOf(ref);
        if (i < 0) return;                                   // already popped by a back press
        window.app.overlays.splice(i, 1);
        if (window.history.state && window.history.state.appOverlay) {
            window.app._ignorePop = true;
            window.history.back();
        }
    },

    historyLength() { return window.history.length; },
    back() { window.history.back(); },
    scrollTop() { window.scrollTo({ top: 0, behavior: 'instant' }); },
    focus(id) { const el = document.getElementById(id); if (el) el.focus(); }
};

window.addEventListener('popstate', () => {
    if (window.app._ignorePop) { window.app._ignorePop = false; return; }
    const ref = window.app.overlays.pop();
    if (ref) ref.invokeMethodAsync('CloseFromBack');
});
