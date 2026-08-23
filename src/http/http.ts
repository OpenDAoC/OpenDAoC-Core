import { getApiUrl } from "../config";
import { getBTToken } from "../auth/token";
import { runtimeFetch as tauriFetch } from "../runtime/network";

const MAX_ERROR_BODY_LENGTH = 180;

const readResponseText = async (response: Response): Promise<string> => {
  try {
    return await response.text();
  } catch (error) {
    console.warn("[HTTP] failed to read response body", error);
    return "";
  }
};

const formatResponseError = (response: Response, bodyText: string): string => {
  const trimmedBody = bodyText.trim();
  const responseLabel =
    response.status > 0
      ? `${response.status} ${response.statusText || "HTTP error"}`.trim()
      : response.statusText || "Network error";

  if (!trimmedBody) {
    return `Server request failed (${responseLabel}). Please try again.`;
  }

  const message =
    trimmedBody.length > MAX_ERROR_BODY_LENGTH
      ? `${trimmedBody.slice(0, MAX_ERROR_BODY_LENGTH)}...`
      : trimmedBody;

  return `Server request failed (${responseLabel}): ${message}`;
};

const parseJsonResponse = async (response: Response) => {
  const bodyText = await readResponseText(response);

  if (!response.ok) {
    throw new Error(formatResponseError(response, bodyText));
  }

  if (!bodyText.trim()) {
    return null;
  }

  try {
    return JSON.parse(bodyText);
  } catch (error) {
    console.warn("[HTTP] invalid JSON response", {
      url: response.url,
      status: response.status,
      contentType: response.headers.get("content-type"),
      bodyPreview: bodyText.slice(0, MAX_ERROR_BODY_LENGTH),
      error,
    });
    throw new Error(
      "The server returned an invalid response. Please try again in a moment.",
    );
  }
};

export const httpGet = async (
  url: string,
  options?: { signal?: AbortSignal },
) => {
  const fullUrl = getApiUrl(url);

  const token = await getBTToken();
  if (isInExecutable()) {
    const response = await tauriFetch(fullUrl, {
      method: "GET",
      headers: { BT: token ?? "" },
      signal: options?.signal,
    });
    return await parseJsonResponse(response as Response);
  } else {
    const response = await fetch(fullUrl, {
      method: "GET",
      headers: {
        "Content-type": "application/json; charset=UTF-8",
        BT: token ?? "",
      },
      signal: options?.signal,
    });
    return await parseJsonResponse(response);
  }
};
export const httpPost = async (
  url: string,
  bodyData: any,
  options?: { signal?: AbortSignal },
) => {
  const fullUrl = getApiUrl(url);
  console.log("fullUrl", fullUrl);

  const token = await getBTToken();
  if (isInExecutable()) {
    const response = await tauriFetch(fullUrl, {
      method: "POST",
      body: JSON.stringify(bodyData),
      headers: {
        "Content-type": "application/json; charset=UTF-8",
        BT: token ?? "",
      },
      signal: options?.signal,
    });
    return await parseJsonResponse(response as Response);
  } else {
    const response = await fetch(fullUrl, {
      method: "POST",
      body: JSON.stringify(bodyData),
      headers: {
        "Content-type": "application/json; charset=UTF-8",
        BT: token ?? "",
      },
      signal: options?.signal,
    });
    return await parseJsonResponse(response);
  }
};
export const isInExecutable = () => {
  const win: any = window;
  try {
    return Boolean(win.blackthorn);
  } catch (err) {
    return false;
  }
};
// Kept under the old export name while feature code migrates. This now means
// "running in a native launcher host", whether Electron or legacy Tauri.
export const isTauri =
  typeof window !== "undefined" && Boolean(window.blackthorn);
export const isCefInGame =
  typeof window !== "undefined" &&
  new URLSearchParams(window.location.search).get("btuiHost") === "cef";

export function getBtuiHostFromSearch(search: string): string | null {
  const query = new URLSearchParams(search);
  const directHost = query.get("btuiHost");
  if (directHost) return directHost;

  // Electron initially loads companion surfaces through the launcher route,
  // carrying the actual BTUI route in an encoded `redirect` parameter while
  // authentication is being resolved. Keep renderer-side host detection in
  // sync with the Electron main process during that transition.
  const redirect = query.get("redirect");
  if (!redirect) return null;
  try {
    return new URL(redirect, "https://launcher.invalid").searchParams.get(
      "btuiHost",
    );
  } catch (_error) {
    return null;
  }
}

const requestedBtuiHost =
  typeof window === "undefined"
    ? null
    : getBtuiHostFromSearch(window.location.search);
export const isCompanionWindow = isTauri && requestedBtuiHost === "companion";
export let isLauncherCefMode =
  isTauri && !isCompanionWindow && window.blackthorn?.app.cefEnabled() === true;

/** Keep routing in sync with the persisted selection. The main process makes
 * the authoritative launch-time decision; this local value decides whether
 * renderer-originated window requests use CEF or Electron companion windows. */
export function setLauncherBtuiPresentation(mode: "inGame" | "companion") {
  isLauncherCefMode =
    isTauri &&
    !isCompanionWindow &&
    mode === "inGame" &&
    window.blackthorn?.app.cefEnabled() === true;
}

// Route-level capability: a BTUI screen may render in either the current
// Tauri webview or the CEF in-game host. Native operations still need to check
// isTauri until they move behind the planned BTUIRuntime adapter.
export const isBTUIRuntime = isTauri || isCefInGame;
