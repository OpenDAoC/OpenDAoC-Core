import { defineTool } from "eve/tools";
import { z } from "zod";
import { selectDatabase } from "../../lib/database.js";

export default defineTool({
  description: "Administrator-only escape hatch for one read-only SELECT query against any table in the Blackthorn application database. Prefer dedicated parameterized tools. Explicit columns are required; sensitive fields and SELECT * are blocked; results are capped at 100 rows.",
  inputSchema: z.object({
    sql: z.string().trim().min(8).max(12_000),
  }),
  async execute({ sql }, ctx) {
    if (ctx.session.auth.current?.attributes?.is_admin !== "true") throw new Error("Administrator role required for arbitrary SQL. Use a dedicated read-only lookup tool instead.");
    return selectDatabase(sql);
  },
});
