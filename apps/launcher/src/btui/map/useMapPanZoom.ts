import { useState, useEffect, useMemo, useRef } from "react";
import regionData from "../../data/region_data.json";
import { MapMarkerType } from "../components/MapMarker";
import { MapMarker } from "../../models/Quest";

const MIN_MAP_SCALE = 0.1;
const MAX_MAP_SCALE = 5;
const VIEW = 588;
// Minimum pixels of content that must remain visible at each viewport edge.
const PAN_MIN_VISIBLE = 150;
// Idle time after the last transform write before the compositor hint is dropped.
const WILL_CHANGE_IDLE_MS = 200;

interface UseMapPanZoomProps {
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  playerInfo: any;
  stateMarkers: MapMarker[];
  allZones: any[];
  overviewRealm?: number;
  overviewFocusZoneId?: number;
  overviewFrontiersOnly?: boolean;
  initialTransform?: { x: number; y: number; scale: number };
  /** Ref to the inner transform div inside RealmOverviewMap. When provided,
   *  drag updates write directly to the DOM element's style instead of going
   *  through React state, eliminating per-frame re-renders during drag. */
  dragElementRef?: React.RefObject<HTMLElement | null>;
}

export const useMapPanZoom = ({
  showRealmOverview,
  showingFrontiers,
  playerInfo,
  stateMarkers,
  allZones,
  overviewRealm,
  overviewFocusZoneId,
  overviewFrontiersOnly,
  initialTransform,
  dragElementRef,
}: UseMapPanZoomProps) => {
  const realmToShow = useMemo(() => {
    if (overviewRealm && overviewRealm > 0) {
      return overviewRealm;
    }

    if (playerInfo?.regionName) {
      const regionRealm = Number(
        Object.keys(regionData).find(
          (key) =>
            (regionData[key as keyof typeof regionData] as any).RegionName ===
            playerInfo.regionName,
        ),
      );
      if (Number.isFinite(regionRealm) && regionRealm > 0) {
        return regionRealm;
      }
    }

    return playerInfo?.realm;
  }, [overviewRealm, playerInfo?.realm, playerInfo?.regionName]);

  // ── Content bounds for pan clamping ─────────────────────────────────────
  const contentBounds = useMemo(() => {
    if (!showRealmOverview && !showingFrontiers) {
      return {
        worldWidth: VIEW,
        worldHeight: VIEW,
      };
    }

    const baseScale = VIEW / 8;
    const playerRegion = realmToShow
      ? regionData[realmToShow.toString() as keyof typeof regionData]
      : null;
    const playerRegionZones = playerRegion?.Zones ?? [];
    const zonesToUse: any[] = showingFrontiers
      ? allZones
      : overviewFrontiersOnly
        ? playerRegionZones.filter((zone: any) => zone.IsFrontiers)
        : playerRegionZones;
    if (!zonesToUse.length) return null;
    const minOX = Math.min(...zonesToUse.map((z: any) => z.OffsetX));
    const maxOX = Math.max(...zonesToUse.map((z: any) => z.OffsetX));
    const minOY = Math.min(...zonesToUse.map((z: any) => z.OffsetY));
    const maxOY = Math.max(...zonesToUse.map((z: any) => z.OffsetY));
    return {
      worldWidth: (maxOX - minOX) * baseScale + VIEW,
      worldHeight: (maxOY - minOY) * baseScale + VIEW,
    };
  }, [
    allZones,
    overviewFrontiersOnly,
    showRealmOverview,
    showingFrontiers,
    realmToShow,
  ]);

  const clampPan = (
    x: number,
    y: number,
    scale: number,
  ): { x: number; y: number } => {
    if (!contentBounds) return { x, y };
    const contentW = contentBounds.worldWidth * scale;
    const contentH = contentBounds.worldHeight * scale;
    if (
      contentBounds.worldWidth === VIEW &&
      contentBounds.worldHeight === VIEW
    ) {
      return {
        x: Math.min(0, Math.max(VIEW - contentW, x)),
        y: Math.min(0, Math.max(VIEW - contentH, y)),
      };
    }

    return {
      x: Math.min(
        VIEW - PAN_MIN_VISIBLE,
        Math.max(PAN_MIN_VISIBLE - contentW, x),
      ),
      y: Math.min(
        VIEW - PAN_MIN_VISIBLE,
        Math.max(PAN_MIN_VISIBLE - contentH, y),
      ),
    };
  };

  const defaultTransform = useMemo(
    () =>
      showRealmOverview || showingFrontiers
        ? { x: -413, y: 262, scale: 0.176 }
        : { x: 0, y: 0, scale: 1 },
    [showRealmOverview, showingFrontiers],
  );
  const [mapTransform, setMapTransform] = useState(
    initialTransform ?? defaultTransform,
  );
  const [isDragging, setIsDragging] = useState(false);
  const [dragDistance, setDragDistance] = useState(0);
  const prevShowRealmOverviewRef = useRef(false);
  const restoredInitialTransformRef = useRef(!!initialTransform);

  // ── Smooth animation refs ─────────────────────────────────────────────────
  // isDraggingRef avoids stale-closure issues in mousemove handlers.
  const isDraggingRef = useRef(false);
  // dragStartRef tracks the last mouse position so dx/dy are always current.
  const dragStartRef = useRef({ x: 0, y: 0 });
  // When dragElementRef is provided, dragTransformRef tracks the live position
  // during drag so we can sync it back to React state on release.
  const dragTransformRef = useRef({
    ...(initialTransform ?? defaultTransform),
  });
  // Accumulated drag distance (for click-vs-drag detection), synced to state on release.
  const dragDistanceAccRef = useRef(0);
  // zoomTargetRef is the accumulated *destination* for zoom animations.
  // Wheel events write here; the lerp loop reads from it each frame.
  const zoomTargetRef = useRef(initialTransform ?? defaultTransform);
  const zoomRafRef = useRef<number | null>(null);
  const momentumRafRef = useRef<number | null>(null);
  // Recent drag deltas used to compute throw-velocity on release.
  const velSamplesRef = useRef<Array<{ dx: number; dy: number; t: number }>>(
    [],
  );
  // Pending drag delta — accumulated from raw mousemove, flushed once per RAF frame.
  const pendingDragRef = useRef({ dx: 0, dy: 0, dist: 0 });
  const dragRafRef = useRef<number | null>(null);
  const willChangeTimeoutRef = useRef<number | null>(null);

  // Cancel all running animations on unmount.
  useEffect(() => {
    return () => {
      if (zoomRafRef.current !== null) cancelAnimationFrame(zoomRafRef.current);
      if (momentumRafRef.current !== null)
        cancelAnimationFrame(momentumRafRef.current);
      if (dragRafRef.current !== null) cancelAnimationFrame(dragRafRef.current);
      if (willChangeTimeoutRef.current !== null)
        window.clearTimeout(willChangeTimeoutRef.current);
    };
  }, []);

  // Sync dragTransformRef from React state when no animation is running.
  // This keeps it current for zoom/momentum that start without a prior drag.
  useEffect(() => {
    if (
      zoomRafRef.current === null &&
      momentumRafRef.current === null &&
      !isDraggingRef.current
    ) {
      dragTransformRef.current = { ...mapTransform };
      zoomTargetRef.current = { ...mapTransform };
    }
  }, [mapTransform]);

  // ── Helpers ───────────────────────────────────────────────────────────────

  /**
   * `will-change: transform` stops the compositor re-rasterising mid-gesture,
   * but a layer left carrying it keeps painting its cached texture scaled up,
   * so everything inside goes blurry once zoomed. Only the zone holding the
   * player escaped that, because the player marker's constant repaints forced
   * a fresh raster. So the hint goes on for the gesture and comes off shortly
   * after the map settles, which re-rasters at the scale actually on screen.
   */
  const markTransformActive = () => {
    const element = dragElementRef?.current;
    if (!element) return;

    element.style.willChange = "transform";
    if (willChangeTimeoutRef.current !== null) {
      window.clearTimeout(willChangeTimeoutRef.current);
    }
    willChangeTimeoutRef.current = window.setTimeout(() => {
      willChangeTimeoutRef.current = null;
      if (dragElementRef?.current) {
        dragElementRef.current.style.willChange = "auto";
      }
    }, WILL_CHANGE_IDLE_MS);
  };

  /** Write transform directly to the DOM element, bypassing React entirely. */
  const applyTransformToDom = (t: { x: number; y: number; scale: number }) => {
    if (dragElementRef?.current) {
      markTransformActive();
      dragElementRef.current.style.transform = `translate3d(${t.x}px, ${t.y}px, 0) scale(${t.scale})`;
    }
  };

  const stopMomentum = () => {
    if (momentumRafRef.current !== null) {
      cancelAnimationFrame(momentumRafRef.current);
      momentumRafRef.current = null;
    }
  };

  /** Start the lerp loop that smoothly moves mapTransform toward zoomTargetRef. */
  const startZoomLerp = () => {
    if (zoomRafRef.current !== null) return; // already running
    const LERP = 0.16;
    const loop = () => {
      const tgt = zoomTargetRef.current;
      const curr = dragTransformRef.current;
      const next = {
        x: curr.x + (tgt.x - curr.x) * LERP,
        y: curr.y + (tgt.y - curr.y) * LERP,
        scale: curr.scale + (tgt.scale - curr.scale) * LERP,
      };
      const done =
        Math.abs(next.x - tgt.x) < 0.05 &&
        Math.abs(next.y - tgt.y) < 0.05 &&
        Math.abs(next.scale - tgt.scale) < 0.0002;
      if (done) {
        dragTransformRef.current = { ...tgt };
        applyTransformToDom(tgt);
        setMapTransform({ ...tgt }); // single React sync at end
        zoomRafRef.current = null;
        return;
      }
      dragTransformRef.current = next;
      applyTransformToDom(next);
      zoomRafRef.current = requestAnimationFrame(loop);
    };
    zoomRafRef.current = requestAnimationFrame(loop);
  };

  /** Smoothly animate the map to an explicit target transform. */
  const animateMapTo = (target: { x: number; y: number; scale: number }) => {
    zoomTargetRef.current = target;
    startZoomLerp();
  };

  /** Compute throw velocity from recent drag samples and kick off momentum. */
  const startMomentum = () => {
    const samples = velSamplesRef.current;
    velSamplesRef.current = [];
    if (samples.length < 2) return;
    const now = performance.now();
    const recent = samples.filter((s) => now - s.t < 120);
    if (recent.length < 2) return;
    const span = recent[recent.length - 1].t - recent[0].t;
    if (span < 8) return;
    const totalDx = recent.reduce((s, v) => s + v.dx, 0);
    const totalDy = recent.reduce((s, v) => s + v.dy, 0);
    const FRAME_MS = 16.67;
    const MAX_VEL = 40;
    let vx = Math.max(-MAX_VEL, Math.min(MAX_VEL, (totalDx / span) * FRAME_MS));
    let vy = Math.max(-MAX_VEL, Math.min(MAX_VEL, (totalDy / span) * FRAME_MS));
    const FRICTION = 0.91;
    const MIN_VEL = 0.25;
    const applyMomentum = () => {
      vx *= FRICTION;
      vy *= FRICTION;
      if (Math.abs(vx) < MIN_VEL && Math.abs(vy) < MIN_VEL) {
        // Sync final position to React state once at end of momentum.
        setMapTransform({ ...dragTransformRef.current });
        momentumRafRef.current = null;
        return;
      }
      dragTransformRef.current.x += vx;
      dragTransformRef.current.y += vy;
      const clampedMomentum = clampPan(
        dragTransformRef.current.x,
        dragTransformRef.current.y,
        dragTransformRef.current.scale,
      );
      if (clampedMomentum.x !== dragTransformRef.current.x) vx = 0;
      if (clampedMomentum.y !== dragTransformRef.current.y) vy = 0;
      dragTransformRef.current.x = clampedMomentum.x;
      dragTransformRef.current.y = clampedMomentum.y;
      applyTransformToDom(dragTransformRef.current);
      momentumRafRef.current = requestAnimationFrame(applyMomentum);
    };
    momentumRafRef.current = requestAnimationFrame(applyMomentum);
  };

  // ── Event handlers ────────────────────────────────────────────────────────

  const handleMouseDown = (e: React.MouseEvent) => {
    e.preventDefault();
    e.stopPropagation();
    e.nativeEvent.stopImmediatePropagation();
    stopMomentum();
    // Cancel any running zoom animation so drag starts from the current
    // visual position (dragTransformRef already reflects it via the lerp loop).
    if (zoomRafRef.current !== null) {
      cancelAnimationFrame(zoomRafRef.current);
      zoomRafRef.current = null;
    }
    isDraggingRef.current = true;
    markTransformActive();
    // Do NOT call setIsDragging(true) here — that triggers a React re-render
    // which would write the stale mapTransform to el.style.transform, snapping
    // the map back to the pre-drag position and overriding our direct DOM writes.
    // Cursor is managed via document.body to avoid any React re-render.
    document.body.style.cursor = "grabbing";
    dragStartRef.current = { x: e.clientX, y: e.clientY };
    dragDistanceAccRef.current = 0;
    velSamplesRef.current = [];
    pendingDragRef.current = { dx: 0, dy: 0, dist: 0 };
    // Snapshot current live position (may be mid-animation) as the drag start.
    // dragTransformRef.current is already current because:
    //  - the sync useEffect keeps it in sync when no anim is running
    //  - zoom/momentum loops keep it updated if they were running
    if (dragRafRef.current !== null) {
      cancelAnimationFrame(dragRafRef.current);
      dragRafRef.current = null;
    }
  };

  const handleMouseMove = (e: React.MouseEvent) => {
    if (!isDraggingRef.current) return;
    const dx = e.clientX - dragStartRef.current.x;
    const dy = e.clientY - dragStartRef.current.y;
    dragStartRef.current = { x: e.clientX, y: e.clientY };
    // Accumulate velocity samples on every raw event for accurate throw detection.
    velSamplesRef.current.push({ dx, dy, t: performance.now() });
    if (velSamplesRef.current.length > 8) velSamplesRef.current.shift();

    if (dragElementRef?.current) {
      // ── Fast path: write directly to the DOM, zero React re-renders ──────
      dragTransformRef.current.x += dx;
      dragTransformRef.current.y += dy;
      const clamped = clampPan(
        dragTransformRef.current.x,
        dragTransformRef.current.y,
        dragTransformRef.current.scale,
      );
      dragTransformRef.current.x = clamped.x;
      dragTransformRef.current.y = clamped.y;
      dragDistanceAccRef.current += Math.sqrt(dx * dx + dy * dy);
      const t = dragTransformRef.current;
      markTransformActive();
      dragElementRef.current.style.transform = `translate3d(${t.x}px, ${t.y}px, 0) scale(${t.scale})`;
      // Keep zoomTargetRef in sync so wheel zoom after drag is correct.
      zoomTargetRef.current = { ...t };
    } else {
      // ── Fallback: batch to RAF, then flush via React state ────────────────
      pendingDragRef.current.dx += dx;
      pendingDragRef.current.dy += dy;
      pendingDragRef.current.dist += Math.sqrt(dx * dx + dy * dy);
      if (dragRafRef.current !== null) return;
      dragRafRef.current = requestAnimationFrame(() => {
        dragRafRef.current = null;
        const { dx: pdx, dy: pdy, dist } = pendingDragRef.current;
        pendingDragRef.current = { dx: 0, dy: 0, dist: 0 };
        if (pdx !== 0 || pdy !== 0) {
          setMapTransform((prev) => ({
            ...prev,
            x: prev.x + pdx,
            y: prev.y + pdy,
          }));
        }
        if (dist > 0) {
          setDragDistance((prev) => prev + dist);
        }
      });
    }
  };

  const syncDragToState = () => {
    if (dragElementRef?.current) {
      // Commit the direct-DOM position back into React state once.
      // Both setMapTransform and setIsDragging are batched into one re-render.
      const t = dragTransformRef.current;
      setMapTransform({ ...t });
      setIsDragging(false);
      zoomTargetRef.current = { ...t };
      setDragDistance(dragDistanceAccRef.current);
    } else {
      setIsDragging(false);
    }
    document.body.style.cursor = "";
  };

  const handleMouseUp = () => {
    isDraggingRef.current = false;
    syncDragToState();
    startMomentum();
  };

  const handleMouseLeave = () => {
    if (isDraggingRef.current) {
      isDraggingRef.current = false;
      syncDragToState();
      startMomentum();
    }
  };

  const handleWheel = (e: React.WheelEvent) => {
    e.preventDefault();
    e.stopPropagation();
    stopMomentum();
    markTransformActive();
    const rect = (e.currentTarget as HTMLElement).getBoundingClientRect();
    if (!rect) return;
    const cssScale =
      rect.width / (e.currentTarget as HTMLElement).offsetWidth || 1;
    const mouseX = (e.clientX - rect.left) / cssScale;
    const mouseY = (e.clientY - rect.top) / cssScale;
    // Use a slightly larger factor so rapid scrolling feels responsive
    // despite the lerp softening individual steps.
    // The native input bridge may combine several same-direction wheel ticks
    // before CEF sees them. Apply the full amount so map zoom keeps the same
    // sensitivity as separate wheel messages.
    const wheelSteps = Math.max(
      1,
      Math.min(8, Math.round(Math.abs(e.deltaY) / 120)),
    );
    const zoomFactor =
      e.deltaY > 0 ? Math.pow(0.85, wheelSteps) : Math.pow(1.18, wheelSteps);
    // Accumulate into the target, not the rendered position, so fast
    // scroll events compound correctly even during mid-animation.
    if (
      !showRealmOverview &&
      !showingFrontiers &&
      zoomTargetRef.current.scale < 1
    ) {
      zoomTargetRef.current = { x: 0, y: 0, scale: 1 };
      dragTransformRef.current = { x: 0, y: 0, scale: 1 };
    }
    const tgt = zoomTargetRef.current;
    const minScale = showRealmOverview || showingFrontiers ? MIN_MAP_SCALE : 1;
    const newScale = Math.max(
      minScale,
      Math.min(MAX_MAP_SCALE, tgt.scale * zoomFactor),
    );
    const ratio = newScale / tgt.scale;
    const zoomX = mouseX - (mouseX - tgt.x) * ratio;
    const zoomY = mouseY - (mouseY - tgt.y) * ratio;
    const clampedZoom = clampPan(zoomX, zoomY, newScale);
    zoomTargetRef.current = {
      x: clampedZoom.x,
      y: clampedZoom.y,
      scale: newScale,
    };
    startZoomLerp();
  };

  const centerOverviewOnPlayer = () => {
    if (!showRealmOverview && !showingFrontiers) return;
    if (!playerInfo?.realm) return;

    const baseScale = 588 / 8;
    const zoneSize = 588;
    const padding = 0;

    const playerRegion =
      regionData[realmToShow?.toString() as keyof typeof regionData];
    const playerRegionData = overviewFrontiersOnly
      ? playerRegion?.Zones?.filter((zone: any) => zone.IsFrontiers)
      : playerRegion?.Zones;
    const zonesToShow = showingFrontiers ? allZones : playerRegionData;
    if (!zonesToShow || zonesToShow.length === 0) return;

    const minX = Math.min(...zonesToShow.map((zone: any) => zone.OffsetX));
    const minY = Math.min(...zonesToShow.map((zone: any) => zone.OffsetY));

    const transformX = (x: number) => padding + (x - minX) * baseScale;
    const transformY = (y: number) => padding + (y - minY) * baseScale;

    const transform = (zone: any) => {
      let x = transformX(zone.OffsetX);
      let y = transformY(zone.OffsetY);

      if (showingFrontiers && zone.Realm === 1) {
        x = x - 100;
      }
      if (showingFrontiers && zone.Realm === 2) {
        x = x + 200;
        y = y - 4000;
      }
      if (showingFrontiers && zone.Realm === 3) {
        x = x + 3200;
      }
      if (showingFrontiers && zone.ZoneName === "Thidranki") {
        x = x - 700;
        y = y - 3500;
      }
      return { x, y };
    };

    const playerMarker =
      stateMarkers.find(
        (m) =>
          m.type === MapMarkerType.MainPlayer && m.zoneId === playerInfo.zoneId,
      ) ?? stateMarkers.find((m) => m.type === MapMarkerType.MainPlayer);
    if (!playerMarker) return;

    const playerZone =
      (zonesToShow as any[]).find((z) => z.ZoneID === playerMarker.zoneId) ??
      allZones.find((z) => z.ZoneID === playerMarker.zoneId);
    if (!playerZone) return;

    const { x: zoneLeft, y: zoneTop } = transform(playerZone);
    const relativeX =
      playerMarker.x /
      (playerMarker.zoneWidth && playerMarker.zoneWidth > 0
        ? playerMarker.zoneWidth
        : 65536);
    const relativeY =
      playerMarker.y /
      (playerMarker.zoneHeight && playerMarker.zoneHeight > 0
        ? playerMarker.zoneHeight
        : 65536);
    const playerPosX = zoneLeft + relativeX * zoneSize;
    const playerPosY = zoneTop + relativeY * zoneSize;

    setMapTransform((prev) => ({
      scale: Math.min(1, prev.scale * 1.25),
      x: 588 / 2 - playerPosX * Math.min(1, prev.scale * 1.25),
      y: 588 / 2 - playerPosY * Math.min(1, prev.scale * 1.25),
    }));
  };

  // Center the map when realm overview is enabled
  useEffect(() => {
    const wasShowing = prevShowRealmOverviewRef.current;
    prevShowRealmOverviewRef.current = showRealmOverview;

    if (restoredInitialTransformRef.current) {
      restoredInitialTransformRef.current = false;
      return;
    }

    if (wasShowing || !showRealmOverview || !playerInfo?.realm) return;

    const playerRegion =
      regionData[realmToShow?.toString() as keyof typeof regionData];
    if (!playerRegion) return;

    const playerRegionData = overviewFrontiersOnly
      ? playerRegion.Zones.filter((zone: any) => zone.IsFrontiers)
      : playerRegion.Zones;

    if (playerRegionData.length === 0) return;

    const minX = Math.min(...playerRegionData.map((zone: any) => zone.OffsetX));
    const maxX = Math.max(...playerRegionData.map((zone: any) => zone.OffsetX));
    const minY = Math.min(...playerRegionData.map((zone: any) => zone.OffsetY));
    const maxY = Math.max(...playerRegionData.map((zone: any) => zone.OffsetY));

    const baseScale = 588 / 8;
    const zoneSize = 588;

    const contentWidth = (maxX - minX) * baseScale + zoneSize;
    const contentHeight = (maxY - minY) * baseScale + zoneSize;

    const baseFitScale =
      Math.min(588 / contentWidth, 588 / contentHeight) * 0.85;

    const fitScale = Math.min(1, baseFitScale * 1.35);

    if (overviewFocusZoneId != null) {
      const focusZone = playerRegionData.find(
        (z: any) => z.ZoneID === overviewFocusZoneId,
      );

      if (focusZone) {
        const zoneLeft = (focusZone.OffsetX - minX) * baseScale;
        const zoneTop = (focusZone.OffsetY - minY) * baseScale;
        const x = 588 / 2 - (zoneLeft + zoneSize / 2) * fitScale;
        const y = 588 / 2 - (zoneTop + zoneSize / 2) * fitScale;

        setMapTransform({ x, y, scale: fitScale });
        return;
      }
    }

    const playerMarker =
      stateMarkers.find(
        (m) =>
          m.type === MapMarkerType.MainPlayer && m.zoneId === playerInfo.zoneId,
      ) ?? stateMarkers.find((m) => m.type === MapMarkerType.MainPlayer);

    if (playerMarker) {
      const playerZone = playerRegionData.find(
        (z: any) => z.ZoneID === playerMarker.zoneId,
      );

      if (playerZone) {
        const zoneLeft = (playerZone.OffsetX - minX) * baseScale;
        const zoneTop = (playerZone.OffsetY - minY) * baseScale;

        const relativeX =
          playerMarker.x /
          (playerMarker.zoneWidth && playerMarker.zoneWidth > 0
            ? playerMarker.zoneWidth
            : 65536);
        const relativeY =
          playerMarker.y /
          (playerMarker.zoneHeight && playerMarker.zoneHeight > 0
            ? playerMarker.zoneHeight
            : 65536);

        const playerPosX = zoneLeft + relativeX * zoneSize;
        const playerPosY = zoneTop + relativeY * zoneSize;

        const x = 588 / 2 - playerPosX * fitScale;
        const y = 588 / 2 - playerPosY * fitScale;

        setMapTransform({ x, y, scale: fitScale });
        return;
      }
    }

    const x = (588 - contentWidth * fitScale) / 2;
    const y = (588 - contentHeight * fitScale) / 2;
    setMapTransform({ x, y, scale: fitScale });
  }, [
    overviewFocusZoneId,
    overviewFrontiersOnly,
    playerInfo?.realm,
    playerInfo?.zoneId,
    realmToShow,
    showRealmOverview,
    stateMarkers,
  ]);

  return {
    mapTransform,
    setMapTransform,
    animateMapTo,
    isDragging,
    dragDistance,
    handleMouseDown,
    handleMouseMove,
    handleMouseUp,
    handleMouseLeave,
    handleWheel,
    centerOverviewOnPlayer,
    defaultTransform,
  };
};
