import { describe, expect, it } from "vitest";
import { getPatternObjectId } from "./patternWindowData";

describe("getPatternObjectId", () => {
  it("reads the server delve payload", () => {
    expect(
      getPatternObjectId({
        patternObjectId: "pattern-object-id",
        patternName: "Fiery Pattern",
      }),
    ).toBe("pattern-object-id");
  });

  it("reads wrapped and serialized-contract variants", () => {
    expect(
      getPatternObjectId({ payload: { patternObjectId: "wrapped-id" } }),
    ).toBe("wrapped-id");
    expect(getPatternObjectId({ PatternObjectId: "contract-id" })).toBe(
      "contract-id",
    );
  });

  it("returns an empty id for unrelated window state", () => {
    expect(getPatternObjectId({ scale: 100 })).toBe("");
  });
});
