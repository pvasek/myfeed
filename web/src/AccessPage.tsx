import { useState, type FormEvent } from 'react';
import { ask, send, useApi, useChange } from './api';
import { Loading } from './Loading';
import { day } from './text';
import type { Me } from './types';

type AccessData = { administrator: string; people: { email: string; since: string }[] };

export function AccessPage({ me, error }: { me?: Me; error?: string }) {
  return (
    <main className="front sourcespage">
      <h1>Who has access</h1>
      {!me && (error ? <p role="alert" className="notice warn">This page could not be loaded. {error}</p> : <Loading />)}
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
      {!data && !loadError && <Loading />}
      {data && (
        <section aria-label="Access" className="panel">
          <form onSubmit={approve} noValidate className="addform">
            <label>Google account<input type="email" inputMode="email" placeholder="name@example.com" value={typed} onChange={(e) => setTyped(e.target.value)} autoComplete="off" /></label>
            <button type="submit" className="btn primary">Give access</button>
          </form>
          {error && <p role="alert" className="notice warn">{error}</p>}
          <ul aria-label="People with access" className="rows">
            <li><div><b>{data.administrator}</b><small className="meta">Administrator, set when the app is installed</small></div></li>
            {data.people.map((p) => (
              <li key={p.email}>
                <div><b>{p.email}</b><small className="meta">Since {day(p.since)}</small></div>
                <button type="button" className="btn small" aria-label={`Remove ${p.email}`} onClick={() => remove(p.email)}>Remove</button>
              </li>
            ))}
          </ul>
          <p className="hint">
            They sign in with Google, using exactly this address. No invitation is sent, so give them the link yourself. The first time, they are led through the setup.
            Everyone has a feed of their own, with their own sources and keys. You don’t see theirs. When you remove someone, their keys are deleted and their feed is kept in case they come back.
          </p>
        </section>
      )}
    </>
  );
}
