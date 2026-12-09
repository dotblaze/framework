import L from './leaflet.js';
import 'leaflet-draw';
import 'leaflet/dist/leaflet.css';
import 'leaflet-draw/dist/leaflet.draw.css';
import '../css/maps.css';
import markerUrl from 'leaflet/dist/images/marker-icon.png';
import markerRetinaUrl from 'leaflet/dist/images/marker-icon-2x.png';
import shadowUrl from 'leaflet/dist/images/marker-shadow.png';
L.Icon.Default.mergeOptions({ iconUrl: markerUrl, iconRetinaUrl: markerRetinaUrl, shadowUrl });
L.Icon.Default.prototype._getIconUrl = function (name) { return this.options[name + 'Url']; };

const parse = value => { try { return JSON.parse(value || 'null'); } catch { return null; } };
const point = p => p && typeof p.lat === 'number' && typeof p.lng === 'number' && Number.isFinite(p.lat) && Number.isFinite(p.lng) && Math.abs(p.lat) <= 90 && Math.abs(p.lng) <= 180;
const emit = (input, value) => {
    if (!input || input.disabled || input.readOnly || input.value === value) return;
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
    if ([...input.attributes].some(a => a.name.startsWith('live:model.blur'))) input.dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
};
export function mountMap(root) {
    const config = JSON.parse(root.dataset.mapOptions), host = root.querySelector('[data-map-host]');
    const state = () => root.querySelector('[data-map-state]');
    const status = root.querySelector('[data-map-status]');
    const readOnly = () => config.preview || root.dataset.mapReadonly === 'true' || state()?.disabled;
    const map = L.map(host, { center: config.center, zoom: config.zoom, scrollWheelZoom: false, attributionControl: true });
    const attribution = document.createElement('span'); attribution.textContent = config.attribution;
    L.tileLayer(config.tiles, { attribution: attribution.innerHTML, maxZoom: config.maxZoom }).addTo(map);
    const layers = L.featureGroup().addTo(map);
    let last, marker, drawControl, lastReadOnly, destroyed = false, generation = 0, searchAbort;
    let geoState = { type: 'FeatureCollection', features: [] };
    const listeners = new AbortController();
    const listen = (node, type, handler) => node?.addEventListener(type, handler, { signal: listeners.signal });
    const latInput = root.querySelector('[data-map-lat]'), lngInput = root.querySelector('[data-map-lng]');
    const peer = name => {
        if (!name || !state()) return null;
        const current = state();
        const model = [...current.attributes].find(a => a.name.startsWith('live:model'))?.value;
        const target = model?.slice(0, model.lastIndexOf('.') + 1) + name;
        const container = root.closest('[live\\:id]') || root.closest('form');
        return [...(container?.querySelectorAll('input,textarea') || [])].find(input => input !== current &&
            (model ? [...input.attributes].some(a => a.name.startsWith('live:model') && a.value === target) : input.name === name));
    };
    const write = value => {
        if (readOnly()) return;
        last = JSON.stringify(value); emit(state(), value === null ? '' : last);
        if (!config.geo) {
            emit(peer(config.latitudeField), value ? String(value.lat) : '');
            emit(peer(config.longitudeField), value ? String(value.lng) : '');
        }
    };
    function showPoint(value, center = true) {
        if (marker) { layers.removeLayer(marker); marker = null; }
        if (point(value)) {
            marker = L.marker([value.lat, value.lng], { draggable: !readOnly() && config.draggable, title: root.dataset.mapLabel || 'Selected location' }).addTo(layers);
            marker.on('dragend', () => { const p = marker.getLatLng().wrap(); choose({ lat: p.lat, lng: p.lng }); });
            if (center) map.setView([value.lat, value.lng], map.getZoom());
        }
        if (latInput) latInput.value = point(value) ? value.lat : '';
        if (lngInput) lngInput.value = point(value) ? value.lng : '';
    }
    function choose(value) {
        if (readOnly() || !point(value)) return;
        write(value); showPoint(value); status.textContent = '';
    }
    const shapeCount = () => layers.getLayers().length;
    function updateDraw() {
        if (drawControl) { map.removeControl(drawControl); drawControl = null; }
        if (!config.geo || readOnly()) return;
        const canAdd = !config.maxShapes || shapeCount() < config.maxShapes;
        const allowed = name => canAdd && config.shapes.includes(name);
        drawControl = new L.Control.Draw({
            draw: { polygon: allowed('polygon'), rectangle: allowed('rectangle'), polyline: allowed('polyline'), marker: allowed('marker'), circle: false, circlemarker: false },
            edit: { featureGroup: layers },
        });
        map.addControl(drawControl);
    }
    function saveShapes() {
        if (readOnly()) return;
        geoState = { ...geoState, ...layers.toGeoJSON() };
        write(geoState); updateDraw();
    }
    map.on(L.Draw.Event.CREATED, event => {
        if (readOnly() || config.maxShapes && shapeCount() >= config.maxShapes) return;
        layers.addLayer(event.layer); saveShapes();
    });
    map.on(L.Draw.Event.EDITED, saveShapes); map.on(L.Draw.Event.DELETED, saveShapes);
    map.on('click', event => {
        map.scrollWheelZoom.enable();
        if (!config.geo && config.clickToPlace && !readOnly()) { const p = event.latlng.wrap(); choose({ lat: p.lat, lng: p.lng }); }
    });
    listen(host, 'mouseleave', () => map.scrollWheelZoom.disable());
    listen(host, 'focusout', event => { if (!host.contains(event.relatedTarget)) map.scrollWheelZoom.disable(); });
    const coordinatesChanged = () => {
        if (latInput.value === '' && lngInput.value === '') { write(null); showPoint(null, false); return; }
        const value = { lat: Number(latInput.value), lng: Number(lngInput.value) };
        if (!latInput.value || !lngInput.value || !point(value)) { status.textContent = 'Enter latitude from -90 to 90 and longitude from -180 to 180.'; return; }
        choose(value);
    };
    listen(latInput, 'change', coordinatesChanged); listen(lngInput, 'change', coordinatesChanged);
    listen(root.querySelector('[data-map-clear]'), 'click', () => { if (readOnly()) return; layers.clearLayers(); marker = null; write(config.geo ? { type: 'FeatureCollection', features: [] } : null); showPoint(null, false); updateDraw(); });
    listen(root.querySelector('[data-map-locate]'), 'click', () => {
        if (readOnly()) return;
        if (!navigator.geolocation) { status.textContent = 'Geolocation is not available in this browser.'; return; }
        status.textContent = 'Finding your location…';
        navigator.geolocation.getCurrentPosition(position => {
            if (destroyed || readOnly()) return;
            choose({ lat: position.coords.latitude, lng: position.coords.longitude });
        }, () => { if (!destroyed) status.textContent = 'Location unavailable. Allow location access or enter coordinates.'; }, { timeout: 10000 });
    });
    const query = root.querySelector('[data-map-search]'), results = root.querySelector('[data-map-results]');
    async function search() {
        if (readOnly() || !query || query.value.trim().length < 3) { status.textContent = 'Enter at least three characters to search.'; return; }
        const version = ++generation; searchAbort?.abort(); searchAbort = new AbortController();
        results.replaceChildren(); status.textContent = 'Searching…';
        try {
            const url = new URL(config.photonUrl, location.href); url.searchParams.set('q', query.value.trim()); url.searchParams.set('limit', '5');
            const response = await fetch(url, { signal: searchAbort.signal, credentials: 'omit', referrerPolicy: 'no-referrer' });
            if (!response.ok) throw new Error('Search failed');
            const data = await response.json();
            if (destroyed || version !== generation || readOnly()) return;
            for (const feature of (data.features || []).slice(0, 5)) {
                const coordinates = feature.geometry?.coordinates, p = { lat: coordinates?.[1], lng: coordinates?.[0] };
                if (!point(p)) continue;
                const props = feature.properties || {};
                const label = [...new Set([props.name, [props.housenumber, props.street].filter(Boolean).join(' '), props.city, props.state, props.country].filter(v => typeof v === 'string' && v))].join(', ');
                const button = document.createElement('button'); button.type = 'button'; button.className = 'fi-btn'; button.textContent = label || `${p.lat}, ${p.lng}`;
                button.addEventListener('click', () => {
                    if (readOnly()) return;
                    if (config.geo) map.setView([p.lat, p.lng], Math.max(map.getZoom(), 14));
                    else { choose(p); emit(peer(config.addressField), label); }
                    query.value = label; results.replaceChildren(); status.textContent = 'Location selected.';
                });
                results.append(button);
            }
            status.textContent = results.childElementCount ? 'Choose a search result.' : 'No locations found.';
        } catch (error) { if (error.name !== 'AbortError' && !destroyed && version === generation) status.textContent = 'Address search is unavailable. Try again or use the map.'; }
    }
    listen(root.querySelector('[data-map-search-button]'), 'click', search);
    listen(query, 'keydown', event => { if (event.key === 'Enter') { event.preventDefault(); search(); } if (event.key === 'Escape') results.replaceChildren(); });
    const resize = new ResizeObserver(() => { if (host.clientWidth && host.clientHeight) map.invalidateSize({ pan: false }); }); resize.observe(host);
    function sync() {
        const locked = !!readOnly();
        const lockChanged = locked !== lastReadOnly;
        if (lockChanged) {
            lastReadOnly = locked;
            for (const control of root.querySelectorAll('[data-map-search], [data-map-search-button], [data-map-locate], [data-map-clear], [data-map-lat], [data-map-lng]')) control.disabled = locked;
            marker?.dragging?.[locked || !config.draggable ? 'disable' : 'enable']();
            updateDraw();
        }
        const value = state()?.value ?? root.dataset.mapState ?? '';
        if (value === last) return;
        last = value;
        const data = parse(value);
        layers.clearLayers(); marker = null;
        if (config.geo) {
            geoState = data || { type: 'FeatureCollection', features: [] };
            if (data) {
                try { L.geoJSON(data).eachLayer(layer => layers.addLayer(layer)); if (layers.getBounds().isValid()) map.fitBounds(layers.getBounds(), { maxZoom: config.zoom, padding: [20, 20] }); }
                catch { status.textContent = 'Invalid map geometry.'; }
            }
        } else showPoint(data);
        updateDraw();
    }
    status.textContent = ''; sync();
    return { sync, destroy() { destroyed = true; generation++; listeners.abort(); searchAbort?.abort(); resize.disconnect(); map.remove(); } };
}
