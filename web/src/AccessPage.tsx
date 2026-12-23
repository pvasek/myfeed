import { useState, type FormEvent } from 'react';
import { ask, send, useApi, useChange } from './api';
import { day } from './text';
import type { Me } from './types';

type AccessData = { administrator: string | null; people: { email: string; since: string }[] };

export function AccessPage({ me }: { me?: Me }) {
  return (
    <main className="front sourcespage">
      <h1>Who has access</h1>
      {me && (me.isAdministrator ? <People /> : <p className="notice">Only the administrator can see and change this.</p>)}
    </main>
  );
}

function People() {
  const { data, error: loadError, reload } = useApi<AccessData>('/api/access');
  const { error, change } = useChange('');
  const [typed, setTyped] = useState('');
  const approve = (e: FormEvent) => {
    e.preventDefault();
    if (!typed.trim()) return;
    void change(async () => {
      await ask('/api/access', { email: typed });
      setTyped('');
      await reload();
    });
  };
  const remove = (email: string) => change(async () => {
    await send('DELETE', `/api/access?email=${encodeURIComponent(email)}`);
    await reload();
  });
  return (
    <>
      {loadError && <p role="alert" className="notice warn">This page could not be loaded. {loadError}</p>}
      {data && (
        <section aria-label="Access" className="panel">
          <form onSubmit={approve} noValidate className="addform">
            <label>Google account<input type="email" inputMode="email" placeholder="name@example.com" value={typed} onChange={(e) => setTyped(e.target.value)} autoComplete="off" /></label>
            <button type="submit" className="btn primary">Give access</button>
          </form>
          {error && <p role="alert" className="notice warn">{error}</p>}
          {!data.administrator && <p className="notice warn">No administrator is set. Set Auth:AdminEmail in the app’s settings.</p>}
          <ul aria-label="People with access" className="rows">
            {data.administrator && (
              <li><div><b>{data.administrator}</b><small className="meta">Administrator, set in the app’s settings</small></div></li>
            )}
            {data.people.map((p) => (
              <li key={p.email}>
                <div><b>{p.email}</b><small className="meta">Since {day(p.since)}</small></div>
                <button type="button" className="btn small" aria-label={`Remove ${p.email}`} onClick={() => remove(p.email)}>Remove</button>
              </li>
            ))}
          </ul>
          <p className="hint">
            They sign in with Google, using exactly this address. No invitation is sent, so give them the link yourself.
            Everyone shares one feed: what one person reads, saves or changes under Sources counts for all.
          </p>
        </section>
      )}
    </>
  );
}
