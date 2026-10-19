import { invoke } from "./index";

export async function open(options?: unknown): Promise<string | null> {
  return invoke("runtime_dialog_open", { options });
}

export async function openDataUrls(
  options?: unknown,
): Promise<string[] | null> {
  const source =
    options && typeof options === "object" && !Array.isArray(options)
      ? (options as Record<string, unknown>)
      : {};
  return invoke<string[] | null>("runtime_dialog_open", {
    options: { ...source, dataUrl: true },
  });
}

export async function ask(text: string, options?: unknown): Promise<boolean> {
  return invoke("runtime_dialog_ask", { text, options });
}

export async function message(text: string, options?: unknown): Promise<void> {
  await invoke("runtime_dialog_message", { text, options });
}
