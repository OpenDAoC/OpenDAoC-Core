import { invoke } from "./index";

export async function open(options?: unknown): Promise<string | null> {
  return invoke("runtime_dialog_open", { options });
}

export async function ask(text: string, options?: unknown): Promise<boolean> {
  return invoke("runtime_dialog_ask", { text, options });
}

export async function message(text: string, options?: unknown): Promise<void> {
  await invoke("runtime_dialog_message", { text, options });
}
