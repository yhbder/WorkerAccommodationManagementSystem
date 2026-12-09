// Read-only Google map for the field app (BuildingLocation.razor): one pin, no search. The Maps JavaScript API is
// loaded once, on first use, with the key the office stores under Settings › Google Maps (the app reads it from the
// API; nothing is built into the package). The address itself is Blazor state; this file only draws the map.
window.mapsView = (function () {
    const views = {};          // elementId -> { map, marker }
    let loader = null;         // promise of the loaded API

    // Google's inline bootstrap loader (importLibrary), inlined so no package or CDN script tag is needed.
    function load(key, language) {
        if (loader) return loader;
        loader = new Promise((resolve, reject) => {
            if (!key) { reject(new Error('Google Maps key not configured')); return; }
            const g = { key: key, v: 'weekly', language: language || 'en', region: 'SA' };
            let h, a, k = 'The Google Maps JavaScript API', c = 'google', l = 'importLibrary', q = '__ib__', m = document, b = window;
            b = b[c] || (b[c] = {});
            const d = b.maps || (b.maps = {}), r = new Set, e = new URLSearchParams;
            const u = () => h || (h = new Promise(async (f, n) => {
                a = m.createElement('script');
                e.set('libraries', [...r] + '');
                for (k in g) e.set(k.replace(/[A-Z]/g, t => '_' + t[0].toLowerCase()), g[k]);
                e.set('callback', c + '.maps.' + q);
                a.src = `https://maps.${c}apis.com/maps/api/js?` + e;
                d[q] = f;
                a.onerror = () => h = n(Error(k + ' could not load.'));
                m.head.append(a);
            }));
            d[l] ? console.warn(k + ' only loads once. Ignoring:', g) : d[l] = (f, ...n) => r.add(f) && u().then(() => d[l](f, ...n));
            Promise.all([google.maps.importLibrary('maps'), google.maps.importLibrary('marker')]).then(() => resolve(), reject);
        });
        loader.catch(() => { loader = null; });   // a failed load (no network, bad key) is retried the next time
        return loader;
    }

    return {
        // Draws the map with the pin at (lat, lng) inside the element; throws (to .NET) when the API cannot load.
        async show(id, key, lat, lng, language) {
            await load(key, language);
            const el = document.getElementById(id);
            if (!el) return;
            const position = { lat: lat, lng: lng };
            const map = new google.maps.Map(el, {
                center: position, zoom: 16, mapId: 'DEMO_MAP_ID',
                disableDefaultUI: true, zoomControl: true, gestureHandling: 'greedy'
            });
            const marker = new google.maps.marker.AdvancedMarkerElement({ map: map, position: position });
            views[id] = { map: map, marker: marker };
        },

        dispose(id) {
            const v = views[id];
            if (!v) return;
            v.marker.map = null;
            delete views[id];
        }
    };
})();
