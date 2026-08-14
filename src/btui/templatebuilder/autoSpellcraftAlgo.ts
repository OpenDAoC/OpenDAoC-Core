import { scgems } from "../../data/scgems";
import { eInventorySlot, eProperty } from "../../util";

export const AUTO_SC_ALGO_VERSION = "2026-06-20-priority-partial-pack-8";

const CRAFT_OVERCHARGE_MAX = 5.5;
const MAX_GEMS_PER_PIECE = 4;
const PROGRESS_YIELD_MS = 4;
const SEARCH_YIELD_STEPS = 900;
const SOLVER_TIME_BUDGET_MS = 7000;
const MAX_PATTERNS_PER_STAT = 72;
const MAX_PATTERN_PARTS = 4;
const PLACEMENTS_PER_PATTERN = 180;
const BEAM_WIDTH = 4200;
const PATTERN_SET_BEAM_WIDTH = 2400;
const PATTERN_SET_PACK_ATTEMPTS = 900;
const PATTERN_SET_PACK_TIME_BUDGET_MS = 4500;

export interface StatTarget {
  property: number;
  name: string;
  max: number;
}

export interface GemPlacement {
  bonusType: number;
  value: number;
  imbue: number;
}

export interface PieceResult {
  slot: eInventorySlot;
  gems: GemPlacement[];
  totalImbue: number;
  budget: number;
  quality: number;
  level: number;
}

interface ResultMetrics {
  score: number;
  weightedMissing: number;
  rawMissing: number;
  hardRawMissing: number;
  skillRawMissing: number;
  pieceQualityPenalty: number;
  wasted: number;
}

export interface AutoSpellcraftDiagnostics extends ResultMetrics {
  initialDeficit: Record<number, number>;
  remainingDeficit: Record<number, number>;
}

interface SolverState {
  pieces: PieceResult[];
  placed: Record<number, number>;
  metrics: ResultMetrics;
}

interface PatternEntry {
  stat: StatTarget;
  deficit: number;
  patterns: GemPlacement[][];
}

interface PatternSetState {
  patterns: GemPlacement[][];
  gemCount: number;
  score: number;
}

interface YieldState {
  lastYield: number;
  steps: number;
}

function isSkillProperty(prop: number): boolean {
  return prop >= eProperty.Skill_First && prop <= eProperty.Skill_Last;
}

function isResistProperty(prop: number): boolean {
  return prop >= eProperty.Resist_First && prop <= eProperty.Resist_Last;
}

function isStatProperty(prop: number): boolean {
  return prop >= eProperty.Stat_First && prop <= eProperty.Stat_Last;
}

function bankersRound(x: number): number {
  const floor = Math.floor(x);
  const diff = x - floor;
  if (diff !== 0.5) return Math.round(x);
  return floor % 2 === 0 ? floor : floor + 1;
}

function maxImbue(itemLevel: number, itemQuality: number): number {
  if (itemLevel < 1) return 0;
  if (itemQuality >= 100) return bankersRound(itemLevel * 0.625);
  if (itemQuality >= 99) return bankersRound(itemLevel * 0.55);
  if (itemQuality >= 98) return bankersRound(itemLevel * 0.475);
  if (itemQuality >= 97) return bankersRound(itemLevel * 0.42);
  if (itemQuality >= 96) return bankersRound(itemLevel * 0.353);
  if (itemQuality >= 95) return bankersRound(itemLevel * 0.295);
  return bankersRound(itemLevel * 0.2);
}

export const DEFAULT_PIECE_LEVEL = 51;

export function getItemBudget(
  quality: number,
  itemLevel: number = DEFAULT_PIECE_LEVEL,
): number {
  return maxImbue(itemLevel, quality) + CRAFT_OVERCHARGE_MAX;
}

export function gemCostAlgo(bonusType: number, bonusValue: number): number {
  let cost: number;
  if (isStatProperty(bonusType)) {
    cost = Math.trunc(((bonusValue - 1) * 2) / 3) + 1;
  } else if (bonusType === eProperty.MaxMana) {
    cost = bonusValue * 2 - 2;
  } else if (bonusType === eProperty.MaxHealth) {
    cost = Math.trunc(bonusValue / 4);
  } else if (isResistProperty(bonusType)) {
    cost = bonusValue * 2 - 2;
  } else if (isSkillProperty(bonusType)) {
    cost = (bonusValue - 1) * 5;
  } else {
    cost = 1;
  }
  return Math.max(1, cost);
}

export function totalImbueCostAlgo(costs: number[]): number {
  if (costs.length === 0) return 0;
  const sum = costs.reduce((a, b) => a + b, 0);
  return (sum + Math.max(...costs)) / 2;
}

function calcGemUtil(bonusType: number, value: number): number {
  if (isStatProperty(bonusType)) return (value * 2) / 3;
  if (bonusType === eProperty.MaxHealth) return value * 0.25;
  if (bonusType === eProperty.MaxMana) return value * 2;
  if (isResistProperty(bonusType)) return value * 2;
  if (isSkillProperty(bonusType)) return value * 5;
  return 0;
}

function cloneGems(gems: GemPlacement[]): GemPlacement[] {
  return gems.map((gem) => ({ ...gem }));
}

function clonePieces(pieces: PieceResult[]): PieceResult[] {
  return pieces.map((piece) => ({ ...piece, gems: cloneGems(piece.gems) }));
}

function pieceFromGems(
  slot: eInventorySlot,
  quality: number,
  level: number,
  budget: number,
  gems: GemPlacement[],
): PieceResult {
  const costs = gems.map((gem) => gem.imbue);
  return {
    slot,
    quality,
    level,
    budget,
    gems: cloneGems(gems),
    totalImbue: costs.length > 0 ? totalImbueCostAlgo(costs) : 0,
  };
}

function gemSetKey(gems: GemPlacement[]): string {
  return gems
    .map((gem) => `${gem.bonusType}:${gem.value}`)
    .sort()
    .join("|");
}

function piecesKey(pieces: PieceResult[]): string {
  return pieces
    .map((piece) => `${piece.slot}:${gemSetKey(piece.gems)}`)
    .join("/");
}

function pieceShapeKey(piece: PieceResult): string {
  return `${piece.quality}:${piece.budget}:${gemSetKey(piece.gems)}`;
}

function canonicalPiecesKey(pieces: PieceResult[]): string {
  return pieces.map(pieceShapeKey).sort().join("/");
}

function canAddGemToPiece(piece: PieceResult, gem: GemPlacement): boolean {
  return (
    piece.gems.length < MAX_GEMS_PER_PIECE &&
    !piece.gems.some((existing) => existing.bonusType === gem.bonusType)
  );
}

function getAvailableValues(
  bonusType: number,
  realm: number,
  maxValue: number,
): number[] {
  const gems =
    realm > 0
      ? scgems.filter(
          (gem) => gem.Bonus1Type === bonusType && gem.Realm === realm,
        )
      : scgems.filter((gem) => gem.Bonus1Type === bonusType);

  return [...new Set(gems.map((gem) => gem.Bonus1))]
    .filter((value) => value > 0 && value <= maxValue)
    .sort((a, b) => b - a);
}

function overcapTolerance(prop: number): number {
  if (isResistProperty(prop)) return 1;
  if (isStatProperty(prop)) return 3;
  if (prop === eProperty.MaxHealth) return 12;
  if (isSkillProperty(prop)) return 0;
  return 0;
}

function maxPatternParts(prop: number, slotCount: number): number {
  if (isSkillProperty(prop)) return Math.min(slotCount, 4);
  if (prop === eProperty.MaxHealth) return Math.min(slotCount, 4);
  return Math.min(slotCount, MAX_PATTERN_PARTS);
}

function patternScore(
  prop: number,
  deficit: number,
  pattern: GemPlacement[],
): number {
  const totalValue = pattern.reduce((sum, gem) => sum + gem.value, 0);
  const over = Math.max(0, totalValue - deficit);
  const additiveCost = pattern.reduce((sum, gem) => sum + gem.imbue, 0);
  const highImbuePenalty = pattern.reduce(
    (sum, gem) => sum + Math.max(0, gem.imbue - 16) ** 2,
    0,
  );
  const largestValue = Math.max(...pattern.map((gem) => gem.value));
  const largestShare = largestValue / Math.max(1, deficit);
  const tinyCount = pattern.filter((gem) => gem.value <= 2).length;

  let shapePenalty = 0;
  if (isResistProperty(prop) && largestValue > 9)
    shapePenalty += (largestValue - 9) * 8;
  if (isSkillProperty(prop) && largestValue > 4)
    shapePenalty += (largestValue - 4) * 10;
  if (
    (isStatProperty(prop) || prop === eProperty.MaxHealth) &&
    largestShare > 0.72
  ) {
    shapePenalty += (largestShare - 0.72) * 35;
  }

  return (
    over * 40 +
    additiveCost * 0.7 +
    highImbuePenalty * 5 +
    pattern.length * 4 +
    tinyCount * 7 +
    shapePenalty
  );
}

function trimPatternList(
  patterns: GemPlacement[][],
  stat: StatTarget,
  deficit: number,
): GemPlacement[][] {
  const sorted = [...patterns].sort(
    (a, b) =>
      patternScore(stat.property, deficit, a) -
        patternScore(stat.property, deficit, b) || a.length - b.length,
  );
  const picked: GemPlacement[][] = [];
  const seen = new Set<string>();

  const addPattern = (pattern: GemPlacement[]): void => {
    if (picked.length >= MAX_PATTERNS_PER_STAT) return;
    const key = pattern
      .map((gem) => gem.value)
      .sort((a, b) => b - a)
      .join(",");
    if (seen.has(key)) return;
    seen.add(key);
    picked.push(pattern);
  };

  for (let partCount = 1; partCount <= MAX_PATTERN_PARTS; partCount++) {
    for (const pattern of sorted) {
      if (pattern.length === partCount) addPattern(pattern);
    }
  }

  for (const pattern of sorted) addPattern(pattern);

  return picked.sort(
    (a, b) =>
      patternScore(stat.property, deficit, a) -
        patternScore(stat.property, deficit, b) || a.length - b.length,
  );
}

function generateSplitPatterns(
  stat: StatTarget,
  deficit: number,
  realm: number,
  slotCount: number,
): GemPlacement[][] {
  if (deficit <= 0) return [[]];

  const maxValue = deficit + overcapTolerance(stat.property);
  const values = getAvailableValues(stat.property, realm, maxValue);
  const maxParts = maxPatternParts(stat.property, slotCount);
  const patterns: GemPlacement[][] = [];
  const seen = new Set<string>();

  const visit = (
    startIndex: number,
    picked: GemPlacement[],
    valueSum: number,
  ): void => {
    if (valueSum >= deficit && valueSum <= maxValue) {
      const key = picked
        .map((gem) => gem.value)
        .sort((a, b) => b - a)
        .join(",");
      if (!seen.has(key)) {
        seen.add(key);
        patterns.push(cloneGems(picked));
      }
    }

    if (picked.length >= maxParts || valueSum >= maxValue) return;

    for (let i = startIndex; i < values.length; i++) {
      const value = values[i];
      const nextSum = valueSum + value;
      if (nextSum > maxValue) continue;
      const gem = {
        bonusType: stat.property,
        value,
        imbue: gemCostAlgo(stat.property, value),
      };
      visit(i, [...picked, gem], nextSum);
    }
  };

  visit(0, [], 0);

  return trimPatternList(patterns, stat, deficit);
}

function initialDeficitFor(
  priorityList: StatTarget[],
  fixedBonuses: Record<number, number>,
): Record<number, number> {
  const deficit: Record<number, number> = {};
  for (const stat of priorityList) {
    deficit[stat.property] = Math.max(
      0,
      stat.max - (fixedBonuses[stat.property] ?? 0),
    );
  }
  return deficit;
}

function computePlacedByProperty(
  results: PieceResult[],
): Record<number, number> {
  const placed: Record<number, number> = {};
  for (const piece of results) {
    for (const gem of piece.gems) {
      placed[gem.bonusType] = (placed[gem.bonusType] ?? 0) + gem.value;
    }
  }
  return placed;
}

function remainingFromPlaced(
  priorityList: StatTarget[],
  initialDeficit: Record<number, number>,
  placed: Record<number, number>,
): Record<number, number> {
  const remaining: Record<number, number> = {};
  for (const stat of priorityList) {
    remaining[stat.property] = Math.max(
      0,
      (initialDeficit[stat.property] ?? 0) - (placed[stat.property] ?? 0),
    );
  }
  return remaining;
}

function computeMissingBreakdown(
  priorityList: StatTarget[],
  remaining: Record<number, number>,
): { hardRawMissing: number; skillRawMissing: number } {
  let hardRawMissing = 0;
  let skillRawMissing = 0;
  for (const stat of priorityList) {
    const missing = Math.max(0, remaining[stat.property] ?? 0);
    if (missing <= 0) continue;
    if (isSkillProperty(stat.property)) skillRawMissing += missing;
    else hardRawMissing += missing;
  }
  return { hardRawMissing, skillRawMissing };
}

function computeWastedCoverage(
  priorityList: StatTarget[],
  initialDeficit: Record<number, number>,
  placed: Record<number, number>,
): number {
  let wasted = 0;
  for (const stat of priorityList) {
    const need = Math.max(0, initialDeficit[stat.property] ?? 0);
    if (need <= 0) continue;
    wasted += Math.max(0, (placed[stat.property] ?? 0) - need);
  }
  return wasted;
}

function computePieceQualityPenalty(results: PieceResult[]): number {
  let penalty = 0;
  for (const piece of results) {
    if (piece.gems.length === 0) continue;
    const free = Math.max(0, piece.budget - piece.totalImbue);
    if (piece.gems.length >= MAX_GEMS_PER_PIECE && free > 2) penalty += free;
  }
  return penalty;
}

function evaluateResults(
  results: PieceResult[],
  priorityList: StatTarget[],
  initialDeficit: Record<number, number>,
): ResultMetrics {
  const placed = computePlacedByProperty(results);
  const remaining = remainingFromPlaced(priorityList, initialDeficit, placed);
  const { hardRawMissing, skillRawMissing } = computeMissingBreakdown(
    priorityList,
    remaining,
  );

  let rawMissing = 0;
  let weightedMissing = 0;
  let missingUtil = 0;
  for (const stat of priorityList) {
    const missing = Math.max(0, remaining[stat.property] ?? 0);
    rawMissing += missing;
    weightedMissing += missing;
    missingUtil += calcGemUtil(stat.property, missing);
  }

  const wasted = computeWastedCoverage(priorityList, initialDeficit, placed);

  return {
    score: -missingUtil - wasted * 0.01,
    weightedMissing,
    rawMissing,
    hardRawMissing,
    skillRawMissing,
    pieceQualityPenalty: computePieceQualityPenalty(results),
    wasted,
  };
}

function priorityMissingCompare(
  nextResults: PieceResult[],
  bestResults: PieceResult[],
  priorityList: StatTarget[],
  initialDeficit: Record<number, number>,
): number {
  const nextRemaining = remainingFromPlaced(
    priorityList,
    initialDeficit,
    computePlacedByProperty(nextResults),
  );
  const bestRemaining = remainingFromPlaced(
    priorityList,
    initialDeficit,
    computePlacedByProperty(bestResults),
  );

  for (const stat of priorityList) {
    const nextMissing = nextRemaining[stat.property] ?? 0;
    const bestMissing = bestRemaining[stat.property] ?? 0;
    if (nextMissing < bestMissing) return -1;
    if (nextMissing > bestMissing) return 1;
  }

  return 0;
}

function isMetricsBetter(next: ResultMetrics, best: ResultMetrics): boolean {
  const eps = 1e-9;
  if (next.rawMissing < best.rawMissing - eps) return true;
  if (next.rawMissing > best.rawMissing + eps) return false;

  if (next.hardRawMissing < best.hardRawMissing - eps) return true;
  if (next.hardRawMissing > best.hardRawMissing + eps) return false;

  if (next.skillRawMissing < best.skillRawMissing - eps) return true;
  if (next.skillRawMissing > best.skillRawMissing + eps) return false;

  if (next.wasted < best.wasted - eps) return true;
  if (next.wasted > best.wasted + eps) return false;

  return next.pieceQualityPenalty < best.pieceQualityPenalty - eps;
}

function isStateBetter(
  next: SolverState,
  best: SolverState,
  priorityList: StatTarget[],
  initialDeficit: Record<number, number>,
): boolean {
  if (isMetricsBetter(next.metrics, best.metrics)) return true;
  if (isMetricsBetter(best.metrics, next.metrics)) return false;

  const priorityCompare = priorityMissingCompare(
    next.pieces,
    best.pieces,
    priorityList,
    initialDeficit,
  );
  if (priorityCompare !== 0) return priorityCompare < 0;

  return packingRank(next) < packingRank(best);
}

function packingRank(state: SolverState): number {
  let unusedClosedImbue = 0;
  let openPieces = 0;
  let totalImbue = 0;

  for (const piece of state.pieces) {
    totalImbue += piece.totalImbue;
    const free = Math.max(0, piece.budget - piece.totalImbue);
    if (piece.gems.length >= MAX_GEMS_PER_PIECE) unusedClosedImbue += free;
    else openPieces++;
  }

  return (
    state.metrics.rawMissing * 10000 +
    state.metrics.hardRawMissing * 1000 +
    state.metrics.skillRawMissing * 600 +
    state.metrics.wasted * 30 +
    unusedClosedImbue * 18 -
    openPieces * 2 -
    totalImbue * 0.02
  );
}

async function yieldIfNeeded(lastYield: number): Promise<number> {
  if (Date.now() - lastYield < PROGRESS_YIELD_MS) return lastYield;
  await new Promise((resolve) => setTimeout(resolve, 0));
  return Date.now();
}

async function yieldSearchIfNeeded(state: YieldState): Promise<void> {
  state.steps++;
  if (
    state.steps % SEARCH_YIELD_STEPS !== 0 &&
    Date.now() - state.lastYield < PROGRESS_YIELD_MS
  ) {
    return;
  }

  await new Promise((resolve) => setTimeout(resolve, 0));
  state.lastYield = Date.now();
}

function buildPatternEntries(
  priorityList: StatTarget[],
  initialDeficit: Record<number, number>,
  realm: number,
  slotCount: number,
): PatternEntry[] {
  return priorityList
    .map((stat) => {
      const deficit = Math.max(0, initialDeficit[stat.property] ?? 0);
      return {
        stat,
        deficit,
        patterns: generateSplitPatterns(stat, deficit, realm, slotCount),
      };
    })
    .filter((entry) => entry.deficit > 0 && entry.patterns.length > 0)
    .sort((a, b) => {
      const aIndex = priorityList.findIndex(
        (stat) => stat.property === a.stat.property,
      );
      const bIndex = priorityList.findIndex(
        (stat) => stat.property === b.stat.property,
      );
      return aIndex - bIndex;
    });
}

function placePatternOnPieces(
  pieces: PieceResult[],
  pattern: GemPlacement[],
): PieceResult[][] {
  const orderedGems = [...pattern].sort((a, b) => b.imbue - a.imbue);
  let placements: PieceResult[][] = [clonePieces(pieces)];

  for (const gem of orderedGems) {
    const nextPlacements: PieceResult[][] = [];
    const seen = new Set<string>();

    for (const placement of placements) {
      for (let i = 0; i < placement.length; i++) {
        const piece = placement[i];
        if (!canAddGemToPiece(piece, gem)) continue;

        const gems = [...piece.gems, gem];
        const totalImbue = totalImbueCostAlgo(gems.map((g) => g.imbue));
        if (totalImbue > piece.budget + 1e-9) continue;

        const next = [...placement];
        next[i] = pieceFromGems(
          piece.slot,
          piece.quality,
          piece.level,
          piece.budget,
          gems,
        );
        const key = piecesKey(next);
        if (seen.has(key)) continue;
        seen.add(key);
        nextPlacements.push(next);
      }
    }

    if (nextPlacements.length === 0) return [];
    nextPlacements.sort((a, b) => {
      const freeA = a.reduce(
        (sum, piece) => sum + Math.max(0, piece.budget - piece.totalImbue),
        0,
      );
      const freeB = b.reduce(
        (sum, piece) => sum + Math.max(0, piece.budget - piece.totalImbue),
        0,
      );
      return freeA - freeB;
    });
    placements = nextPlacements.slice(0, PLACEMENTS_PER_PATTERN);
  }

  return placements;
}

async function choosePatternSets(
  entries: PatternEntry[],
  maxGemCount: number,
  onProgress?: (done: number, total: number) => void,
): Promise<PatternSetState[]> {
  let states: PatternSetState[] = [{ patterns: [], gemCount: 0, score: 0 }];
  let lastYield = Date.now();

  const trimStates = (
    nextStates: PatternSetState[],
    entriesLeft: number,
  ): PatternSetState[] => {
    nextStates.sort((a, b) => {
      const minFinalGemsA = a.gemCount + entriesLeft;
      const minFinalGemsB = b.gemCount + entriesLeft;
      const pressureA = Math.max(0, minFinalGemsA - maxGemCount);
      const pressureB = Math.max(0, minFinalGemsB - maxGemCount);
      if (pressureA !== pressureB) return pressureA - pressureB;
      if (Math.abs(a.score - b.score) > 1e-9) return a.score - b.score;
      return a.gemCount - b.gemCount;
    });

    const picked: PatternSetState[] = [];
    const seen = new Set<string>();
    const perGemCount = Math.max(
      18,
      Math.floor(PATTERN_SET_BEAM_WIDTH / Math.max(1, maxGemCount)),
    );
    const bucketCounts = new Map<number, number>();

    const addState = (state: PatternSetState, respectBucket: boolean): void => {
      if (picked.length >= PATTERN_SET_BEAM_WIDTH) return;
      const key = state.patterns
        .map((pattern) =>
          pattern.map((gem) => `${gem.bonusType}:${gem.value}`).join(","),
        )
        .join("|");
      if (seen.has(key)) return;

      const bucketCount = bucketCounts.get(state.gemCount) ?? 0;
      if (respectBucket && bucketCount >= perGemCount) return;

      seen.add(key);
      bucketCounts.set(state.gemCount, bucketCount + 1);
      picked.push(state);
    };

    for (const state of nextStates) addState(state, true);
    for (const state of nextStates) addState(state, false);

    return picked;
  };

  for (let entryIndex = 0; entryIndex < entries.length; entryIndex++) {
    const entry = entries[entryIndex];
    const nextStates: PatternSetState[] = [];
    const patterns = entry.patterns.slice(0, MAX_PATTERNS_PER_STAT);
    const entriesLeft = entries.length - entryIndex - 1;

    for (const state of states) {
      for (const pattern of patterns) {
        const gemCount = state.gemCount + pattern.length;
        if (gemCount + entriesLeft > maxGemCount) continue;
        nextStates.push({
          patterns: [...state.patterns, pattern],
          gemCount,
          score:
            state.score +
            patternScore(entry.stat.property, entry.deficit, pattern),
        });
      }
    }

    if (nextStates.length === 0) return [];
    states = trimStates(nextStates, entriesLeft);
    onProgress?.(entryIndex + 1, Math.max(1, entries.length + 1));
    lastYield = await yieldIfNeeded(lastYield);
  }

  return states.sort((a, b) => {
    const gemDistanceA = Math.abs(maxGemCount - a.gemCount);
    const gemDistanceB = Math.abs(maxGemCount - b.gemCount);
    if (gemDistanceA !== gemDistanceB) return gemDistanceA - gemDistanceB;
    if (Math.abs(a.score - b.score) > 1e-9) return a.score - b.score;
    return b.gemCount - a.gemCount;
  });
}

async function tryPackPatternSet(params: {
  patternSet: PatternSetState;
  emptyPieces: PieceResult[];
  priorityList: StatTarget[];
  initialDeficit: Record<number, number>;
  deadline: number;
  signal?: AbortSignal;
}): Promise<PieceResult[] | null> {
  const {
    patternSet,
    emptyPieces,
    priorityList,
    initialDeficit,
    deadline,
    signal,
  } = params;
  const tokens = patternSet.patterns.flat().sort((a, b) => {
    if (a.imbue !== b.imbue) return b.imbue - a.imbue;
    if (a.value !== b.value) return b.value - a.value;
    return a.bonusType - b.bonusType;
  });

  interface PieceCombo {
    mask: number;
    gems: GemPlacement[];
    size: number;
    totalImbue: number;
  }

  const bitCount = (mask: number): number => {
    let count = 0;
    let value = mask;
    while (value !== 0) {
      value &= value - 1;
      count++;
    }
    return count;
  };

  const yieldState: YieldState = { lastYield: Date.now(), steps: 0 };

  const buildPieceCombos = async (
    piece: PieceResult,
  ): Promise<PieceCombo[]> => {
    const combos: PieceCombo[] = [];

    const visit = async (
      startIndex: number,
      picked: GemPlacement[],
      usedProps: Set<number>,
      mask: number,
    ): Promise<void> => {
      if (Date.now() >= deadline || signal?.aborted) return;
      await yieldSearchIfNeeded(yieldState);

      const costs = picked.map((gem) => gem.imbue);
      const totalImbue = costs.length > 0 ? totalImbueCostAlgo(costs) : 0;
      if (totalImbue <= piece.budget + 1e-9) {
        combos.push({
          mask,
          gems: cloneGems(picked),
          size: picked.length,
          totalImbue,
        });
      }

      if (picked.length >= MAX_GEMS_PER_PIECE) return;

      for (let i = startIndex; i < tokens.length; i++) {
        const token = tokens[i];
        if (usedProps.has(token.bonusType)) continue;

        const nextPicked = [...picked, token];
        const nextTotal = totalImbueCostAlgo(
          nextPicked.map((gem) => gem.imbue),
        );
        if (nextTotal > piece.budget + 1e-9) continue;

        const nextProps = new Set(usedProps);
        nextProps.add(token.bonusType);
        await visit(i + 1, nextPicked, nextProps, mask | (1 << i));
      }
    };

    await visit(0, [], new Set<number>(), 0);

    return combos.sort((a, b) => {
      if (a.size !== b.size) return b.size - a.size;
      const freeA = piece.budget - a.totalImbue;
      const freeB = piece.budget - b.totalImbue;
      if (Math.abs(freeA - freeB) > 1e-9) return freeA - freeB;
      return b.totalImbue - a.totalImbue;
    });
  };

  const packByPieceCombos = async (): Promise<PieceResult[] | null> => {
    if (tokens.length > emptyPieces.length * MAX_GEMS_PER_PIECE) return null;
    if (tokens.length > 30) return null;

    const fullMask = (1 << tokens.length) - 1;
    const comboCache = new Map<string, PieceCombo[]>();
    const combosFor = async (piece: PieceResult): Promise<PieceCombo[]> => {
      const key = `${piece.quality}:${piece.budget}`;
      const cached = comboCache.get(key);
      if (cached) return cached;
      const combos = await buildPieceCombos(piece);
      comboCache.set(key, combos);
      return combos;
    };

    const seenStates = new Set<string>();

    const visitPiece = async (
      pieceIndex: number,
      usedMask: number,
      pieces: PieceResult[],
    ): Promise<PieceResult[] | null> => {
      if (Date.now() >= deadline || signal?.aborted) return null;
      await yieldSearchIfNeeded(yieldState);
      if (pieceIndex >= emptyPieces.length) {
        return usedMask === fullMask ? pieces : null;
      }

      const stateKey = `${pieceIndex}:${usedMask}`;
      if (seenStates.has(stateKey)) return null;
      seenStates.add(stateKey);

      const remainingPieces = emptyPieces.length - pieceIndex;
      const remainingTokens = tokens.length - bitCount(usedMask);
      if (remainingTokens > remainingPieces * MAX_GEMS_PER_PIECE) return null;

      const piece = emptyPieces[pieceIndex];
      const minSize = Math.max(
        0,
        remainingTokens - (remainingPieces - 1) * MAX_GEMS_PER_PIECE,
      );
      const maxSize = Math.min(MAX_GEMS_PER_PIECE, remainingTokens);

      for (const combo of await combosFor(piece)) {
        if (combo.size < minSize || combo.size > maxSize) continue;
        if ((combo.mask & usedMask) !== 0) continue;

        const nextPieces = [...pieces];
        nextPieces[pieceIndex] = pieceFromGems(
          piece.slot,
          piece.quality,
          piece.level,
          piece.budget,
          combo.gems,
        );

        const packed = await visitPiece(
          pieceIndex + 1,
          usedMask | combo.mask,
          nextPieces,
        );
        if (packed) return packed;
      }

      return null;
    };

    return visitPiece(0, 0, clonePieces(emptyPieces));
  };

  const pieceComboPacked = await packByPieceCombos();
  if (pieceComboPacked) return pieceComboPacked;

  const seen = new Set<string>();
  let searchSteps = 0;
  const maxSearchSteps = 5000000;

  const tokenPlacementIndexes = (
    token: GemPlacement,
    pieces: PieceResult[],
  ): number[] => {
    const shapeSeen = new Set<string>();
    return pieces
      .map((piece, index) => ({ piece, index }))
      .filter(({ piece }) => canAddGemToPiece(piece, token))
      .filter(({ piece }) => {
        const nextGems = [...piece.gems, token];
        return (
          totalImbueCostAlgo(nextGems.map((gem) => gem.imbue)) <=
          piece.budget + 1e-9
        );
      })
      .sort((a, b) => {
        const aGems = [...a.piece.gems, token];
        const bGems = [...b.piece.gems, token];
        const aImbue = totalImbueCostAlgo(aGems.map((gem) => gem.imbue));
        const bImbue = totalImbueCostAlgo(bGems.map((gem) => gem.imbue));
        const aFree = a.piece.budget - aImbue;
        const bFree = b.piece.budget - bImbue;
        const aGemSlots = MAX_GEMS_PER_PIECE - aGems.length;
        const bGemSlots = MAX_GEMS_PER_PIECE - bGems.length;
        const aFit = aGemSlots === 0 ? Math.abs(aFree) : aFree / aGemSlots;
        const bFit = bGemSlots === 0 ? Math.abs(bFree) : bFree / bGemSlots;
        return aFit - bFit;
      })
      .filter(({ piece }) => {
        const key = pieceShapeKey(piece);
        if (shapeSeen.has(key)) return false;
        shapeSeen.add(key);
        return true;
      })
      .map(({ index }) => index);
  };

  const visit = async (
    tokenIndex: number,
    pieces: PieceResult[],
  ): Promise<PieceResult[] | null> => {
    if (signal?.aborted || Date.now() >= deadline) return null;
    await yieldSearchIfNeeded(yieldState);
    searchSteps++;
    if (searchSteps > maxSearchSteps) return null;
    if (tokenIndex >= tokens.length) {
      return pieces;
    }

    const key = `${tokenIndex}|${canonicalPiecesKey(pieces)}`;
    if (seen.has(key)) return null;
    seen.add(key);

    const token = tokens[tokenIndex];
    for (const pieceIndex of tokenPlacementIndexes(token, pieces)) {
      const piece = pieces[pieceIndex];
      const nextPieces = [...pieces];
      nextPieces[pieceIndex] = pieceFromGems(
        piece.slot,
        piece.quality,
        piece.level,
        piece.budget,
        [...piece.gems, token],
      );
      const packed = await visit(tokenIndex + 1, nextPieces);
      if (packed) return packed;
    }

    return null;
  };

  return visit(0, clonePieces(emptyPieces));
}

async function runPatternSetPackSolver(params: {
  entries: PatternEntry[];
  emptyPieces: PieceResult[];
  priorityList: StatTarget[];
  initialDeficit: Record<number, number>;
  maxAttempts?: number;
  timeBudgetMs?: number;
  signal?: AbortSignal;
  onProgress?: (done: number, total: number) => void;
  onBestUpdate?: (results: PieceResult[]) => void;
  onCurrentUpdate?: (results: PieceResult[]) => void;
}): Promise<PieceResult[] | null> {
  const {
    entries,
    emptyPieces,
    priorityList,
    initialDeficit,
    maxAttempts = PATTERN_SET_PACK_ATTEMPTS,
    timeBudgetMs = PATTERN_SET_PACK_TIME_BUDGET_MS,
    signal,
    onProgress,
    onBestUpdate,
    onCurrentUpdate,
  } = params;
  if (entries.length === 0) return clonePieces(emptyPieces);

  const maxGemCount = emptyPieces.length * MAX_GEMS_PER_PIECE;
  const patternSets = (
    await choosePatternSets(entries, maxGemCount, onProgress)
  ).slice(0, maxAttempts);
  const deadline = Date.now() + timeBudgetMs;
  let lastYield = Date.now();

  for (
    let attemptIndex = 0;
    attemptIndex < patternSets.length;
    attemptIndex++
  ) {
    if (signal?.aborted || Date.now() >= deadline) break;
    onProgress?.(
      entries.length + attemptIndex,
      Math.max(1, entries.length + patternSets.length),
    );
    const packed = await tryPackPatternSet({
      patternSet: patternSets[attemptIndex],
      emptyPieces,
      priorityList,
      initialDeficit,
      deadline,
      signal,
    });
    if (packed) {
      const result = clonePieces(packed);
      onBestUpdate?.(result);
      onCurrentUpdate?.(result);
      return result;
    }
    lastYield = await yieldIfNeeded(lastYield);
  }

  return null;
}

async function runPriorityPartialPackSolver(params: {
  entries: PatternEntry[];
  emptyPieces: PieceResult[];
  priorityList: StatTarget[];
  initialDeficit: Record<number, number>;
  realm: number;
  slotCount: number;
  signal?: AbortSignal;
  onProgress?: (done: number, total: number) => void;
  onBestUpdate?: (results: PieceResult[]) => void;
  onCurrentUpdate?: (results: PieceResult[]) => void;
}): Promise<PieceResult[]> {
  const {
    entries,
    emptyPieces,
    priorityList,
    initialDeficit,
    realm,
    slotCount,
    signal,
    onProgress,
    onBestUpdate,
    onCurrentUpdate,
  } = params;

  let best = clonePieces(emptyPieces);
  const selectedEntries: PatternEntry[] = [];

  const publish = (results: PieceResult[]): void => {
    best = clonePieces(results);
    onBestUpdate?.(best);
    onCurrentUpdate?.(best);
  };

  for (let entryIndex = 0; entryIndex < entries.length; entryIndex++) {
    if (signal?.aborted) break;
    onProgress?.(entryIndex, Math.max(1, entries.length));

    const entry = entries[entryIndex];
    const packed = await runPatternSetPackSolver({
      entries: [...selectedEntries, entry],
      emptyPieces,
      priorityList,
      initialDeficit,
      maxAttempts: 260,
      timeBudgetMs: 650,
      signal,
      onProgress,
    });

    if (packed) {
      selectedEntries.push(entry);
      publish(packed);
      continue;
    }

    for (let value = entry.deficit - 1; value > 0; value--) {
      if (signal?.aborted) break;

      const partialPatterns = generateSplitPatterns(
        entry.stat,
        value,
        realm,
        slotCount,
      );
      if (partialPatterns.length === 0) continue;

      const partialPacked = await runPatternSetPackSolver({
        entries: [
          ...selectedEntries,
          {
            stat: entry.stat,
            deficit: value,
            patterns: partialPatterns,
          },
        ],
        emptyPieces,
        priorityList,
        initialDeficit,
        maxAttempts: 220,
        timeBudgetMs: 450,
        signal,
        onProgress,
      });

      if (partialPacked) {
        selectedEntries.push({
          stat: entry.stat,
          deficit: value,
          patterns: partialPatterns,
        });
        publish(partialPacked);
        break;
      }
    }
  }

  return best;
}

/** The blank piece a slot starts from — its imbue budget comes from the level
 *  and quality of the item that slot will end up holding. */
function emptyPieceForSlot(
  slot: eInventorySlot,
  slotQualities: Record<number, number>,
  slotLevels: Record<number, number>,
): PieceResult {
  const quality = slotQualities[slot] ?? 100;
  const level = slotLevels[slot] ?? DEFAULT_PIECE_LEVEL;
  return pieceFromGems(slot, quality, level, getItemBudget(quality, level), []);
}

export function runAutoSpellcraft(params: {
  craftableSlots: eInventorySlot[];
  slotQualities: Record<number, number>;
  slotLevels: Record<number, number>;
  fixedBonuses: Record<number, number>;
  priorityList: StatTarget[];
  realm: number;
}): PieceResult[] {
  return params.craftableSlots.map((slot) =>
    emptyPieceForSlot(slot, params.slotQualities, params.slotLevels),
  );
}

export async function runAutoSpellcraftOptimal(params: {
  craftableSlots: eInventorySlot[];
  slotQualities: Record<number, number>;
  slotLevels: Record<number, number>;
  fixedBonuses: Record<number, number>;
  priorityList: StatTarget[];
  realm: number;
  onProgress?: (done: number, total: number) => void;
  onBestUpdate?: (results: PieceResult[]) => void;
  onCurrentUpdate?: (results: PieceResult[]) => void;
  signal?: AbortSignal;
}): Promise<PieceResult[]> {
  const {
    craftableSlots,
    slotQualities,
    slotLevels,
    fixedBonuses,
    priorityList,
    realm,
    onProgress,
    onBestUpdate,
    onCurrentUpdate,
    signal,
  } = params;

  if (craftableSlots.length === 0) return [];

  const emptyPieceFor = (slot: eInventorySlot) =>
    emptyPieceForSlot(slot, slotQualities, slotLevels);

  // Widest budget first: the biggest pieces are the hardest to fill well.
  const sortedSlots = [...craftableSlots].sort((a, b) => {
    const budgetA = emptyPieceFor(a).budget;
    const budgetB = emptyPieceFor(b).budget;
    return Math.abs(budgetB - budgetA) > 1e-9
      ? budgetB - budgetA
      : Number(a) - Number(b);
  });
  const emptyPieces = sortedSlots.map(emptyPieceFor);

  const initialDeficit = initialDeficitFor(priorityList, fixedBonuses);
  const entries = buildPatternEntries(
    priorityList,
    initialDeficit,
    realm,
    sortedSlots.length,
  );
  onCurrentUpdate?.(emptyPieces);
  onProgress?.(0, Math.max(1, entries.length + 1));
  await yieldIfNeeded(0);

  const packedPatternSet = await runPatternSetPackSolver({
    entries,
    emptyPieces,
    priorityList,
    initialDeficit,
    signal,
    onProgress,
    onBestUpdate,
    onCurrentUpdate,
  });
  if (packedPatternSet) {
    onProgress?.(1, 1);
    return packedPatternSet;
  }

  const priorityPartial = await runPriorityPartialPackSolver({
    entries,
    emptyPieces,
    priorityList,
    initialDeficit,
    realm,
    slotCount: sortedSlots.length,
    signal,
    onProgress,
    onBestUpdate,
    onCurrentUpdate,
  });
  if (!signal?.aborted) {
    onProgress?.(1, 1);
  }
  return priorityPartial;
}

export function analyzeAutoSpellcraftResults(params: {
  results: PieceResult[];
  priorityList: StatTarget[];
  fixedBonuses: Record<number, number>;
}): AutoSpellcraftDiagnostics {
  const { results, priorityList, fixedBonuses } = params;
  const initialDeficit = initialDeficitFor(priorityList, fixedBonuses);
  const placed = computePlacedByProperty(results);
  const remainingDeficit = remainingFromPlaced(
    priorityList,
    initialDeficit,
    placed,
  );
  const metrics = evaluateResults(results, priorityList, initialDeficit);

  return {
    ...metrics,
    initialDeficit,
    remainingDeficit,
  };
}
