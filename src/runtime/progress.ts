import { listen, type UnlistenFn } from "./index";

export class Channel<T> {
  onmessage: ((message: T) => void) | null = null;
  readonly id = crypto.randomUUID();
  private unlisten: UnlistenFn | null = null;
  private readonly ready: Promise<void>;

  constructor() {
    this.ready = listen<T>(`runtime-channel:${this.id}`, (event) =>
      this.dispatch(event.payload),
    ).then((unlisten) => {
      this.unlisten = unlisten;
    });
  }

  dispatch(message: T): void {
    this.onmessage?.(message);
  }
  toJSON(): { channelId: string } {
    return { channelId: this.id };
  }
  async waitUntilReady(): Promise<void> {
    await this.ready;
  }
  dispose(): void {
    this.unlisten?.();
    this.unlisten = null;
  }
}
