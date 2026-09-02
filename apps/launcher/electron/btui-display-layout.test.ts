import assert from "node:assert/strict";
import test from "node:test";
import {
  clampToWorkArea,
  displayFingerprint,
  normalizeBtuiPresentation,
  resolvePreferredDisplay,
  type DisplayLike,
} from "./btui-display-layout.ts";

const primary: DisplayLike = {
  id: 1,
  label: "Primary",
  bounds: { x: 0, y: 0, width: 1920, height: 1080 },
};
const left: DisplayLike = {
  id: 2,
  label: "DELL U2720Q",
  bounds: { x: -2560, y: -240, width: 2560, height: 1440 },
};

test("presentation normalization is backwards-compatible and rejects malformed displays", () => {
  assert.deepEqual(normalizeBtuiPresentation(undefined), { mode: "inGame" });
  assert.deepEqual(
    normalizeBtuiPresentation({ mode: "companion", display: { id: "2" } }),
    { mode: "companion" },
  );
  assert.deepEqual(
    normalizeBtuiPresentation({ mode: "companion", display: left }),
    { mode: "companion", display: left },
  );
});

test("preferred display survives id changes through label and bounds fallbacks", () => {
  const preference = { id: 99, label: left.label, bounds: left.bounds };
  assert.equal(
    resolvePreferredDisplay([primary, left], preference, primary),
    left,
  );

  const relabeled = { ...left, id: 7, label: "Generic PnP Monitor" };
  assert.equal(
    resolvePreferredDisplay([primary, relabeled], preference, primary),
    relabeled,
  );
  assert.equal(
    resolvePreferredDisplay(
      [primary],
      { ...preference, label: "Missing", bounds: { ...left.bounds, width: 1 } },
      primary,
    ),
    primary,
  );
});

test("window bounds clamp correctly on negative-coordinate and small work areas", () => {
  assert.deepEqual(
    clampToWorkArea(
      { x: -3000, y: -500, width: 1000, height: 700 },
      { x: -2560, y: -240, width: 2560, height: 1400 },
    ),
    { x: -2560, y: -240, width: 1000, height: 700 },
  );
  assert.deepEqual(
    clampToWorkArea(
      { x: 500, y: 500, width: 2000, height: 1200 },
      { x: 0, y: 0, width: 1280, height: 720 },
    ),
    { x: 0, y: 0, width: 1280, height: 720 },
  );
});

test("display profile keys distinguish otherwise identical attached monitors", () => {
  assert.notEqual(
    displayFingerprint(left),
    displayFingerprint({ ...left, id: 200 }),
  );
});
