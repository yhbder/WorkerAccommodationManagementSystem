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
    // ---- dialogs (Components/Shared/Modal.razor) ---------------------------------------------
    // Focus management for the Blazor-driven modal: focus the first field when it opens, keep Tab inside it,
    // let Enter in a text input press the primary button, and give focus back to the opener on close.
    dialog: {
        _openers: {},
        open(root, id) {
            if (!root) return;
            const a = document.activeElement;
            this._openers[id] = a && a !== document.body && a !== document.documentElement ? a : null;
            const first = root.querySelector('.modal-body [autofocus]')
                || root.querySelector('.modal-body input:not([disabled]):not([readonly]):not([type=hidden]):not([type=checkbox]):not([type=radio]):not([type=file]), .modal-body select:not([disabled]), .modal-body textarea:not([disabled]):not([readonly])')
                || root.querySelector('.modal-footer .dialog-primary:not([disabled])')
                || root.querySelector('.btn-close');
            setTimeout(() => { if (first && document.contains(first)) first.focus(); }, 30);
            root.addEventListener('keydown', e => {
                // keys typed in a dialog stacked above this one belong to that dialog
                if (e.target && e.target.closest && e.target.closest('.app-dialog') !== root) return;
                if (e.key === 'Tab') {
                    const items = Array.from(root.querySelectorAll('a[href], button:not([disabled]), input:not([disabled]):not([type=hidden]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'))
                        .filter(el => el.offsetParent !== null);
                    if (items.length === 0) return;
                    const firstItem = items[0], lastItem = items[items.length - 1];
                    if (e.shiftKey && (document.activeElement === firstItem || document.activeElement === root)) { e.preventDefault(); lastItem.focus(); }
                    else if (!e.shiftKey && document.activeElement === lastItem) { e.preventDefault(); firstItem.focus(); }
                } else if (e.key === 'Enter' && !e.shiftKey && !e.ctrlKey && !e.altKey) {
                    const t = e.target;
                    if (!t || !t.matches || !t.matches('input:not([type=checkbox]):not([type=radio]):not([type=file]):not([type=button]):not([type=submit])')) return;
                    if (t.dataset.enter === 'off' || t.getAttribute('list')) return;
                    const primary = root.querySelector('.modal-footer .dialog-primary');
                    if (primary && !primary.disabled) { e.preventDefault(); primary.click(); }
                }
            });
        },
        close(id) {
            const opener = this._openers[id];
            delete this._openers[id];
            // a dialog removed with its owner reaches here before the render batch that takes it out of the DOM:
            // wait for that (a few frames at most), then give focus back to the opener or to the dialog still open
            const started = performance.now();
            const settle = () => {
                if (document.querySelector('.app-dialog[aria-labelledby="' + id + '"]') && performance.now() - started < 1000) { requestAnimationFrame(settle); return; }
                if (opener && document.contains(opener) && !opener.disabled && typeof opener.focus === 'function') { opener.focus(); return; }
                const dialogs = document.querySelectorAll('.app-dialog');
                const top = dialogs[dialogs.length - 1];
                const own = ':scope > .modal-dialog > .modal-content > ';
                const next = top && (top.querySelector(own + '.modal-footer .dialog-primary:not([disabled])') || top.querySelector(own + '.modal-header .btn-close'));
                if (next) next.focus();
            };
            requestAnimationFrame(settle);
        },
    },


    // Closes the responsive sidebar after a navigation on small screens.
    closeSidebar() {
        const el = document.getElementById('app-sidebar');
        if (!el || !window.bootstrap) return;
        const oc = bootstrap.Offcanvas.getInstance(el);
        if (oc) oc.hide();
    }
};
