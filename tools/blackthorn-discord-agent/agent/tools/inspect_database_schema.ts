import { defineTool } from "eve/tools";
import { z } from "zod";
import { inspectDatabaseSchema } from "../../lib/database.js";

export default defineTool({
  description: "Discover Blackthorn application database tables and non-sensitive columns by table or column name before writing a SELECT query.",
  inputSchema: z.object({
    search: z.string().trim().min(1).max(100),
  }),
  async execute({ search }) {
    return { columns: await inspectDatabaseSchema(search), cappedAt: 300 };
  },
});
