import type { Envelope } from "./protocol";

type Listener = (envelope: Envelope) => void;

export class DashboardClient {
  private readonly listeners = new Set<Listener>();
  private readonly onMessage = (event: MessageEvent<Envelope>) => {
    const envelope = event.data;
    if (!envelope || envelope.protocolVersion !== 6) return;
    for (const listener of this.listeners) listener(envelope);
  };

  constructor() {
    window.chrome?.webview?.addEventListener("message", this.onMessage);
  }

  subscribe(listener: Listener): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  send(type: string, payload: unknown = {}): string {
    const requestId = crypto.randomUUID();
    window.chrome?.webview?.postMessage({ protocolVersion: 6, type, requestId, payload });
    return requestId;
  }

  dispose(): void {
    window.chrome?.webview?.removeEventListener("message", this.onMessage);
    this.listeners.clear();
  }
}

export const dashboardClient = new DashboardClient();
