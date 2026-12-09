// Google Maps glue for the AddressCard component: the "Pick on map" dialog (a map with a draggable pin and a Places
// search box) and "Use my location" (browser geolocation, reverse-geocoded when a key is configured).
// The Maps JavaScript API is loaded once, on first use, with the key the server passes in (GoogleMaps:ApiKey).
// Nothing here is Blazor state: the card owns the address; the map only reports a picked pin through the .NET callback.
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

    // The National Address parts out of Google's address components (geocoder results use long_name/types, the
    // Places API uses longText/types). The additional number is not something Google knows.
    function parts(components) {
        if (!components || !components.length) return null;
        const out = { buildingNumber: null, street: null, district: null, city: null, region: null, country: null, postalCode: null };
        const name = (c) => c.longText ?? c.long_name ?? null;
        const has = (c, t) => (c.types || []).includes(t);
        for (const c of components) {
            if (has(c, 'street_number')) out.buildingNumber = name(c);
            else if (has(c, 'route')) out.street = name(c);
            else if (has(c, 'sublocality_level_1') || has(c, 'sublocality') || has(c, 'neighborhood')) out.district = out.district || name(c);
            else if (has(c, 'locality')) out.city = name(c);
            else if (has(c, 'administrative_area_level_2')) out.city = out.city || name(c);
            else if (has(c, 'administrative_area_level_1')) out.region = name(c);
            else if (has(c, 'country')) out.country = name(c);
            else if (has(c, 'postal_code')) out.postalCode = name(c);
        }
        if (out.buildingNumber && !/^[0-9]{4}$/.test(out.buildingNumber)) out.buildingNumber = null;   // only a National Address building number fits the field
        if (out.postalCode && !/^[0-9]{5}$/.test(out.postalCode)) out.postalCode = null;
        return out;
    }

    function position(card) {
        const p = card.marker.position;
        if (!p) return null;
        return { lat: typeof p.lat === 'function' ? p.lat() : p.lat, lng: typeof p.lng === 'function' ? p.lng() : p.lng };
    }

    async function reverse(geocoder, p) {
        try {
            const r = await geocoder.geocode({ location: p });
            const best = r.results && r.results[0];
            return best ? { formatted: best.formatted_address || null, placeId: best.place_id || null, parts: parts(best.address_components) } : { formatted: null, placeId: null, parts: null };
        } catch (e) { return { formatted: null, placeId: null, parts: null }; }
    }

    async function report(card, picked) {
        const p = position(card);
        if (!p) return;
        // A dragged pin or a map click: ask the geocoder what is there so the saved address matches the saved coordinates.
        const info = picked || await reverse(card.geocoder, p);
        await card.dotnet.invokeMethodAsync('OnLocationChanged', { lat: p.lat, lng: p.lng, formatted: info.formatted ?? null, placeId: info.placeId ?? null, parts: info.parts ?? null });
    }

    function currentPosition() {
        return new Promise((resolve, reject) => {
            if (!navigator.geolocation) { reject(new Error('Geolocation not supported')); return; }
            navigator.geolocation.getCurrentPosition(
                (pos) => resolve({ lat: pos.coords.latitude, lng: pos.coords.longitude }),
                (err) => reject(err),
                { enableHighAccuracy: true, timeout: 15000, maximumAge: 60000 });
        });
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
                await place.fetchFields({ fields: ['location', 'formattedAddress', 'addressComponents', 'id', 'viewport'] });
                if (!place.location) return;
                marker.position = place.location;
                if (place.viewport) map.fitBounds(place.viewport); else map.setCenter(place.location);
                if (map.getZoom() < 15) map.setZoom(16);
                await report(card, { formatted: place.formattedAddress || null, placeId: place.id || null, parts: parts(place.addressComponents) });
            });
        },

        // Called when the office types coordinates by hand (or clears them) while the picker is open.
        setPosition(elementId, lat, lng) {
            const card = cards[elementId];
            if (!card) return;
            if (lat === null || lng === null) { card.marker.position = null; return; }
            const p = { lat: lat, lng: lng };
            card.marker.position = p;
            card.map.panTo(p);
            if (card.map.getZoom() < 14) card.map.setZoom(16);
        },

        // "Use my location": the browser's position, reverse-geocoded when a key is configured. Null when refused or unavailable.
        async locate(options) {
            let p;
            try { p = await currentPosition(); } catch (e) { return null; }
            let info = { formatted: null, placeId: null, parts: null };
            if (options && options.key) {
                try { await load(options.key, options.language, options.region); info = await reverse(new google.maps.Geocoder(), p); } catch (e) { }
            }
            return { lat: p.lat, lng: p.lng, formatted: info.formatted, placeId: info.placeId, parts: info.parts };
        },

        dispose(elementId) {
            const card = cards[elementId];
            if (!card) return;
            try { card.marker.map = null; } catch (e) { }
            delete cards[elementId];
        }
    };
})();
