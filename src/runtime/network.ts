import { invoke } from "./index";

export async function runtimeFetch(
  input: RequestInfo | URL,
  init?: RequestInit,
): Promise<Response> {
  const url = input instanceof Request ? input.url : input.toString();
  const headers = [...new Headers(init?.headers).entries()];
  const result = await invoke<{
    url: string;
    status: number;
    statusText: string;
    headers: [string, string][];
    body: ArrayBuffer;
  }>("runtime_http_fetch", {
    url,
    options: {
      method: init?.method,
      headers,
      body: typeof init?.body === "string" ? init.body : undefined,
    },
  });
  return new Response(result.body, {
    status: result.status,
    statusText: result.statusText,
    headers: result.headers,
  });
}

export interface DownloadProgress {
  progress: number;
  total: number;
}
export async function download(
  url: string,
  destination: string,
  progress?: (event: DownloadProgress) => void,
): Promise<void> {
  void progress; // Electron progress is delivered by the host event bridge in a later slice.
  void progress;
  await invoke("runtime_download", { url, destination });
}
