/**
 * Server configuration — mirrors Assets/CompanionScan/Core/ServerConfig.cs.
 *
 * Resolution order for baseUrl:
 *   1. localStorage key `CompanionScan.ServerBaseUrl`
 *   2. Constructor argument / default
 */
export class ServerConfig {
  static readonly LocalStorageKey = 'CompanionScan.ServerBaseUrl';

  private destination: { url: string } | null = null;
  private firstCapture: string | null = null;

  private static safeBase(value: string): string | null {
    try {
      const url = new URL(value);
      const local = ['127.0.0.1', '[::1]', 'localhost'].includes(url.hostname);
      if ((url.protocol !== 'https:' && !(local && url.protocol === 'http:')) ||
          url.username || url.password || url.href.includes('?') || url.href.includes('#')) return null;
      return url.href.replace(/\/$/, '');
    } catch { return null; }
  }

  /** Consent stays in memory and is tied to one normalized destination. A
   * different server cannot inherit any captures still in the scene. */
  allowSending(allow: boolean, selected = ''): void {
    this.destination = null;
    if (!allow) return;
    const base = ServerConfig.safeBase(selected);
    if (!base || base !== ServerConfig.safeBase(this.resolveBaseUrl())) {
      throw new Error('Review the server address before allowing transfers.');
    }
    if (this.firstCapture && this.firstCapture !== base) {
      throw new Error('Export locally and reload to start a scan on another server.');
    }
    this.destination = { url: base };
  }

  captureDestination(): { url: string } | null {
    if (!this.destination) return null;
    const target = this.destination;
    if (ServerConfig.safeBase(this.resolveBaseUrl()) !== target.url || target !== this.destination) return null;
    this.firstCapture = this.destination.url;
    return this.destination;
  }

  baseUrl: string;
  boxThreshold: number;
  textThreshold: number;
  requestTimeoutMs: number;
  retryCount: number;
  retryDelayMs: number;

  constructor(opts: Partial<ServerConfig> = {}) {
    this.baseUrl = opts.baseUrl ?? ServerConfig.getDefaultBaseUrl();
    this.boxThreshold = opts.boxThreshold ?? 0.35;
    this.textThreshold = opts.textThreshold ?? 0.25;
    this.requestTimeoutMs = opts.requestTimeoutMs ?? 6000;
    this.retryCount = opts.retryCount ?? 2;
    this.retryDelayMs = opts.retryDelayMs ?? 500;
  }

  private static getDefaultBaseUrl(): string {
    if (typeof window !== 'undefined') {
      const { origin, protocol } = window.location;
      if (protocol === 'http:' || protocol === 'https:') {
        return origin;
      }
    }
    return 'http://localhost:8000';
  }

  /** Returns the effective base URL, giving localStorage the highest priority. */
  resolveBaseUrl(): string {
    try {
      const stored = localStorage.getItem(ServerConfig.LocalStorageKey);
      if (stored !== null) {
        const base = ServerConfig.safeBase(stored);
        if (base) return base;
        // Older versions saved the text before checking for embedded credentials.
        this.destination = null;
        localStorage.removeItem(ServerConfig.LocalStorageKey);
      }
    } catch {
      this.destination = null;
    }
    return this.baseUrl;
  }

  /** Validate before writing. Never substitute a previous address for rejected input. */
  setBaseUrlOverride(value: string): void {
    const base = ServerConfig.safeBase(value);
    if (this.destination?.url !== base) this.destination = null;
    if (!base) throw new Error('Use HTTPS without credentials, query parameters or fragments.');
    try {
      localStorage.setItem(ServerConfig.LocalStorageKey, base);
    } catch {
      this.destination = null;
      throw new Error('Server settings could not be saved. Exports download locally.');
    }
  }
}
