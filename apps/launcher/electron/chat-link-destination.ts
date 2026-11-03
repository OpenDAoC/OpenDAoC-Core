// Companion chat links may open only fixed Wiki/Map destinations, never an
// arbitrary native command, window name, URL, or player-supplied route.
export function companionChatLinkDestination(value: unknown) {
  if (!value || typeof value !== "object")
    throw new Error("Invalid chat link.");
  const link = value as Record<string, unknown>;
  if (typeof link.id !== "string" || !/^[0-9a-f]{24}$/.test(link.id))
    throw new Error("Invalid chat link reference.");
  let windowName: "Wiki" | "Map";
  let payload: Record<string, unknown>;
  if (
    link.kind === "wiki" &&
    typeof link.pageId === "string" &&
    /^[0-9a-f]{32}$/i.test(link.pageId)
  ) {
    windowName = "Wiki";
    payload = { wikiPageId: link.pageId };
  } else if (
    link.kind === "quest" &&
    Number.isSafeInteger(link.questId) &&
    Number(link.questId) > 0
  ) {
    windowName = "Map";
    payload = { sharedQuestId: link.questId };
  } else if (
    link.kind === "location" &&
    link.location &&
    typeof link.location === "object"
  ) {
    const place = link.location as Record<string, unknown>;
    if (
      !Number.isSafeInteger(place.zoneId) ||
      Number(place.zoneId) < 0 ||
      Number(place.zoneId) > 65535 ||
      !Number.isSafeInteger(place.regionId) ||
      Number(place.regionId) < 0 ||
      typeof place.zoneName !== "string" ||
      place.zoneName.length > 160 ||
      ![place.x, place.y].every(
        (n) =>
          typeof n === "number" && Number.isFinite(n) && n >= 0 && n <= 65535,
      ) ||
      typeof place.z !== "number" ||
      !Number.isFinite(place.z) ||
      place.z < -65535 ||
      place.z > 65535
    )
      throw new Error("Invalid chat link location.");
    windowName = "Map";
    payload = {
      sharedLocation: {
        id: link.id,
        zoneId: place.zoneId,
        zoneName: place.zoneName,
        regionId: place.regionId,
        x: place.x,
        y: place.y,
        z: place.z,
      },
    };
  } else throw new Error("Unsupported chat link destination.");
  return {
    dto: { WindowName: windowName },
    extraData: { payload, forceShow: true },
  };
}
