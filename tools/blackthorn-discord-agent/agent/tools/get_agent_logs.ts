import { defineTool } from "eve/tools";
import { z } from "zod";
import { recentOperationalFailures } from "../../lib/observability.js";

export default defineTool({
  description: "Return redacted recent agent failure metadata. Administrators only; never returns prompts, Discord IDs, database values, stack traces, or credentials.",
  inputSchema: z.object({ limit: z.number().int().min(1).max(50).default(20) }),
  execute({ limit }, ctx) {
    if (ctx.session.auth.current?.attributes?.is_admin !== "true") throw new Error("Administrator role required.");
    return { failures: recentOperationalFailures(limit) };
  },
});
