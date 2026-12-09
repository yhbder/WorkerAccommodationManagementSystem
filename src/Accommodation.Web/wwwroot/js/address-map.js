// Google Maps glue for the AddressCard component: one map per card with a draggable pin and a Places search box.
// The Maps JavaScript API is loaded once, on first use, with the key the server passes in (GoogleMaps:ApiKey).
// Nothing here is Blazor state: the card owns the address; the map only reports a new pin through the .NET callback.
window.addressMap = (function () {
    const cards = {};          // elementId -> { map, marker, search, geocoder, dotnet }
    let loader = null;         // promise of the loaded API

    // Google's inline bootstrap loader (importLibrary), inlined so no package or CDN script tag is needed.
    function load(key, language, region) {
        if (loader) return loader;
        loader = new Promise((resolve, reject) => {
            if (!key) { reject(new Error('Google Maps key not configured')); return; }
            const g = { key: key, v: 'weekly', language: language || 'en', region: region || 'SA' };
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
                a.nonce = m.querySelector('script[nonce]')?.nonce || '';
                m.head.append(a);
            }));
            d[l] ? console.warn(k + ' only loads once. Ignoring:', g) : d[l] = (f, ...n) => r.add(f) && u().then(() => d[l](f, ...n));
            Promise.all([
                google.maps.importLibrary('maps'),
                google.maps.importLibrary('marker'),
                google.maps.importLibrary('places'),
                google.maps.importLibrary('geocoding')
            ]).then(() => resolve(), reject);
        });
        return loader;
    }

    function position(card) {
        const p = card.marker.position;
        if (!p) return null;
        return { lat: typeof p.lat === 'function' ? p.lat() : p.lat, lng: typeof p.lng === 'function' ? p.lng() : p.lng };
    }

    async function report(card, formatted, placeId) {
        const p = position(card);
        if (!p) return;
        if (formatted === undefined) {
            // Dragged pin: ask the geocoder what is there so the saved address matches the saved coordinates.
            try {
                const r = await card.geocoder.geocode({ location: p });
                const best = r.results && r.results[0];
                formatted = best ? best.formatted_address : null;
                placeId = best ? best.place_id : null;
            } catch (e) { formatted = null; placeId = null; }
        }
        await card.dotnet.invokeMethodAsync('OnLocationChanged', p.lat, p.lng, formatted ?? null, placeId ?? null);
    }

    return {
        // Creates the map inside #elementId with the Places search box inside #searchId.
        async init(elementId, searchId, options, dotnet) {
            await load(options.key, options.language, options.region);
            const el = document.getElementById(elementId), host = document.getElementById(searchId);
            if (!el || !host) return;
            const has = options.lat !== null && options.lng !== null;
            const center = has ? { lat: options.lat, lng: options.lng } : { lat: options.defaultLat, lng: options.defaultLng };
            const map = new google.maps.Map(el, {
                center: center, zoom: has ? 16 : 10, mapId: options.mapId || 'DEMO_MAP_ID',
                mapTypeControl: false, streetViewControl: false, fullscreenControl: false, clickableIcons: false
            });
            const marker = new google.maps.marker.AdvancedMarkerElement({ map: map, position: has ? center : null, gmpDraggable: true, title: options.pinTitle || '' });
            const card = { map, marker, geocoder: new google.maps.Geocoder(), dotnet };
            cards[elementId] = card;

            marker.addListener('dragend', () => report(card));
            map.addListener('click', (ev) => { marker.position = ev.latLng; report(card); });

            // Places search: the new autocomplete element; selecting a prediction moves the pin and fills the address.
            const search = new google.maps.places.PlaceAutocompleteElement({ includedRegionCodes: [(options.region || 'SA').toLowerCase()] });
            search.id = searchId + '-input';
            host.replaceChildren(search);
            card.search = search;
            search.addEventListener('gmp-select', async (ev) => {
                const place = ev.placePrediction.toPlace();
                await place.fetchFields({ fields: ['location', 'formattedAddress', 'id', 'viewport'] });
                if (!place.location) return;
                marker.position = place.location;
                if (place.viewport) map.fitBounds(place.viewport); else map.setCenter(place.location);
                if (map.getZoom() < 15) map.setZoom(16);
                await report(card, place.formattedAddress || null, place.id || null);
            });
        },

        // Called when the office types coordinates by hand (or clears them).
        setPosition(elementId, lat, lng) {
            const card = cards[elementId];
            if (!card) return;
            if (lat === null || lng === null) { card.marker.position = null; return; }
            const p = { lat: lat, lng: lng };
            card.marker.position = p;
            card.map.panTo(p);
            if (card.map.getZoom() < 14) card.map.setZoom(16);
        },

        dispose(elementId) {
            const card = cards[elementId];
            if (!card) return;
            try { card.marker.map = null; } catch (e) { }
            delete cards[elementId];
        }
    };
})();
