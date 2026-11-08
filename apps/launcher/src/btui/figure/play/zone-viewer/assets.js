// Fetches and caches textures and parsed NIF models from the viewer's API.
import * as THREE from '../engine/three.js';
import { parseNif } from './nif.js';
import { buildParts } from './nifmesh.js';
import { apiUrl } from './api.js';

// `reload` (optional): () => Promise<ArrayBuffer>, the file again. With it the renderer drops the decoded pixels once
// they are on the GPU and fetches them again if it needs them (a restored WebGL context; engine/renderer.js texture).
export async function decodeTexture(buffer, format, reload = null) {
  let tex;
  if (format === 'dds') {
    const d = THREE.parseDDS(buffer, true);
    tex = new THREE.CompressedTexture(d.mipmaps, d.width, d.height, d.format);
    if (d.mipmapCount === 1) tex.minFilter = THREE.LinearFilter;
  } else if (format === 'tga') {
    const t = THREE.parseTGA(buffer); // RGBA rows, top row first
    tex = new THREE.DataTexture(t.data, t.width, t.height);
    tex.generateMipmaps = true;
    tex.minFilter = THREE.LinearMipmapLinearFilter;
    tex.magFilter = THREE.LinearFilter;
  } else {
    const bitmap = await createImageBitmap(new Blob([buffer]), { imageOrientation: 'none' });
    tex = new THREE.Texture(bitmap);
  }
  // Every source here is stored top row first and addressed with D3D-style UVs (v=0 at top).
  tex.flipY = false;
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  tex.needsUpdate = true;
  if (reload) tex.userData.reload = () => reload().then((b) => (b ? decodeTexture(b, format) : null));
  return tex;
}

export class AssetCache {
  constructor(zoneId) {
    this.zoneId = zoneId;
    this.textures = new Map();
    this.models = new Map();
    this.missingTextures = new Set();
    this.failedModels = new Map();
  }

  texture(name) {
    const key = name.toLowerCase();
    if (!this.textures.has(key)) {
      this.textures.set(key, (async () => {
        const url = apiUrl(`zone/${this.zoneId}/texture/${encodeURIComponent(name)}`);
        const res = await fetch(url);
        if (!res.ok) { this.missingTextures.add(name); return null; }
        try {
          return await decodeTexture(await res.arrayBuffer(), res.headers.get('X-Texture-Format'), () => fetch(url).then((r) => (r.ok ? r.arrayBuffer() : null)));
        } catch (e) {
          console.warn('texture decode failed', name, e);
          this.missingTextures.add(name);
          return null;
        }
      })());
    }
    return this.textures.get(key);
  }

  // Resolves to { parts, radius, box } or null when the model is missing / unreadable.
  // `options.cityLod`: a dungeon piece or city tile (nifmesh buildParts).
  model(file, options = null) {
    const key = file.toLowerCase() + (options?.cityLod ? '|city' : '') + (options?.fixtureRule != null ? `|rule${options.fixtureRule}` : '')
      + (options?.fixtureRuleArg != null ? `|arg${options.fixtureRuleArg}` : '');
    if (!this.models.has(key)) {
      this.models.set(key, (async () => {
        const res = await fetch(apiUrl(`zone/${this.zoneId}/nif/${encodeURIComponent(file)}`));
        if (!res.ok) { this.failedModels.set(file, (await res.json().catch(() => null))?.error || res.statusText); return null; }
        try {
          const nif = parseNif(new Uint8Array(await res.arrayBuffer()));
          const { parts, collision, lodParts, shadow, hull, particles } = buildParts(nif, (n) => this.texture(n), options ?? {});
          const box = new THREE.Box3();
          for (const p of parts) box.union(p.geometry.boundingBox.clone().applyMatrix4(p.matrix));
          // lodParts: every NiLODNode level (null without one), for the game's per-frame LOD selection (lod.js)
          // shadow: the 'shadowcaster' subtrees' shapes (never drawn; the projected sun shadow's casters, game/world.js)
          // hull: a dungeon piece's 'Bounding' / city tile's footprint triangles (cityLod; game/room-lights.js)
          // doorNif: the parsed file when it has "door..." nodes (game/doors.js doorRig animates their subtrees)
          const doorNif = nif.blocks.some((b) => b?.rotation && typeof b.name === 'string' && b.name.length >= 7 && /^door/i.test(b.name)) ? nif : null;
          // particleNif: the parsed file when it has particle systems (game/fixture-particles.js plays them per placement)
          return { parts, collision, lodParts, shadow, hull, box, header: nif.header, blocks: nif.blocks.length, doorNif, particleNif: particles ? nif : null };
        } catch (e) {
          this.failedModels.set(file, e.message);
          return null;
        }
      })());
    }
    return this.models.get(key);
  }

  dispose() {
    for (const p of this.textures.values()) p.then((t) => t?.dispose());
    for (const p of this.models.values()) p.then((m) => {
      (m?.lodParts ?? m?.parts)?.forEach((part) => { part.geometry.dispose(); part.material.dispose(); });
      m?.collision.forEach((part) => part.geometry.dispose());
    });
  }
}
