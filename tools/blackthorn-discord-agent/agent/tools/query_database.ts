import { defineTool } from "eve/tools";
import { z } from "zod";
import { selectDatabase } from "../../lib/database.js";
import { isAllowedDiscordLocation } from "../../lib/access-control.js";

export default defineTool({
  description: "Guarded escape hatch for one read-only SELECT query against any table, available to users in configured Discord guild/channel allowlists. Prefer dedicated parameterized tools. Explicit columns are required; sensitive fields and SELECT * are blocked; results are capped at 100 rows.",
  inputSchema: z.object({
    sql: z.string().trim().min(8).max(12_000),
  }),
  async execute({ sql }, ctx) {
    const auth = ctx.session.auth.current;
    const value = (name: string) => {
      const raw = auth?.attributes?.[name];
      return typeof raw === "string" ? raw : raw?.[0];
    };
    if (auth?.authenticator !== "discord" || !isAllowedDiscordLocation(value("guild_id"), value("channel_id"))) {
      throw new Error("Read-only SQL is available only from a configured Discord guild and channel.");
    }
    return selectDatabase(sql);
  },
});
