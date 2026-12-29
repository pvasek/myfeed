import { useCallback, useEffect, useState } from 'react';

export class ApiError extends Error {
  constructor(public status: number) {
    super(`The server answered ${status}.`);
  }
}

export async function read<T>(url: string): Promise<T> {
  const response = await fetch(url);
  if (!response.ok) throw new ApiError(response.status);
  return response.json();
}

/** Loads something from the server. `reload` fetches it again and keeps the old value until then. */
export function useApi<T>(url: string) {
  const [state, setState] = useState<{ url: string; data?: T; error?: string; missing?: boolean }>({ url });
  const reload = useCallback(
    () => read<T>(url).then(
      (data) => setState({ url, data }),
      (e: Error) => setState({ url, error: e.message, missing: e instanceof ApiError && e.status === 404 }),
    ),
    [url],
  );
  useEffect(() => { void reload(); }, [reload]);
  /** Changes what is shown without asking the server again. */
  const adjust = useCallback((change: (data: T) => T) => setState((s) => (s.data === undefined ? s : { ...s, data: change(s.data) })), []);
  return { ...(state.url === url ? state : { url, data: undefined, error: undefined, missing: undefined }), reload, adjust };
}

/** Sends a change. Fails when the server refuses it. */
export async function send(method: 'POST' | 'PUT' | 'DELETE', url: string, body: object = {}) {
  const response = await fetch(url, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  if (!response.ok) throw new ApiError(response.status);
}

/** Sends something and reads the answer. A refusal fails with the reason the server gives. */
export async function ask<T>(url: string, body: object): Promise<T> {
  const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  if (response.ok) return response.json();
  const reason = await response.json().then((r: { error?: string }) => r.error, () => undefined);
  throw reason ? new Error(reason) : new ApiError(response.status);
}

/** Changes with a message when one fails. */
export function useChange(prefix = 'That could not be saved. ') {
  const [error, setError] = useState<string>();
  const change = useCallback(async (work: () => Promise<unknown>) => {
    setError(undefined);
    try {
      await work();
    } catch (e) {
      setError(prefix + (e as Error).message);
    }
  }, [prefix]);
  return { error, change };
}
