// Small browser-side helpers; everything else is Blazor state.
window.app = {
    // Bootstrap 5.3 dark mode = data-bs-theme on <html>. Mirrored in localStorage and applied by the
    // inline script in App.razor before first paint.
    setTheme(theme) {
        try { localStorage.setItem('app_theme', theme); } catch (e) { }
        document.documentElement.setAttribute('data-bs-theme', theme);
    },
    getTheme() {
        return document.documentElement.getAttribute('data-bs-theme') || 'light';
    },

    // Hijri preference travels in a cookie so the server can render it on the next full load.
    setHijri(on) {
        document.cookie = 'cpc.hijri=' + (on ? '1' : '0') + '; path=/; max-age=31536000; samesite=lax';
    },

    // Saves a file streamed from .NET (reports). See DotNetStreamReference in the Reports page.
    async downloadFromStream(fileName, contentType, streamRef) {
        const bytes = await streamRef.arrayBuffer();
        const blob = new Blob([bytes], { type: contentType || 'application/octet-stream' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url; a.download = fileName || 'download';
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },

    focus(id) { const el = document.getElementById(id); if (el) el.focus(); },

    // Closes the responsive sidebar after a navigation on small screens.
    closeSidebar() {
        const el = document.getElementById('app-sidebar');
        if (!el || !window.bootstrap) return;
        const oc = bootstrap.Offcanvas.getInstance(el);
        if (oc) oc.hide();
    }
};
