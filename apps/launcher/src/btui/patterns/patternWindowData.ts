export function getPatternObjectId(data: unknown): string {
  if (!data || typeof data !== "object") return "";

  const value = data as Record<string, unknown>;
  const payload =
    value.payload && typeof value.payload === "object"
      ? (value.payload as Record<string, unknown>)
      : undefined;
  const pattern =
    value.pattern && typeof value.pattern === "object"
      ? (value.pattern as Record<string, unknown>)
      : undefined;
  const candidate =
    value.patternObjectId ??
    value.PatternObjectId ??
    payload?.patternObjectId ??
    payload?.PatternObjectId ??
    pattern?.objectId ??
    pattern?.ObjectId;

  return typeof candidate === "string" ? candidate : "";
}
