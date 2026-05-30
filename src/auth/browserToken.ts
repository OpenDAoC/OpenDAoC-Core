type BrowserTokenSource = "launcher" | "website";

const STORAGE_KEY = "accessToken";

let browserToken: string | undefined;
let browserTokenSource: BrowserTokenSource | undefined;

const readStoredLauncherToken = () => {
  if (typeof window === "undefined") {
    return undefined;
  }

  return localStorage.getItem(STORAGE_KEY) || undefined;
};

const writeStoredLauncherToken = (token: string | undefined) => {
  if (typeof window === "undefined") {
    return;
  }

  if (token) {
    localStorage.setItem(STORAGE_KEY, token);
  } else {
    localStorage.removeItem(STORAGE_KEY);
  }
};

export const getBrowserBTToken = () =>
  browserToken || readStoredLauncherToken();

export const setBrowserBTToken = (
  token: string | undefined,
  source: BrowserTokenSource,
) => {
  browserToken = token;
  browserTokenSource = token ? source : undefined;

  if (source === "launcher") {
    writeStoredLauncherToken(token);
  }
};

export const setWebsiteBrowserBTToken = (token: string | undefined) => {
  if (browserTokenSource === "launcher") {
    return;
  }

  setBrowserBTToken(token, "website");
};

export const clearBrowserBTToken = () => {
  browserToken = undefined;
  browserTokenSource = undefined;
  writeStoredLauncherToken(undefined);
};
