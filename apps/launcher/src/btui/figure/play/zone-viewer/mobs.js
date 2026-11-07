// Mob / NPC spawns from the game server's mob table (see server/zone-viewer/mobs.ts), drawn
// with the client's own figure NIFs and skins (server/zone-viewer/figures.ts). Spawns whose
// model cannot be resolved or read fall back to a pin coloured by realm that points along
// the spawn heading.
import * as THREE from '../engine/three.js';
import { applyTexturePasses } from '../engine/texture-passes.js';
import { apiUrl } from './api.js';
import { decodeTexture } from './assets.js';
import { compactNif, parseNif } from './nif.js';
import { buildParts } from './nifmesh.js';
import { createAnimator, readTracks } from './figureanim.js';
import { bakeMorphs, mergeFig3, shapeMorphs } from './fig3mesh.js';
import { classicPartHidden, classicPartValues, dressCuts, headMorphWeights, hairMorphWeights, morphChannels, parseHairMorphs, itemSkinBases, itemSkinSlots, lookShading, lookSkins, partClasses, partMeshes, partSkins } from '../game/fig3.js';

// Realm 0 is unaligned (monsters and most NPCs); 1-3 are Albion, Midgard, Hibernia.
const REALM = [
  { name: 'None', color: 0xe8a33d },
  { name: 'Albion', color: 0xd9433b },
  { name: 'Midgard', color: 0x3f7fe0 },
  { name: 'Hibernia', color: 0x3fb05a },
];
const HEIGHT = 140, RADIUS = 30;
const ANIMATE_RANGE = 6000;
const P = new THREE.Matrix4().set(1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1); // DAoC -> three, as in viewer.js
const HIDDEN = new THREE.Matrix4().makeScale(0, 0, 0); // a spawn with it.hidden set (the game hides the dead)

// Pin: a capsule standing on the spawn point with a nose pointing along +Z (three space).
function pinGeometry() {
  const body = new THREE.CapsuleGeometry(RADIUS, HEIGHT - 2 * RADIUS, 4, 10).translate(0, HEIGHT / 2, 0);
  const nose = new THREE.ConeGeometry(14, 44, 8).rotateX(Math.PI / 2).translate(0, HEIGHT - 30, RADIUS + 14);
  const merged = new THREE.BufferGeometry();
  const parts = [body.toNonIndexed(), nose.toNonIndexed()];
  for (const name of ['position', 'normal']) {
    const arrays = parts.map((p) => p.attributes[name].array);
    const out = new Float32Array(arrays.reduce((n, a) => n + a.length, 0));
    let o = 0;
    for (const a of arrays) { out.set(a, o); o += a.length; }
    merged.setAttribute(name, new THREE.BufferAttribute(out, 3));
  }
  parts.forEach((p) => p.dispose());
  body.dispose();
  nose.dispose();
  return merged;
}

// ---------------------------------------------------------------------------
// figures

// Humanoid figures carry every armour cut of every slot side by side (Body1..Body5, HeadA1..,
// Lod1a..); the client shows one per slot. Monster figures are a single mesh under a
// "Body"-style node or an unnamed one, which counts as the body.
const SLOT = /^(lbody|body|head|arms|gloves|legs|boots|cloak|helm|lod)([a-z]?)(\d*)([a-z]?)(?::\d+)?$/i;
function slotOf(part) {
  for (let i = part.path.length - 1; i >= 0; i--) {
    const m = SLOT.exec((part.path[i] || '').trim());
    if (m) return { slot: m[1].toLowerCase(), group: (m[1] + m[2]).toLowerCase(), variant: m[3] ? +m[3] : 0, suffix: m[4].toLowerCase() };
  }
  return { slot: 'body', group: 'body', variant: 0, suffix: '' };
}

// Picks the parts a spawn of this figure shows, each with the skin it is drawn with.
//
// Humanoid heads come as two head shapes, HeadA* and HeadB*, picked by the monster's head
// geometry (1 = A, 2 = B). Each shape has cuts 1-5 for the helmets that cover parts of it;
// cut 1 is the bare head. The head is painted with the hair skin, and the face skin (a DXT5
// texture whose alpha is the face) is layered over it on the same mesh through the mesh's
// second UV set, so a head yields
// two entries: the hair base and a face `overlay`.
// Every classic figure shows its nodes as game1127 does (0x4768fc -> 0x4813cb): per part, the node named part name +
// the suffix of its value (game/fig3.js classicPartValues: the monster row, then each worn item) and none of the
// other nodes starting with the part name, e.g. Dem.NIF's whole body ('Body1' under a monster's value 0x22 = 'Body').
function namedParts(parts, figure, classic = null, dress = null) {
  const values = classicPartValues({ ...figure, partCuts: figure.partCuts ?? !!figure.skins?.boots }, classic ?? [], dress ?? {});
  return parts.filter((p) => !classicPartHidden(p.path, values));
}
// Thrown for such a figure with nothing left: the real client still builds it (name plate and all), it draws no body.
export const ALL_PARTS_HIDDEN = 'every part hidden by name';

// `byName`: the parts were already chosen by namedParts; only the low-detail stand-ins go and each part gets its skin.
// Otherwise (the character preview's one `cut` for every slot) the variant picker below chooses.
function selectParts(parts, figure, cut = 0, cuts = null, byName = false) {
  const tagged = parts.map((p) => ({ part: p, ...slotOf(p) }));
  const hasSlots = tagged.some((t) => t.slot !== 'lod' && t.variant);
  const headGroup = figure.headGeom === 2 ? 'headb' : 'heada';
  const hasHeadGroup = tagged.some((t) => t.group === headGroup);
  const keep = [];
  const groups = new Map();
  for (const t of tagged) {
    if (t.slot === 'lod' && hasSlots) continue; // low-detail stand-ins for the whole figure
    if (byName) { if (t.slot !== 'helm' || figure.skins.helm) keep.push(t); continue; }
    if (t.slot === 'cloak' && !figure.skins.cloak) continue;
    if (t.slot === 'helm' && !figure.skins.helm) continue;
    if (t.slot === 'head' && /^head[ab]$/.test(t.group) && hasHeadGroup && t.group !== headGroup) continue;
    if (!groups.has(t.group)) groups.set(t.group, []);
    groups.get(t.group).push(t);
  }
  for (const list of groups.values()) {
    const variants = [...new Set(list.map((t) => t.variant))].sort((a, b) => a - b);
    // `cuts` names the cut worn in a slot (what an equipped item looks like); `cut` is one cut for every
    // body slot. A cut the figure does not have falls back to the plain one.
    const slot = list[0].slot;
    // A cut of -1 (objects.csv Catacombs "Arms#"/"Legs#" of robes) leaves the slot out: the robe's body covers it.
    if (cuts?.[slot] === -1) continue;
    const wanted = cuts?.[slot] || (cut && slot !== 'head' && slot !== 'lod' ? cut : 0);
    const want = wanted && variants.includes(wanted) ? wanted : variants.includes(1) ? 1 : variants[0];
    let chosen = list.filter((t) => t.variant === want);
    // "b" cuts are alternates of the same piece; the plain one is the default.
    if (chosen.some((t) => !t.suffix)) chosen = chosen.filter((t) => !t.suffix);
    keep.push(...chosen);
  }
  const out = [];
  for (const t of keep) {
    const fallback = t.part.material.name ? null : figure.skins.body;
    if (t.slot === 'head' && t.variant) {
      const { head: hair, face } = figure.skins;
      out.push({ part: t.part, skin: hair || face || fallback, slot: 'head' });
      if (hair && face) out.push({ part: t.part, skin: face, overlay: true, uvSet: t.part.geometry.attributes.uv1 ? 1 : 0 });
    } else {
      // Cloaks carry three UV sets; the cloth is laid out on the third (the first two map
      // other cloak texture layouts and the guild emblem).
      const uvSet = t.slot === 'cloak' && t.part.geometry.attributes.uv2 ? 2 : 0;
      out.push({ part: t.part, skin: figure.skins[t.slot] || fallback, uvSet, slot: t.slot });
    }
  }
  return out;
}

export function createFigureLoader(boneNames) {
  const textures = new Map();
  const texture = (name) => {
    const key = name.toLowerCase();
    if (!textures.has(key)) {
      textures.set(key, (async () => {
        const url = apiUrl(`figure/texture/${encodeURIComponent(name)}`);
        const res = await fetch(url);
        if (!res.ok) return null;
        try {
          // (reloadable: the renderer keeps no pixels once they are on the GPU)
          return await decodeTexture(await res.arrayBuffer(), res.headers.get('X-Texture-Format'), () => fetch(url).then((r) => (r.ok ? r.arrayBuffer() : null)));
        } catch (e) {
          console.warn('figure texture decode failed', name, e);
          return null;
        }
      })());
    }
    return textures.get(key);
  };

  // The figure's idle loop, or null when it has none or it cannot be read; the figure is
  // then drawn in its bind pose.
  async function idle(figure, nif, parts) {
    if (!figure.idle || !boneNames.length) return null;
    try {
      const res = await fetch(apiUrl(`figure/anim/${encodeURIComponent(figure.idle.file)}`));
      if (!res.ok) return null;
      const tracks = readTracks(parseNif(new Uint8Array(await res.arrayBuffer())), boneNames);
      return createAnimator(nif, parts, tracks, figure.idle);
    } catch (e) {
      console.warn('figure animation failed', figure.idle.file, e);
      return null;
    }
  }

  // Resolves to { parts: [{ geometry, material, matrix }], box, header, animator } or throws.
  // Animated parts are posed in model space, so they are drawn with identity matrices.
  // `animate: false` skips the idle loop, leaving the parts in their bind pose for a caller that
  // poses them itself (the game's individually animated figures); `cut` picks an armour cut.
  async function nifAt(path) {
    const res = await fetch(apiUrl(path));
    if (!res.ok) throw new Error((await res.json().catch(() => null))?.error || res.statusText);
    return parseNif(new Uint8Array(await res.arrayBuffer()));
  }

  // A figure with a Catacombs build (figure.fig3, see server/zone-viewer/fig3.ts) is drawn as the client draws it:
  // its skeleton dressed in one mesh per part (game/fig3.js picks them). If that cannot be built, the classic NIF
  // stands in with the classic row's animations and scale. The result's `figure` is the one drawn.
  // `dress` ({ items: [{ slot, extension, object }], hoodUp, cloakHidden, helmHidden, hairStyle }) dresses a fig3
  // figure; `skins`/`cuts` dress a classic one.
  async function load(figure, options = {}) {
    if (figure.fig3) {
      let why;
      try {
        return await loadFig3(figure, options);
      } catch (e) {
        why = e;
        console.warn('Catacombs figure failed; drawing the classic one', figure.fig3.name, e);
      }
      if (!figure.nif) throw new Error(`${figure.fig3.name}: ${why?.message}; no classic figure to fall back to`);
      const fig3 = figure.fig3.name;
      figure = { ...figure, ...figure.classic, fig3: undefined, classic: undefined };
      // both failing: say why the Catacombs one did too
      return loadClassic(figure, options).catch((e) => { throw new Error(`${e.message} (classic stand-in; fig3 ${fig3}: ${why?.message})`); });
    }
    return loadClassic(figure, options);
  }

  async function loadFig3(figure, { animate = true, dress = null, tints = null, tintMasks = null } = {}) {
    const f3 = figure.fig3;
    const items = dress?.items ?? [];
    // the creature's own look (game/fig3.js npcLook: hair style, colour and face from its name or id)
    const look = lookSkins(f3, dress?.look);
    const meshes = partMeshes(f3, dressCuts(f3, items, { ...(dress ?? {}), hairStyle: dress?.hairStyle ?? look.hairStyle }));
    const skins = partSkins(f3, items);
    const itemBases = itemSkinBases(items);
    if (look.hair) skins.hair = look.hair;
    if (look.head) skins.head = look.head;
    // the look's colours (game/fig3.js lookShading): skin colour on the head and the bare parts the monster row
    // marks, the hair colour, through each skin's tint material (its mskins texture and mask); eyes and face decal on
    // the head, the hair decal on the hair
    const shade = lookShading(f3, dress?.look, skins, itemSkinSlots(items));
    // CombineBodyParts (game/fig3.js partClasses): legs + boots, arms + gloves and hair + body merge into one shape
    // drawn by MaterialBodyBody / MaterialHairBody (no Pale; opaque), or a keepsHead monnif's hair by MaterialBody
    const basedOf = (slot) => !!(itemSkinSlots(items).has(slot) ? itemBases[slot] : f3.materials?.[skins[slot]?.toLowerCase()]?.base);
    const classes = partClasses(f3, skins, Object.fromEntries(Object.keys(skins).map((k) => [k, basedOf(k)])), { vampiir: !!dress?.look?.vampiir });
    for (const [slot, rgb] of Object.entries(shade.tints)) {
      tints = { ...(tints ?? {}), [slot]: rgb.map((v) => v / 255) };
      tintMasks = { ...(tintMasks ?? {}), [slot]: shade.tintMasks[slot] };
    }
    const [skeleton, ...partNifs] = await Promise.all([f3.skeleton, ...meshes.map((m) => m.file)].map((f) => nifAt(`figure/fig3/${f}`)));
    // Morph targets (game/fig3.js morphChannels): the look's face sliders, mood and expression, a helmet's and a raised
    // hood's overrides on the head ('Head1': value 1 only, target k = channel k); a raised hood or a helmet squashes the
    // hair, whose positive channels follow the face. Baked into the template's vertices; `morphOf` lets a Rig re-bake
    // its head and hair for an emote's expression (rig.js setExpression).
    const morphSlot = (i) => (meshes[i].slot === 'head' && meshes[i].cut === 1 ? 'head' : meshes[i].slot === 'hair' ? 'hair' : null);
    const channelsFor = (expression) => morphChannels(f3, items, dress ?? {}, dress?.look ? { ...dress.look, ...(expression != null ? { expression } : {}) } : (expression != null ? { expression } : null));
    const weightsOf = (slot, props, count, channels) => (slot === 'head' ? headMorphWeights(count, channels) : hairMorphWeights(parseHairMorphs(props), channels));
    const merged = mergeFig3(skeleton, partNifs);
    const channels = channelsFor(null);
    const nif = Object.keys(channels).length
      ? bakeMorphs(merged, (props, count, shape) => { const slot = morphSlot(merged.partOf.get(shape)); return slot ? weightsOf(slot, props, count, channels) : null; })
      : merged;
    // Only the skinned meshes of the part files are the figure's: some (hig_f_hair02) also carry the helper boxes of
    // their copy of the skeleton ('Box' shapes on Bip01 Helmet, L Held, ...), unskinned, which stand still in the
    // bind pose and would show as grey boxes. (Inferred: the client re-binds each part's skin to the skeleton; no
    // static boxes show on the real client's figures.)
    const isSkinned = (block) => { const k = nif.blocks[block]?.skin; return k != null && k !== 0xffffffff && k >= 0 && !!nif.blocks[k]; };
    const { parts } = buildParts(nif, texture);
    const selected = parts.filter((part) => isSkinned(part.block)).map((part) => {
      const m = meshes[nif.partOf.get(part.block)];
      // A Catacombs cloak is drawn by game1127's cloak programs (vs_SkinCloak 0x92b3f8 -> ps_Cloak 0x929420 /
      // ps_GuildCloak 0x929518: pattern t0 x cloth t1 [x insignia t2.r], alpha = cloth). Its cloth is laid out on the
      // mesh's second UV set (uv1: collar ring, back with the centre panel, hood and lining fit Cat_G1_cloak_B's
      // pieces exactly), its emblem symbol on the third (uv2), the pattern cells on the first. Drawn on the third,
      // the Caer Renaris guards' red-sided cloaks showed their blue centre panel all over.
      const uvSet = m.slot === 'cloak' && part.geometry.attributes.uv1 ? 1 : 0;
      const skin = skins[m.slot];
      // a skin with a tint material is drawn on its mskins texture: a monster/look skin's (server fig3.ts materials),
      // a worn item's (Fig3Object.bases; the Skald of Midgard's chain boots and gloves)
      const base = !skin ? undefined : itemSkinSlots(items).has(m.slot) ? itemBases[m.slot] : f3.materials?.[skin.toLowerCase()]?.base;
      const extra = m.slot === 'head' ? { dark: shade.eye, lookPasses: shade.decal ? { detail: shade.decal } : null, tintBias: shade.tintBias.head }
        : m.slot === 'hair' ? { lookPasses: shade.hairDecal && !/^body/.test(classes.hair?.cls ?? '') ? { decal: shade.hairDecal } : null } : {};
      const cls = classes[m.slot]?.cls;
      // a vampiir's 'Pale' head and bare parts (fig3.js lookShading; renderer tintPale)
      const slot = morphSlot(nif.partOf.get(part.block));
      const sm = slot ? shapeMorphs(merged, part.block) : null;
      if (sm) part.morphOf = { base: sm.base, morphs: sm.morphs, weights: (channels) => weightsOf(slot, sm.props, sm.morphs.length, channels), channelsFor };
      return { part, skin, base, ...extra, pale: !!shade.pale[m.slot] && !/Body$/.test(cls ?? ''), slot: m.slot, uvSet, doubleSided: m.doubleSided, hairShader: m.slot === 'hair' && !/^body/.test(cls ?? ''), bodyClass: /^body/.test(cls ?? ''), insigniaUv: m.slot === 'cloak' && part.geometry.attributes.uv2 ? 2 : 1 };
    });
    return finish(figure, nif, parts, selected, { animate, tints, tintMasks });
  }

  // `classic` ([{ slot, object }], rig.js equipmentFor) and `dress` (hoodUp, cloakHidden, helmHidden) set the part
  // values; `cut` (the character preview) instead picks one armour cut for every slot.
  // `classicSkins`/`classicTintMasks` (rig.js equipmentFor): the worn objects' classic skins (items/pskins), which a
  // classic NIF is dressed in instead of `skins`/`tintMasks` (the Catacombs ones, laid out for the fig3 meshes).
  async function loadClassic(figure, { animate = true, cut = 0, skins = null, cuts = null, classic = null, dress = null, tints = null, tintMasks = null, classicSkins = null, classicTintMasks = null } = {}) {
    if (classicSkins) { skins = classicSkins; tintMasks = classicTintMasks; }
    const nif = await nifAt(`figure/nif/${encodeURIComponent(figure.nif)}`);
    const { parts: built } = buildParts(nif, texture);
    const parts = cut ? built : namedParts(built, figure, classic, dress);
    if (built.length && !parts.length) throw new Error(`figure ${figure.nif}: ${ALL_PARTS_HIDDEN}`);
    // Worn items repaint their slots with their own skins.
    const selected = selectParts(parts, skins ? { ...figure, skins: { ...figure.skins, ...skins } } : figure, cut, cuts, !cut);
    return finish(figure, nif, parts, selected, { animate, tints, tintMasks });
  }

  async function finish(figure, nif, parts, selected, { animate, tints, tintMasks }) {
    const animator = animate ? await idle(figure, nif, parts) : null;
    const shown = new Set(selected.map((s) => s.part));
    if (animator) {
      animator.update(0, shown);
      for (const { part } of selected) {
        part.matrix = new THREE.Matrix4();
        part.geometry.computeBoundingBox();
        part.geometry.computeBoundingSphere();
        // Room for the poses to come, so animated limbs are not culled or missed by picks.
        part.geometry.boundingSphere.radius *= 1.3;
      }
    }
    const box = new THREE.Box3();
    const out = selected.map(({ part, skin, base, dark, lookPasses, tintBias, pale = false, overlay, uvSet = 0, slot, doubleSided, hairShader, bodyClass = false, insigniaUv = 1 }) => {
      // every figure part is drawn with the client's figure lighting (engine renderer `figure`; game1127
      // vs_MaterialEnvShader1x / vs_SkinBody: clamp(ambient + sun N.L + point lights), no emissive)
      // Parts share materials by NIF property; skins and tints are per slot, so each part gets its own.
      const material = part.material.clone();
      material.userData = { ...material.userData, figure: true };
      // its NiUVController / NiMaterialColorController / NiAlphaController (efreet, fire_elemental and the fox pets
      // scroll a UV set; game/nifcontrollers.js), on the application clock with its own stage transforms. The figure
      // programs take no material colour or emissive, so a colour controller (fox_pet03-firefox) changes nothing drawn.
      if (part.anim) part.anim.attach(material, true);
      // A Catacombs part's vertex colours are never a colour: every fig3 figure program reads no COLOR input
      // (vs_MaterialEnvShader1x 0x9318a8, vs_MaterialShader1x 0x930e88, vs_SkinBody 0x92a050, vs_SkinCloak 0x92b3f8
      // declare position, uv, blend indices/weights and normal only). Several parts still carry them under their own
      // NiVertexColorProperty AMB_DIFF (Body07_HN_f, the robe: half its vertices black, some (0.8, 0.2, 0) — authoring
      // data, which only vs11_MaterialCombiningSimpleShader 0x932dc0 reads as a layer blend, oD1.y). As colour they drew
      // the robes' skirts and sleeves black / dark red and every head x 0.83 (MEASURED 2026-10-12, Finn: real robe all
      // purple).
      if (figure.fig3) material.vertexColors = false;
      // fig3parts.csv "Double Sided"
      if (doubleSided) material.side = THREE.DoubleSide;
      // a monster part's 'Multi' skin as its dark map (server figures.ts `multi`): texel x dark map on UV set 1
      const multi = !overlay && slot ? figure.multi?.[slot] : null;
      // a fig3 head's eye skin is its dark map on UV set 0 (ps_HeadMaterialShader1x: eye x tinted texel)
      if (dark) {
        texture(dark).then((t) => {
          if (t) material.userData = { ...material.userData, engineDark: t };
        });
      }
      // a fig3 head's face decal (ps_HeadMaterialDecalShader1x: x 2 decal, the renderer's detail pass) or the hair's
      // decal (ps_HairMaterialDecalShader1x: lerp by its alpha, the decal pass), on texcoord 0 like every map there
      if (lookPasses) {
        const [[map, name]] = Object.entries(lookPasses);
        texture(name).then((t) => {
          if (t) material.userData = { ...material.userData, enginePasses: { ...(material.userData.enginePasses ?? {}), [map]: t, uv0: true } };
        });
      }
      if (multi?.map === 'dark') {
        texture(multi.skin).then((t) => {
          if (!t) return;
          t = t.clone();
          t.channel = 1;
          t.needsUpdate = true;
          material.userData = { ...material.userData, engineDark: t };
        });
      }
      // its other Multi maps and its env map (server texture-passes.ts; engine/texture-passes.js)
      const passes = !overlay && slot ? figure.passes?.[slot] : null;
      const env = !overlay && slot ? figure.env?.[slot] : null;
      if (passes || env) applyTexturePasses(material, { maps: passes ?? [], env }, texture);
      // the NIF's own environment map (nifmesh envTexture); an untextured part is then drawn in its material colour
      // (CSRred: black + the red sphere map), not the figure programs' white texel
      if (part.envTexture && !env) {
        material.userData = { ...material.userData, enginePasses: { ...(material.userData.enginePasses ?? {}), env: part.envTexture } };
        if (!material.map) material.userData.figureMaterialColour = true;
        // no NiAlphaProperty: the 0.75 material alpha blends nothing (real stone (51, 4, 4), opaque over the ground)
        if (!part.material.userData?.alphaProperty && !part.material.alphaTest) { material.transparent = false; material.opacity = 1; material.depthWrite = true; }
      }
      if (skin) {
        material.name = skin;
        // a dyed item colours its slot (rig.js equipmentFor) as the client's tint material does: the mask selector
        // (server fig3.ts tintSelector) says how much of the texel keeps its own colour; none colours it all
        if (tints?.[slot]) material.userData = { ...material.userData, engineTint: tints[slot], engineTintMask: tintMasks?.[slot] ?? null, engineTintBias: tintBias ?? 0, engineTintPale: pale };
        // a cloak shows its wearer's guild or keep emblem (see rig.js applyEmblems)
        if (slot === 'cloak') material.userData = { ...material.userData, emblemSlot: 'cloak', emblemInsigniaUv: insigniaUv };
        // hair: the client's hair shader reads vertex colours as data (see nifmesh.js); as colour they paint rainbow bands
        if (/hair/i.test(skin)) material.vertexColors = false;
        // A Catacombs armour skin is drawn opaque: ps_MaterialShader1x writes alpha sat(texel.a - pass alpha + 1),
        // and no pskins row sets "Pass Alpha" (fig3.ts tintSelector). Drawn as alpha it cuts holes in the body.
        if (!overlay && (!/hair|cloak/i.test(skin) || bodyClass)) { material.alphaTest = 0; material.transparent = false; material.depthWrite = true; }
        // fig3 hair is drawn with the client's MaterialHair, whose constructor (game1127 0x4aa47b) turns alpha testing
        // on (render state 15 = 1) with ALPHAFUNC GREATER (25 = 5) and ALPHAREF 0x80 (24): the skin's alpha cuts the
        // hairline out. Drawn opaque, the cut-away parts of the texture show as a flat block.
        if (hairShader) { material.alphaTest = 0x80 / 255; material.transparent = false; material.depthWrite = true; }
        if (overlay) {
          // Drawn after the opaque base on the same vertices, so it passes the depth test
          // exactly where the base is visible and shows the face through its alpha.
          material.transparent = true;
          material.depthWrite = false;
          material.alphaTest = 0.02;
        }
        (base ? texture(base).then((t) => t ?? texture(skin)) : texture(skin)).then((t) => {
          if (!t) return;
          if (uvSet) { t = t.clone(); t.channel = uvSet; t.needsUpdate = true; }
          material.map = t;
          material.emissiveMap = t;
          material.needsUpdate = true;
        });
      }
      box.union(part.geometry.boundingBox.clone().applyMatrix4(part.matrix));
      return { geometry: part.geometry, material, matrix: part.matrix, name: overlay ? `${part.name} (face)` : part.name };
    });
    if (!out.length) throw new Error(`figure ${figure.fig3?.name ?? figure.nif} has no drawable meshes (${parts.length} parts, ${selected.length} selected)`);
    // the template keeps its file for the animators made later (game/rig.js), not the geometry already built from it
    return { parts: out, box, header: nif.header, animator, shown, nif: compactNif(nif), selected: selected.map((e) => e.part), figure };
  }
  return { load, texture };
}

// ---------------------------------------------------------------------------
// layer

// A spawn's matrices from it.mob (x, y, heading, size), it.z and it.frame: `matrix` (DAoC
// space, for the figure and the selection box) and `pin` (scene space).
// DOL headings: 4096 units per turn, 0 = facing +Y (south), turning towards -X. Figures face
// -Y in NIF space, which the Y flip (NIF -> DAoC handedness, as for fixtures) turns to +Y.
const UP = new THREE.Vector3(0, 1, 0);

// DAoC-space matrix of a figure standing at zone position (x, y, z) facing DOL `heading`, in
// `frame`, lying over by `tilt` radians and drawn at `scale`; draw it with P. Written into `out` when given (called per
// creature per frame: no temporaries; `out` must not be `frame`).
const fmT = new THREE.Matrix4(), fmR = new THREE.Matrix4();
export function figureMatrix(frame, x, y, z, heading, scale = 1, tilt = 0, out = new THREE.Matrix4()) {
  const turn = (heading / 4096) * Math.PI * 2;
  const at = out.copy(frame).multiply(fmT.makeTranslation(x, y, z)).multiply(fmR.makeRotationZ(turn));
  if (tilt) at.multiply(fmR.makeRotationX(tilt));
  return at.multiply(fmT.makeScale(scale, -scale, scale));
}

function placeSpawn(it) {
  const { mob, z, frame, figure } = it;
  const turn = (mob.heading / 4096) * Math.PI * 2;
  // How far the frame turns about Z, for the pin, which is placed in scene space.
  const frameTurn = Math.atan2(frame.elements[1], frame.elements[0]);
  const at = frame.clone().multiply(new THREE.Matrix4().makeTranslation(mob.x, mob.y, z));
  if (it.isPin) it.matrix = at; // the selection box is a default-size box at the spawn point
  else {
    const scale = (figure?.scale ?? 1) * (mob.size > 0 ? mob.size / 50 : 1);
    // it.tilt (radians) lays a figure over on its side, for the game's corpses.
    at.multiply(new THREE.Matrix4().makeRotationZ(turn));
    if (it.tilt) at.multiply(new THREE.Matrix4().makeRotationX(it.tilt));
    it.matrix = at.multiply(new THREE.Matrix4().makeScale(scale, -scale, scale));
  }
  it.pin = new THREE.Matrix4().compose(new THREE.Vector3(mob.x, mob.y, z).applyMatrix4(frame).applyMatrix4(P), new THREE.Quaternion().setFromAxisAngle(UP, -turn - frameTurn), new THREE.Vector3(1, 1, 1));
}

const tmpMatrix = new THREE.Matrix4();
// Redraws spawns after their it.mob / it.z changed (the zone editor moves them).
const MOB_CELL = 4096; // zone units: creatures are drawn in meshes per cell of the map

export function updateSpawns(items) {
  const dirty = new Set();
  for (const it of items) {
    placeSpawn(it);
    Object.assign(it.info, { x: Math.round(it.mob.x), y: Math.round(it.mob.y), z: Math.round(it.z), heading: it.mob.heading });
    for (const inst of it.instances || []) {
      inst.mesh.setMatrixAt(inst.index, it.hidden || it.proxied ? HIDDEN : inst.partMatrix ? tmpMatrix.copy(P).multiply(it.matrix).multiply(inst.partMatrix) : it.pin);
      dirty.add(inst.mesh);
    }
  }
  const now = performance.now();
  for (const mesh of dirty) {
    mesh.instanceMatrix.needsUpdate = true;
    // The bounding sphere walks every instance, and creatures turning and walking dirty their meshes every frame:
    // it is refreshed once a second, with room for what moves in between.
    if (!mesh.boundingSphere || now - (mesh.userData.sphereAt ?? 0) > 1000) {
      mesh.userData.sphereAt = now;
      mesh.computeBoundingSphere();
      mesh.boundingSphere.radius += 800;
    }
  }
}

// `onMesh` is called for every mesh added to `layer` (its userData.items are the spawns it draws); loading stops once `isCurrent` fails.
// `frame` maps zone coordinates into the scene (see zoneFrame; dungeons are turned round).
// Figures with an idle loop animate through `layer.userData.animate(seconds, eye)`, which
// the viewer calls every frame while the layer is shown. Only figures with a spawn within
// ANIMATE_RANGE of the eye (three space) are posed; from further out the motion is not
// visible, and posing every figure in a zone costs several milliseconds a frame.
// `figureFor(figure, model)`: the figure a spawn is drawn with (the game's figure versions, game/gameprefs.js; once per model).
// `url`: another list of spawns in the same shape (the game's Arena pool, server zone-viewer/arena.ts).
export async function loadMobLayer(zone, layer, { onMesh = () => {}, isCurrent = () => true, frame = new THREE.Matrix4(), figureFor = null, url = null } = {}) {
  const res = await fetch(apiUrl(url ?? `zone/${zone.zone.id}/mobs`));
  const data = await res.json();
  if (!res.ok) throw new Error(data.error || res.statusText);
  const mobs = data.mobs;
  const figures = data.models || {};
  if (figureFor) for (const [model, figure] of Object.entries(figures)) figures[model] = figureFor(figure, Number(model));
  if (!mobs.length) return { count: 0, figures: 0 };

  const items = mobs.map((mob) => {
    // Spawns without a height (Z = 0) stand on the terrain where there is one.
    const z = mob.z || zone.sampleHeight?.(mob.x, mob.y) || 0;
    const realm = REALM[mob.realm] ?? REALM[0];
    const figure = figures[mob.model] || null;
    const it = {
      mob, figure, z, z0: z, realm, frame,
      pathId: mob.pathId || null, // its path is shown while it is selected
      // As stored, for the editor to tell moved spawns apart and to check before saving.
      stored: { x: mob.x, y: mob.y, z: mob.z, heading: mob.heading },
      link: { href: `/edit/mob?id=${encodeURIComponent(mob.id)}`, text: 'Open in mob editor' },
      info: {
        kind: mob.classType && !/GameNPC$/.test(mob.classType) ? `Mob (${mob.classType.split('.').pop()})` : 'Mob',
        name: mob.name,
        level: mob.level,
        realm: realm.name,
        guild: mob.guild || undefined,
        x: mob.x, y: mob.y, z: Math.round(z),
        heading: mob.heading,
        size: mob.size || undefined,
        'roam range': mob.roam > 0 ? mob.roam : undefined,
        model: figure ? `${mob.model} (${figure.name})` : mob.model,
        figure: figure?.nif,
        'npc template': mob.templateId || undefined,
        path: mob.pathId || undefined,
        'mob id': mob.id,
      },
    };
    placeSpawn(it);
    return it;
  });

  const byFigure = new Map();
  const pins = [];
  const bare = []; // spawns drawn as nothing (no stand-in pin): still creatures, so returned to the caller
  for (const it of items) {
    if (!it.figure) { it.info.figure = 'no figure for this model id'; pins.push(it); continue; }
    const key = it.figure.model;
    if (!byFigure.has(key)) byFigure.set(key, { figure: it.figure, items: [] });
    byFigure.get(key).items.push(it);
  }

  const animated = [];
  // Read from the spawn's current matrix, since the zone editor can move spawns.
  const at = new THREE.Vector3();
  const anyNear = (spawns, eye) => {
    for (const it of spawns) if (at.setFromMatrixPosition(it.matrix).applyMatrix4(P).distanceToSquared(eye) < ANIMATE_RANGE * ANIMATE_RANGE) return true;
    return false;
  };
  // A figure none of whose meshes is drawn (all culled past the figure range, or every spawn hidden: the game's dead,
  // creatures drawn by their own figure, and every spawn while playing on a server) is not posed: nothing would show it.
  const anyShown = (meshes, spawns) => {
    let mesh = false;
    for (const m of meshes) if (m.visible) { mesh = true; break; }
    if (!mesh) return false;
    for (const it of spawns) if (!it.hidden && !it.proxied) return true;
    return false;
  };
  let posedAt = -Infinity;
  let culledAt = -Infinity;
  layer.userData.animate = (seconds, eye) => {
    // Creatures out past the figure clip distance are not drawn (fog has swallowed them anyway); checked ten times a second.
    if (eye && seconds - culledAt > 0.1) {
      culledAt = seconds;
      const range = layer.userData.figureRange ?? Infinity; // (the game sets it)
      for (const mesh of layer.children) {
        if (!mesh.userData.mobs || !mesh.boundingSphere) continue;
        at.copy(mesh.boundingSphere.center);
        mesh.visible = at.distanceTo(eye) - mesh.boundingSphere.radius < range;
      }
    }
    // Idle loops are slow; posing at 30 Hz is indistinguishable and halves the skinning.
    if (seconds - posedAt < 1 / 30) return;
    posedAt = seconds;
    for (const { model, items: spawns, meshes } of animated) {
      if (!anyShown(meshes, spawns)) continue;
      if (eye && !anyNear(spawns, eye)) continue;
      model.animator.update(seconds, model.shown);
    }
  };

  const loader = createFigureLoader(data.animNodes || []);
  const groups = [...byFigure.values()];
  let drawn = 0;
  const worker = async () => {
    while (groups.length && isCurrent()) {
      const g = groups.shift();
      let model = null;
      try {
        model = await loader.load(g.figure);
      } catch (e) {
        for (const it of g.items) it.info.figure = `${g.figure.nif}: ${e.message}`;
      }
      if (!isCurrent()) return;
      if (!model) {
        // a figure with nothing to draw (marker NPCs such as model 1923 'Catacombs Teleport NPC', CorpseLightNode.NIF;
        // classic figures whose parts game1127 all hides by name) gets no stand-in, as remote.js noModel: the real
        // client draws no body there, only the figure's Mon Effect (heroes.js)
        const why = g.items[0]?.info.figure ?? '';
        if (why.includes('no drawable meshes') || why.includes(ALL_PARTS_HIDDEN)) {
          for (const it of g.items) { it.isPin = true; it.noModel = true; placeSpawn(it); bare.push(it); }
        } else pins.push(...g.items);
        continue;
      }
      if (!isCurrent()) return;
      // One instanced mesh per figure part and map cell, so the ones out of view are skipped whole (a mesh for the whole
      // zone always has something on screen, and costs every creature's vertices every frame).
      const cells = new Map();
      for (const it of g.items) {
        const key = `${Math.floor(it.mob.x / MOB_CELL)},${Math.floor(it.mob.y / MOB_CELL)}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push(it);
      }
      const meshes = [];
      for (const part of model.parts) {
        let first = true;
        for (const items of cells.values()) {
          const mesh = new THREE.InstancedMesh(part.geometry, part.material, items.length);
          items.forEach((it, i) => {
            mesh.setMatrixAt(i, tmpMatrix.copy(P).multiply(it.matrix).multiply(part.matrix));
            (it.instances ??= []).push({ mesh, index: i, partMatrix: part.matrix });
          });
          mesh.instanceMatrix.needsUpdate = true;
          mesh.computeBoundingSphere();
          mesh.userData.ownsGeometry = mesh.userData.ownsMaterial = first; // the cells share them: the first frees them
          first = false;
          mesh.userData.mobs = true;
          mesh.userData.items = items;
          mesh.name = `${g.figure.nif} ${part.name}`;
          layer.add(mesh);
          meshes.push(mesh);
          onMesh(mesh);
        }
      }
      for (const it of g.items) it.model = model;
      if (model.animator) animated.push({ model, items: g.items, meshes });
      drawn++;
    }
  };
  await Promise.all(Array.from({ length: 6 }, worker));
  if (isCurrent() && pins.length) addPins(pins, layer, onMesh);
  return { count: mobs.length, figures: drawn, pins: pins.length, animated: animated.length, bare };
}

function addPins(items, layer, onMesh) {
  const material = new THREE.MeshLambertMaterial({ color: 0xffffff });
  const mesh = new THREE.InstancedMesh(pinGeometry(), material, items.length);
  mesh.userData.ownsGeometry = mesh.userData.ownsMaterial = true;
  mesh.userData.mobs = true;
  const color = new THREE.Color();
  items.forEach((it, i) => {
    it.isPin = true;
    it.instances = [{ mesh, index: i }];
    placeSpawn(it);
    mesh.setMatrixAt(i, it.pin);
    mesh.setColorAt(i, color.setHex(it.realm.color));
  });
  mesh.instanceMatrix.needsUpdate = true;
  mesh.instanceColor.needsUpdate = true;
  mesh.computeBoundingSphere();
  mesh.userData.items = items;
  mesh.name = 'mob spawns';
  layer.add(mesh);
  onMesh(mesh);
}
