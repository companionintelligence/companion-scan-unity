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

  /** Consent stays in memory and is tied to one normalized destination. A
   * different server cannot inherit any captures still in the scene. */
  allowSending(allow: boolean): void {
    this.destination = null;
    if (!allow) return;
    const url = new URL(this.resolveBaseUrl());
    const local = ['127.0.0.1', '[::1]', 'localhost'].includes(url.hostname);
    if ((url.protocol !== 'https:' && !(local && url.protocol === 'http:')) ||
        url.username || url.password || url.search || url.hash) {
      throw new Error('Use HTTPS without credentials or query parameters.');
    }
    const base = url.href.replace(/\/$/, '');
    if (this.firstCapture && this.firstCapture !== base) {
      throw new Error('Export locally and reload to start a scan on another server.');
    }
    this.destination = { url: base };
  }

  captureDestination(): { url: string } | null {
    if (!this.destination) return null;
    try {
      if (new URL(this.resolveBaseUrl()).href.replace(/\/$/, '') !== this.destination.url) return null;
    } catch { return null; }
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
    const stored = localStorage.getItem(ServerConfig.LocalStorageKey);
    if (stored && stored.trim()) return stored.trim();
    return this.baseUrl;
  }

  /** Persist a custom base URL override into localStorage. */
  setBaseUrlOverride(url: string): void {
    if (url.trim() !== this.resolveBaseUrl()) this.destination = null;
    if (url && url.trim()) {
      localStorage.setItem(ServerConfig.LocalStorageKey, url.trim());
    } else {
      localStorage.removeItem(ServerConfig.LocalStorageKey);
    }
  }
}
