import * as Sentry from "@sentry/react";
import React from "react";
import {
  createRoutesFromChildren,
  matchRoutes,
  useLocation,
  useNavigationType,
} from "react-router-dom";

Sentry.init({
  dsn:
    import.meta.env.VITE_SENTRY_DSN ??
    "https://39572f3df4cb18d24a16a9d3298ff0cc@o1087583.ingest.us.sentry.io/4511938282455040",
  environment:
    import.meta.env.VITE_LAUNCHER_ENVIRONMENT ?? import.meta.env.MODE,
  release: import.meta.env.VITE_APP_VERSION,
  integrations: [
    Sentry.reactRouterV7BrowserTracingIntegration({
      useEffect: React.useEffect,
      useLocation,
      useNavigationType,
      createRoutesFromChildren,
      matchRoutes,
    }),
  ],
  tracesSampleRate: import.meta.env.DEV ? 1.0 : 0.2,
  // These are expected launcher states/user-facing authentication failures,
  // not actionable application errors.
  ignoreErrors: [
    /The gameserver is currently closed for connections/i,
    /Failed to fetch \(game-live\.blackthorn-daoc\.com\)/i,
    /Wrong username or password\./i,
    /Server request failed \(502 HTTP error\): Bad Gateway/i,
  ],
  tracePropagationTargets: [
    "localhost",
    /^https:\/\/game-live\.blackthorn-daoc\.com/,
  ],
});
