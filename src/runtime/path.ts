function parts(value: string): string[] {
  return value.replace(/\\/g, "/").split("/").filter(Boolean);
}

export async function join(...values: string[]): Promise<string> {
  const prefix = /^[A-Za-z]:/.exec(values[0] ?? "")?.[0];
  const joined = parts(values.join("/")).join("/");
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
  const prefix = /^[A-Za-z]:/.exec(value)?.[0];
  return prefix
    ? `${prefix}/${output.join("/").replace(new RegExp(`^${prefix}/?`, "i"), "")}`
    : output.join("/");
}
