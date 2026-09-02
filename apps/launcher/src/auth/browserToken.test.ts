import {
  clearBrowserBTToken,
  getBrowserBTToken,
  setBrowserBTToken,
  setWebsiteBrowserBTToken,
} from "./browserToken";

describe("browser launcher token", () => {
  afterEach(() => clearBrowserBTToken());

  it("persists launcher tokens and clears them", () => {
    setBrowserBTToken("launcher-token", "launcher");
    expect(getBrowserBTToken()).toBe("launcher-token");
    expect(localStorage.getItem("accessToken")).toBe("launcher-token");

    clearBrowserBTToken();
    expect(getBrowserBTToken()).toBeUndefined();
    expect(localStorage.getItem("accessToken")).toBeNull();
  });

  it("does not let a website session replace an explicit launcher token", () => {
    setBrowserBTToken("launcher-token", "launcher");
    setWebsiteBrowserBTToken("website-token");
    expect(getBrowserBTToken()).toBe("launcher-token");
  });

  it("uses a website token when no launcher token exists", () => {
    setWebsiteBrowserBTToken("website-token");
    expect(getBrowserBTToken()).toBe("website-token");
    expect(localStorage.getItem("accessToken")).toBeNull();
  });
});
