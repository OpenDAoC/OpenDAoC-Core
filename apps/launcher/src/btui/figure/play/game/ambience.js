// game1127's music, zone ambience, footsteps and clip sounds (the server side is zone-viewer/zone-sounds.ts).
//
// MUSIC: one mp3 stream (the mixer 0x2312948 +0x58..+0x83; 0x55b83e opens a stream, closing the one before), at the
// Music volume (+0x24) x its own volume (+0x6c); a stream faded to 0 is closed (0x55a667). Who starts it:
//   - entering the world (0x442c1e, while music is on [0x231294b]): the stream is closed, then zones.dat
//     [regionNNN] entry_music (through proxy_region; a number = a cc_mp3s.csv ID#; default mp3_Enter_Albion) plays
//     once at volume 1 (0x554a93). game1127 reloads the world on a region change, not on a zone crossing.
//   - AttackMode 0x74 (0x419cd8): on -> 0x425a8f: outside region 27, unless mp3_Combat1 / mp3_Combat2 is the current
//     stream and not fading out, mp3_Combat2 or (rand % 100 >= 50) mp3_Combat1 plays looped at volume 1; off ->
//     0x425ae5: the current combat mp3 fades to 0 over 2 s.
//   - RegionSound 0xEF kind 2 (0x41aa27 -> 0x4548da): cc_music.csv row `value` plays once, unless a stream is playing.
//   - sounds.dat type 3 lines (0x55b83e(volume, no loop) each time the line fires; the same mp3 still playing only
//     takes the new volume).
//   - the Music option Off (0x451821(0)) closes the stream.
// AMBIENCE (0x4543f0 each frame -> 0x559509 -> 0x559bfd for each of the zone's 64 sound regions; sounds.dat by
// zone-sounds.ts parseSoundsDat): see ZoneAmbience.updateRegion. Ambient voices are flat (0x554aec -> 0x554a26: no
// position), on the region's sound_type mixer category (1 Ambient Sounds, 2 Ambient Music, 3 Sounds; 0x55ac5e).
// FOOTSTEPS (0x42d398, only for ourselves): see footStep.
// CLIP SOUNDS (animsound.csv, 0x42c2fb): see clipSoundKind.
import { apiUrl } from '../zone-viewer/api.js';
import { rangeValue } from './spellfx-rules.js';

// ---- rules (unit-tested in ambience.test.ts)

// 0x559bfd: the time of day [0x999490] (seconds) as HHMM, which sounds.dat start / end are written in
export const hhmm = (sec) => { const s = Math.max(0, Math.trunc(sec)) % 86400; return Math.trunc(s / 3600) * 100 + Math.trunc((s % 3600) / 60); };

// 0x559bfd: a line's start / end window (start 0: always, whatever the end; start > end wraps midnight)
export function inTimeWindow(start, end, t) {
  if (!start) return true;
  if (start < end) return start <= t && t <= end;
  return t >= start || t <= end;
}

// 0x5599f1 / 0x559af7: rect (0) left <= x <= right, top <= y <= bottom; circle (1) within the radius
export function inShape(s, x, y) {
  if (s.circle) return (s.a - x) ** 2 + (s.b - y) ** 2 <= s.c * s.c;
  return s.a <= x && x <= s.c && s.b <= y && y <= s.d;
}

// 0x559bfd: a region plays where the player is inside no xShape and inside a Shape (or zone_wide_sounds)
export const regionActive = (r, x, y) => !r.xshapes.some((s) => inShape(s, x, y)) && (r.zoneWide || r.shapes.some((s) => inShape(s, x, y)));

// 0x559bfd with 0x58a091 (trunc(sky+0x1a34 x 100), the delayed storm ramp: weather.js stormRamp, 0 in hot zones) and
// 0x58ad00 (sky+0x48, the truncated temperature; 50 without a sky): rain = storm >= 1 and 40 <= T <= 69, snow =
// storm >= 1 and T <= 29.
export function weatherFlags(ramp, temperature) {
  const storm = Math.trunc((ramp || 0) * 100), T = Math.trunc(temperature ?? 50);
  return { rain: storm >= 1 && T >= 40 && T <= 69, snow: storm >= 1 && T <= 29 };
}
// a line's weather: 0 any, 1 clear, 2 rain, 3 snow
export function weatherOk(w, { rain, snow }) {
  if (rain ? !(w === 2 || w === 0) : w === 2) return false;
  if (snow ? !(w === 3 || w === 0) : w === 3) return false;
  return true;
}
// a line's environment: 0 any, 1 above water, 2 under water ([player+0x68], weather.js isUnderwater)
export const envOk = (env, underwater) => (underwater ? env === 2 || env === 0 : env !== 2);

// 0x559bfd [region+0x3c78]: zone 245's band (3 below z 28000, else 2 inside a 'clock' fixture (0x55a45b; not
// ported: 1), -1 elsewhere); a line plays when its extra is 0 or equals it
export const zoneBand = (zoneId, z) => (zoneId === 245 ? (z < 28000 ? 3 : 1) : -1);
export const extraOk = (extra, band) => extra === 0 || extra === band;

// 0x559558: low + trunc(rand / 32767 x (high - low)) seconds
export const rollPeriod = (low, high, r = Math.random()) => (high !== low ? low + Math.trunc(r * (high - low)) : low);

// 0x559618: a line's first timer (ms): instant_start 0 -> now, 1 -> now - period; a random line (type 1) without
// ignore_random_offset is put off by (rand % period) s + 1 s.
export function firstTimer(now, period, { instantStart = 0, type = 1, ignoreRandomOffset = false } = {}, r = Math.random()) {
  let t = instantStart === 1 ? now - period * 1000 : now;
  if (type === 1 && !ignoreRandomOffset && period > 0) t += Math.trunc(r * 32767) % period * 1000 + 1000;
  return t;
}

// The mixer category of a region's sound_type (0x55ac5e): 1 Ambient Sounds, 2 Ambient Music, 3 Sounds
export const AMBIENT_BUS = { 1: 'ambient', 2: 'ambientMusic', 3: 'effects' };

// The music the client picks (0x425a8f): mp3_Combat2, or mp3_Combat1 when rand % 100 >= 50; region 27 has none.
export function combatMusic(region, r = Math.random()) {
  if (region === 27) return null;
  return Math.trunc(r * 32767) % 100 >= 50 ? 'mp3_combat1' : 'mp3_combat2';
}

// 0x42d398, ourselves only. Stride edges as the hoof falls (mount.js hoofStep): f = trunc(base fps x clip time) mod
// frames of the clip playing, one flag (DAT_0245bdac); the flag rises at f >= frames / 2 and drops at 0 <= f < half.
// Only while the movement kind (0x42cff0) is walk 0, run 8, back 0xc, turn 0xd / 0xe, sneak 0x1c or 1, never on a
// steed (0x43f2e0), never models 1883-1885 ([obj+0x17f0] 0x75b..0x75d). On each edge, in order:
//   under water ([player+0x68]): rise nothing, drop 'underwater' (sound 985 + rand % 4, s_Swimstroke_Small(u)0N);
//   wading (0x434236: not swimming, the feet under the surface by less than 36): 'wet' (994 + rand % 4,
//     s_Step_InWaterSmall0N) on both edges;
//   swimming (0x4342b2): rise nothing, drop 'surface' (1002 + rand % 4, s_Swimstroke_Small0N);
//   else 'dirt': our creatures.csv kind 7 'move on dirt' (monsters col 15 set; players g_Step_OnDirtSmall) on both
//     edges (0x42e89d -> 0x454718, flat).
// Nothing while we sit on our own horse ([obj+0x1821]: its hooves sound instead, mount.js).
// Returns the step kind or null; `state` keeps the flag.
export const STEP_SOUNDS = { wet: 994, underwater: 985, surface: 1002 };
export function footStep(state, { clip, t = 0, moving = false, onSteed = false, onHorse = false, model = 0, underwater = false, wading = false, swimming = false }) {
  if (onSteed || !moving || !clip || (model > 0x75a && model < 0x75e)) return null;
  const frames = clip.frames || 1, base = clip.base || 15;
  const f = Math.trunc(base * t) % frames, half = Math.trunc(frames / 2);
  let rising;
  if (!state.on) { if (f < half) return null; state.on = true; rising = true; } else { if (f < 0 || f >= half) return null; state.on = false; rising = false; }
  if (underwater) return rising || onHorse ? null : 'underwater';
  if (onHorse) return null;
  if (wading) return 'wet';
  if (swimming) return rising ? null : 'surface';
  return 'dirt';
}
// 0x434236: wading = not swimming and surface - 36 < feet <= surface
export const isWading = (surface, y, swimming) => !swimming && surface != null && y <= surface && y > surface - 36;

// animsound.csv (0x42c2fb): the creatures.csv kind a figure's clip start plays, or -1. `rows` [{ set, anim, kind }].
export function clipSoundKind(rows, animSet, anim) {
  const r = rows?.find((x) => x.set === animSet && x.anim === anim);
  return r ? r.kind : -1;
}

// a pan text of cc_sounds.csv: 'C' 0, '.9L' -0.9, '.5R' 0.5, '.9L-.9R' a value in between
export function panValue(text, r = Math.random()) {
  const one = (s) => { const m = /^\s*([\d.]+)?\s*([LRC])/i.exec(s ?? ''); if (!m) return 0; const v = m[1] ? +m[1] : 1; return /c/i.test(m[2]) ? 0 : /l/i.test(m[2]) ? -v : v; };
  const parts = String(text ?? 'C').split(/(?<=[LRClrc])\s*-\s*/);
  if (parts.length < 2) return one(parts[0]);
  const a = one(parts[0]), b = one(parts[1]);
  return a + (b - a) * r;
}

// ---- playback

// A structure (spell-sounds.ts / zone-sounds.ts: sound, group, queue, mp3) as Web Audio voices on a bus, flat.
// `loop` (sounds.dat type 2, 0x554aec(.., 1)): a group is chosen once and its sound loops.
export class FlatVoices {
  constructor(audio) { this.audio = audio; this.live = new Set(); }

  pickRow(structs, name, depth = 0) {
    const s = structs?.[String(name).toLowerCase()];
    if (!s || depth > 8) return null;
    if (s.type === 'sound') return s.rows[Math.floor(Math.random() * s.rows.length)] ?? null;
    if (s.type === 'group' || s.type === 'queue') {
      const members = s.members.filter((m) => !/^s_(null|silence\(\d+\))$/i.test(m));
      const m = s.type === 'group' ? members[Math.floor(Math.random() * members.length)] : members[0];
      return m ? this.pickRow(structs, m, depth + 1) : null;
    }
    return null;
  }

  // Plays `name`; returns a voice { gain, ended, stop() } or null. A queue's members start `interval` ms apart.
  play(structs, name, { bus = 'effects', vol = 1, loop = false, start = null } = {}) {
    const a = this.audio;
    if (!a?.ctx || !a.buses?.[bus]) return null;
    const ctx = a.ctx;
    const gain = ctx.createGain();
    gain.gain.value = start ?? vol;
    gain.connect(a.buses[bus]);
    const voice = { gain, vol, sources: [], pending: 0, ended: false, stopped: false, timers: [] };
    voice.stop = () => {
      if (voice.stopped) return;
      voice.stopped = voice.ended = true;
      for (const t of voice.timers) clearTimeout(t);
      for (const s of voice.sources) { try { s.stop(); } catch { /* not started */ } }
      try { gain.disconnect(); } catch { /* already */ }
      this.live.delete(voice);
    };
    const finish = () => { if (--voice.pending <= 0 && !loop) voice.stop(); };
    const startRow = (row, delay) => {
      voice.pending++;
      const go = async () => {
        const buffer = await a.buffer(row.file);
        if (voice.stopped || !buffer) { finish(); return; }
        const src = ctx.createBufferSource();
        src.buffer = buffer;
        src.loop = loop;
        src.playbackRate.value = rangeValue(row.rate, Math.random(), 1);
        const g = ctx.createGain();
        g.gain.value = rangeValue(row.vol, Math.random(), 1);
        let node = src.connect(g);
        if (ctx.createStereoPanner && row.pan && row.pan !== 'C') { const p = ctx.createStereoPanner(); p.pan.value = panValue(row.pan); node = node.connect(p); }
        node.connect(gain);
        src.onended = finish;
        voice.sources.push(src);
        src.start();
      };
      const wait = delay + (loop ? 0 : Math.max(0, rangeValue(row.offset, Math.random(), 0)));
      if (wait > 0) voice.timers.push(setTimeout(go, wait)); else go();
    };
    const walk = (n, delay, depth) => {
      const s = structs?.[String(n).toLowerCase()];
      if (!s || depth > 8) return;
      if (s.type === 'sound') { const r = s.rows[Math.floor(Math.random() * s.rows.length)]; if (r) startRow(r, delay); return; }
      if (s.type === 'group') { const m = s.members[Math.floor(Math.random() * s.members.length)]; if (m) walk(m, delay, depth + 1); return; }
      if (s.type === 'queue') {
        let t = delay;
        for (const m of s.members) {
          const sil = /^s_silence\((\d+)\)$/i.exec(m);
          if (sil) { t += +sil[1]; continue; }
          walk(m, t, depth + 1);
          const iv = rangeValue(s.interval, Math.random(), 0);
          t += iv > 0 ? iv : 0;
        }
      }
    };
    if (loop) { const row = this.pickRow(structs, name); if (row) startRow(row, 0); } else walk(name, 0, 0);
    if (!voice.pending) { voice.stop(); return null; }
    this.live.add(voice);
    return voice;
  }

  // 0x559890 -> 0x55b238: the voice's level to `vol` over `secs`; a voice faded to 0 is dropped.
  fade(voice, vol, secs) {
    if (!voice || voice.ended) return;
    const g = voice.gain.gain, now = this.audio.ctx.currentTime;
    g.cancelScheduledValues(now);
    g.setValueAtTime(g.value, now);
    if (secs > 0) g.linearRampToValueAtTime(vol, now + secs); else g.setValueAtTime(vol, now);
    voice.target = vol;
    clearTimeout(voice.fadeTimer);
    if (vol <= 0) voice.fadeTimer = setTimeout(() => voice.stop(), Math.max(0, secs) * 1000 + 20);
  }

  stopAll() { for (const v of [...this.live]) v.stop(); }
}

// The one mp3 stream.
export class GameMusic {
  constructor(audio) {
    this.audio = audio;
    this.current = null; // { key, file, source, gain, loop, ended, fadingOut }
    this.ticket = 0;
  }

  get enabled() { return !!this.audio?.ctx && this.audio.volume.music > 0; }
  // 0x55b98a: the stream is playing (AIL status 4), whatever its volume
  playing() { return !!this.current && !this.current.ended; }
  // 0x554ac8: `key` is the current stream
  isCurrent(key) { return this.current?.key === key; }
  // 0x55ba64: playing and fading
  fading() { return this.playing() && !!this.current.fadeEnd && this.audio.ctx.currentTime < this.current.fadeEnd; }

  stop() {
    const c = this.current;
    this.current = null;
    this.ticket++;
    if (!c) return;
    c.ended = true;
    clearTimeout(c.fadeTimer);
    try { c.source?.stop(); } catch { /* not started */ }
    try { c.gain.disconnect(); } catch { /* already */ }
  }

  // 0x55b83e: the same mp3 still playing takes the new volume; else the stream before is closed and this one opens.
  play(key, file, { vol = 1, loop = false } = {}) {
    const a = this.audio;
    if (!this.enabled || !file) return;
    if (this.current?.key === key && this.playing()) { this.setVolume(vol); return; }
    this.stop();
    const ticket = this.ticket;
    const gain = a.ctx.createGain();
    gain.gain.value = vol;
    gain.connect(a.buses.music);
    const c = { key, file, gain, loop, ended: false, source: null, fadeEnd: 0 };
    this.current = c;
    a.mp3(file).then((buffer) => {
      if (ticket !== this.ticket || !buffer) { if (ticket === this.ticket) this.stop(); return; }
      const src = a.ctx.createBufferSource();
      src.buffer = buffer;
      src.loop = loop;
      src.connect(gain);
      src.onended = () => { if (this.current === c) { c.ended = true; this.current = null; try { gain.disconnect(); } catch { /* */ } } };
      c.source = src;
      src.start();
    });
  }

  setVolume(vol) {
    const c = this.current;
    if (!c) return;
    const g = c.gain.gain, now = this.audio.ctx.currentTime;
    g.cancelScheduledValues(now);
    g.setValueAtTime(vol, now);
    c.fadeEnd = 0;
  }

  // 0x55b9ed: to `vol` over `secs`; at 0 the stream is closed (0x55a667)
  fadeTo(vol, secs) {
    const c = this.current;
    if (!c) return;
    const g = c.gain.gain, now = this.audio.ctx.currentTime;
    g.cancelScheduledValues(now);
    g.setValueAtTime(g.value, now);
    g.linearRampToValueAtTime(vol, now + secs);
    c.fadeEnd = now + secs;
    clearTimeout(c.fadeTimer);
    if (vol <= 0) c.fadeTimer = setTimeout(() => { if (this.current === c) this.stop(); }, secs * 1000 + 20);
  }
}

// The client's music tables: combat / title mp3s, cc_music.csv, CC_events.csv (`sounds/music`).
let musicTables = null;
export function loadMusicTables() {
  musicTables ??= fetch(apiUrl('sounds/music')).then((r) => (r.ok ? r.json() : null)).catch(() => null);
  return musicTables;
}
let animSoundRows = null;
export function loadAnimSounds() {
  animSoundRows ??= fetch(apiUrl('sounds/animsound')).then((r) => (r.ok ? r.json() : null)).then((j) => j?.rows ?? []).catch(() => []);
  return animSoundRows;
}

const mp3Of = (structs, ref) => { const s = structs?.[String(ref ?? '').toLowerCase()]; return s?.type === 'mp3' ? s.file : null; };

// The zone's sounds.dat regions, run every frame (0x559bfd), plus the music the client starts by itself.
// a random line's timer, due or muted: a new period (ZoneAmbience.updateRegion); false while it is not due
function rerollLine(l, now) {
  if (!(l.muted || now - l.timer >= l.period * 1000)) return false;
  const was = l.muted;
  l.period = rollPeriod(l.s.low, l.s.high);
  l.timer = was ? now : l.timer + l.period * 1000;
  return true;
}

export class ZoneAmbience {
  constructor(audio) {
    this.audio = audio;
    this.voices = new FlatVoices(audio);
    this.music = new GameMusic(audio);
    this.zoneId = null;
    this.region = null; // the world region whose entry music played
    this.data = null;
    this.regions = [];
    this.ticket = 0;
    this.combatOn = false;
  }

  // A new zone (0x4543f0 when the player's zone changes; 0x5594d4 stops every region sound first).
  async load(zoneId) {
    if (zoneId === this.zoneId) return this.data;
    this.zoneId = zoneId;
    const ticket = ++this.ticket;
    this.voices.stopAll();
    this.regions = [];
    this.data = null;
    const data = await fetch(apiUrl(`sounds/zone/${zoneId}`)).then((r) => (r.ok ? r.json() : null)).catch(() => null);
    if (ticket !== this.ticket || !data) return null;
    this.data = data;
    const now = performance.now();
    this.regions = data.regions.map((r) => ({
      ...r, lastRandom: 0, weatherState: 0, underState: 0, mp3State: 0, mp3Flag: 0,
      lines: r.sounds.map((s) => {
        const period = rollPeriod(s.low, s.high);
        return { s, period, timer: firstTimer(now, period, { instantStart: r.instantStart, type: s.type, ignoreRandomOffset: r.ignoreRandomOffset }), voice: null, muted: false };
      }),
    }));
    return data;
  }

  // Entering a region's world (0x442c1e): close the stream, then the region's entry music once at volume 1.
  enterRegion(region) {
    if (region === this.region || !this.data) return;
    this.region = region;
    this.music.stop();
    const file = mp3Of(this.data.structs, this.data.entryMusic);
    if (file) this.music.play(this.data.entryMusic, file, { vol: 1 });
  }

  // AttackMode 0x74 (0x419cd8): on -> 0x425a8f, off -> 0x425ae5
  async attackMode(on, region) {
    if (on === this.combatOn) return;
    this.combatOn = on;
    const t = await loadMusicTables();
    const isCombat = this.music.isCurrent('mp3_combat1') || this.music.isCurrent('mp3_combat2');
    if (!on) { if (isCombat) this.music.fadeTo(0, 2); return; }
    if (isCombat && !this.music.fading()) return;
    const key = combatMusic(region);
    const file = key && mp3Of(t?.structs, key);
    if (file) this.music.play(key, file, { vol: 1, loop: true });
  }

  // RegionSound 0xEF (0x41aa27): kind 1 the realm's level-up (CC_events.csv row `value` kind 0, flat), kind 2 the
  // music set `value` (cc_music.csv) unless a stream is playing.
  async regionSound(kind, value) {
    const t = await loadMusicTables();
    if (!t) return;
    if (kind === 2) {
      if (this.music.playing()) return;
      const name = t.music?.[value];
      const file = mp3Of(t.structs, name);
      if (file) this.music.play(String(name).toLowerCase(), file, { vol: 1 });
    } else if (kind === 1) {
      const name = t.events?.[value]?.[0];
      if (name && this.audio.volume.effects) this.voices.play(t.structs, name, { bus: 'effects', vol: 1 });
    }
  }

  // One frame: `env` { x, y, z (zone units), sec (time of day), rain, snow, underwater }
  update(env) {
    if (!this.audio?.ctx || !this.regions.length) return;
    const now = performance.now();
    const ctx = { ...env, now, t: hhmm(env.sec), band: zoneBand(this.zoneId, env.z ?? 0), mp3: this.music.playing() };
    for (const r of this.regions) this.updateRegion(r, ctx);
  }

  // 0x559bfd for one region
  updateRegion(r, c) {
    if (!r.sounds.length && !r.shapes.length) return;
    for (const l of r.lines) if (l.voice?.ended) l.voice = null;
    const bad = c.rain || c.snow;
    const wState = bad ? 1 : 2, uState = c.underwater ? 1 : 2, mState = c.mp3 ? 1 : 2;
    const weatherChanged = !!r.weatherState && wState !== r.weatherState;
    const underChanged = !!r.underState && uState !== r.underState;
    const mp3Changed = !!r.mp3State && mState !== r.mp3State;
    r.weatherState = wState; r.underState = uState; r.mp3State = mState;
    if (c.mp3 && r.mp3Flag === 0) r.mp3Flag = 1;
    // the mp3 just ended in a fade_on_mp3 region: the random lines' timers start again
    const reset = r.fadeOnMp3 !== 0 && !c.mp3 && r.mp3Flag === 1;
    const bus = AMBIENT_BUS[r.soundType] ?? 'ambient';
    const structs = this.data?.structs;
    if (!regionActive(r, c.x, c.y)) {
      // outside: everything fades out over fade_time; the random timers keep running (methods, not closures: most
      // regions are outside every frame)
      for (const l of r.lines) {
        this.fadeLine(l, 0, r.fadeTime);
        if (extraOk(l.s.extra, c.band) && l.period > 0 && l.timer <= c.now) rerollLine(l, c.now);
      }
    } else {
      const fade = (l, vol, secs) => this.fadeLine(l, vol, secs);
      const refade = (l, changed, secs) => { if (changed && l.voice) fade(l, l.s.vol, l.s.type === 2 ? secs : 0); };
      // the weather / water gates of a line: false (and faded out) when it may not play
      const gates = (l) => {
        if (r.fadeOnMp3 > 0 && c.mp3) { fade(l, 0, r.fadeOnMp3Time); return false; }
        if (!weatherOk(l.s.weather, c)) { fade(l, 0, r.fadeOnWeatherTime); return false; }
        refade(l, weatherChanged, r.fadeOnWeatherTime);
        if (!envOk(l.s.env, c.underwater)) { fade(l, 0, r.fadeOnUnderwaterTime); return false; }
        refade(l, underChanged, r.fadeOnUnderwaterTime);
        return true;
      };
      const reroll = (l) => rerollLine(l, c.now);
      for (const l of r.lines) {
        if (!extraOk(l.s.extra, c.band)) continue;
        if (l.period >= 1) {
          if (reset) { l.timer = r.instantStart === 1 ? c.now - l.period * 1000 : c.now; continue; }
          if (l.timer > c.now || !gates(l) || !reroll(l)) continue;
        }
        if (!inTimeWindow(l.s.start, l.s.end, c.t)) { if (l.s.type === 2 && l.voice) fade(l, 0, r.fadeTime); continue; }
        if (!gates(l)) continue;
        if (l.voice && !l.voice.ended) continue;
        if (l.s.type === 1) {
          if ((r.spacing && c.now - r.lastRandom < r.spacing * 1000) || l.s.chance < Math.trunc(Math.random() * 32767) % 100) continue;
          r.lastRandom = c.now;
        }
        if (l.s.type === 2) {
          l.voice = this.voices.play(structs, l.s.ref, { bus, vol: l.s.vol, loop: true, start: 0.0078 });
          if (l.voice) this.voices.fade(l.voice, l.s.vol, mp3Changed && r.fadeOnMp3 > 0 ? r.fadeOnMp3Time : r.fadeTime);
          l.muted = false;
        } else if (l.s.type === 3) {
          const file = mp3Of(structs, l.s.ref);
          if (file) this.music.play(l.s.ref, file, { vol: l.s.vol });
        } else {
          l.voice = this.voices.play(structs, l.s.ref, { bus, vol: l.s.vol });
          l.muted = false;
        }
      }
    }
    if (!c.mp3 && r.mp3Flag === 1) r.mp3Flag = 0;
  }

  fadeLine(l, vol, secs) { if (l.voice && l.s.type !== 3) { this.voices.fade(l.voice, vol, secs); l.muted = vol <= 0; } }

  // leaving the world: everything stops; the next world loads its zone and plays its entry music again
  stop() { this.ticket++; this.voices.stopAll(); this.music.stop(); this.region = null; this.combatOn = false; this.regions = []; this.zoneId = null; this.data = null; }
  dispose() { this.stop(); }
}
