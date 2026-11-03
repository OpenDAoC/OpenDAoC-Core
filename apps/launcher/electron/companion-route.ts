export function companionWindowRoute(
  route: string,
  options: { scale?: number; clickThrough?: boolean } = {},
): string {
  const parameters = new URLSearchParams();
  if (options.scale !== undefined) {
    parameters.set("windowScale", String(options.scale));
  }
  parameters.set("btuiHost", "companion");
  if (options.clickThrough) parameters.set("btuiClickThrough", "1");

  return `${route}${route.includes("?") ? "&" : "?"}${parameters}`;
}
