type BrowserTokenSource = "launcher" | "website";

let browserToken: string | undefined;
let browserTokenSource: BrowserTokenSource | undefined;

export const getBrowserBTToken = () => browserToken;

export const setBrowserBTToken = (
  token: string | undefined,
  source: BrowserTokenSource,
) => {
  browserToken = token;
  browserTokenSource = token ? source : undefined;
};

export const setWebsiteBrowserBTToken = (token: string | undefined) => {
  if (browserTokenSource === "launcher") {
    return;
  }

  setBrowserBTToken(token, "website");
};
