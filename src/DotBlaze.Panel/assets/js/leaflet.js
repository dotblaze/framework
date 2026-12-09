import * as Leaflet from 'leaflet/dist/leaflet-src.esm.js';
// Leaflet.draw extends this module-local object, never window.L.
export default { ...Leaflet };
