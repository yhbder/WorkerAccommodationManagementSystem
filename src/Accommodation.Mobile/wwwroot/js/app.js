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

    historyLength() { return window.history.length; },
    back() { window.history.back(); },
    scrollTop() { window.scrollTo({ top: 0, behavior: 'instant' }); },
    focus(id) { const el = document.getElementById(id); if (el) el.focus(); }
};
