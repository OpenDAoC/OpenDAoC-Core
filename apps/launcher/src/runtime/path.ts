function parts(value: string): string[] {
  return value.replace(/\\/g, "/").split("/").filter(Boolean);
}

function root(value: string): string {
  if (/^[A-Za-z]:/.test(value)) return /^[A-Za-z]:/.exec(value)?.[0] ?? "";
  return value.replace(/\\/g, "/").startsWith("/") ? "/" : "";
}

export async function join(...values: string[]): Promise<string> {
  const prefix = root(values[0] ?? "");
  const joined = parts(values.join("/")).join("/");
  if (prefix === "/") return `/${joined}`;
  return prefix
    ? `${prefix}/${joined.replace(new RegExp(`^${prefix}/?`, "i"), "")}`
    : joined;
}

export async function normalize(value: string): Promise<string> {
  const output: string[] = [];
  for (const part of parts(value)) {
    if (part === ".") continue;
    if (part === "..") output.pop();
    else output.push(part);
  }
  const prefix = root(value);
  if (prefix === "/") return `/${output.join("/")}`;
  return prefix
    ? `${prefix}/${output.join("/").replace(new RegExp(`^${prefix}/?`, "i"), "")}`
    : output.join("/");
}
