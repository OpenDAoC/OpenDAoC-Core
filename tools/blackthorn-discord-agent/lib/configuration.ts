import fs from "node:fs";
import path from "node:path";

function readEnvFileValue(filePath: string, name: string): string | undefined {
  try {
    const line = fs.readFileSync(filePath, "utf8").split(/\r?\n/).find((entry) => entry.trimStart().startsWith(`${name}=`));
    if (!line) return undefined;
    const value = line.slice(line.indexOf("=") + 1).trim().replace(/^(['"])(.*)\1$/, "$2");
    return value || undefined;
  } catch { return undefined; }
}

export function bugApiKey(): string | undefined {
  const direct = process.env.BLACKTHORN_BTAPI_KEY?.trim();
  if (direct) return direct;
  const fallbackFile = process.env.BLACKTHORN_BUG_AGENT_ENV_FILE?.trim() || path.resolve(process.cwd(), "..", "bug-triage-agent", ".env");
  return readEnvFileValue(fallbackFile, "BLACKTHORN_BTAPI_KEY");
}

export function bugApiBaseUrl(): string {
  const direct = process.env.BLACKTHORN_API_BASE_URL?.trim();
  if (direct) return direct.replace(/\/$/, "");
  const fallbackFile = process.env.BLACKTHORN_BUG_AGENT_ENV_FILE?.trim() || path.resolve(process.cwd(), "..", "bug-triage-agent", ".env");
  return (readEnvFileValue(fallbackFile, "BLACKTHORN_API_BASE_URL") || "https://game-prod.blackthorn-daoc.com/api").replace(/\/$/, "");
}
