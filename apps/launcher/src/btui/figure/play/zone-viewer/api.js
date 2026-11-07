// All figure requests go to one API: play's zone viewer API there, the launcher here.
// In BTUI the launcher answers these (apps/launcher/node-src/services/figure-assets/router.ts).
export const API_BASE = '/__figure/api';

// The server's asset version (the zone list's assetVersion; server/http-cache.ts). Once known it goes on every URL as
// ?v=, and the server sends assets asked for with the current version as immutable, so the browser keeps them across
// reloads and zone changes and never asks again. A new version (other client files, server code) means new URLs.
let assetVersion = '';
export function setAssetVersion(v) { assetVersion = typeof v === 'string' ? v : ''; }

export const apiUrl = (path) => {
  if (!assetVersion || path === 'zones') return `${API_BASE}/${path}`;
  return `${API_BASE}/${path}${path.includes('?') ? '&' : '?'}v=${assetVersion}`;
};
