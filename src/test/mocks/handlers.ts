import { http, HttpResponse } from "msw";
import { launcherScenarios, TEST_TOKEN } from "./fixtures";

// Match both the local test host and the production-shaped URL used by modules
// imported without Vite environment overrides.
const api = (path: string) => `*/${path}`;

export const handlers = [
  http.get("http://localhost:3000/api/auth/launcher-token", () =>
    HttpResponse.json({ token: TEST_TOKEN }),
  ),
  http.get(api("player-info"), ({ request }) => {
    if (request.headers.get("BT") !== TEST_TOKEN) {
      return new HttpResponse("Unauthorized", { status: 401 });
    }
    return HttpResponse.json(launcherScenarios.authenticatedPlayer);
  }),
  http.get(api("inventory/equipped"), () =>
    HttpResponse.json(launcherScenarios.emptyInventory),
  ),
];
