import { useState, type FormEvent, type ReactNode } from 'react';
import { ask, send, useApi, useChange } from './api';
import { Loading } from './Loading';
import { Link } from './router';
import { dollars, plural } from './text';
import { DailyEdition, LearnedList, Length, Models, NumberBox, Topics, type TuningData } from './Tuning';
import type { Keys } from './types';

export function SettingsPage({ onBuilt }: { onBuilt: () => void }) {
  const keys = useApi<Keys>('/api/keys');
  const tuning = useApi<TuningData>('/api/tuning');
  const { error, change } = useChange();
  const doing = (work: () => Promise<unknown>) => change(async () => { await work(); await tuning.reload(); });
  const loadError = keys.error ?? tuning.error;
  const t = tuning.data;
  return (
    <main className="front sourcespage">
      <h1>Settings</h1>
      {loadError && <p role="alert" className="notice warn">This page could not be loaded. {loadError}</p>}
      {(!keys.data || !t) && !loadError && <Loading />}
      {error && <p role="alert" className="notice warn">{error}</p>}
      {keys.data && (
        <>
          <ClaudeKey saved={keys.data.claude} reload={keys.reload}>
            {t && (
              <>
                <NumberBox key={t.limit} label="Monthly limit in dollars" value={t.limit} onDone={(value) => doing(() => send('PUT', '/api/tuning/limit', { value }))} />
                <Models steps={t.steps} change={doing} />
              </>
            )}
          </ClaudeKey>
          <XKey saved={keys.data.x} reload={keys.reload}><XLimits /></XKey>
        </>
      )}
      {t && (
        <>
          <Topics topics={t.topics} change={doing} />
          <DailyEdition hour={t.editionHour} change={doing} onBuilt={onBuilt} />
          <Length key={t.perPerson} howMuch={t.howMuch} perPerson={t.perPerson} change={doing} />
          <LearnedList learned={t.learned} change={doing} />
        </>
      )}
      <p className="hint">These settings and keys are only yours. The app shows them to nobody else, and of a saved key only the last four characters, even to you. <Link href="/welcome"><u>Go through the setup again</u></Link></p>
    </main>
  );
}

type Saved = { saved: { ending: string } | null; reload: () => Promise<void> };

export function ClaudeKey({ saved, reload, children }: Saved & { children?: ReactNode }) {
  return (
    <KeyPanel title="Claude" name="Claude key" label="Claude API key" url="/api/keys/claude" saved={saved} reload={reload} none="No key yet, so nothing is sorted, grouped or summarized."
      hint={<>Create a key in the <a href="https://platform.claude.com/settings/keys" target="_blank" rel="noreferrer"><u>Claude Console</u></a>. Your account there also needs credit. When this month’s limit is reached, your feed goes on without Claude until the next month.</>}>
      {children}
    </KeyPanel>
  );
}

export function XKey({ saved, reload, children }: Saved & { children?: ReactNode }) {
  return (
    <KeyPanel title="X" name="X token" label="X bearer token" url="/api/keys/x" saved={saved} reload={reload} none="No token yet, so nobody is read on X. Everything else works without it."
      hint={<>Create an app in the <a href="https://console.x.com" target="_blank" rel="noreferrer"><u>X developer console</u></a> and copy its bearer token. Whom to read is set under <Link href="/sources"><u>Sources</u></Link>.</>}>
      {children}
    </KeyPanel>
  );
}

type OnX = { people: number; monthlyLimit: number; perDay: number; spent: number; isLimitReached: boolean; hasToken: boolean; nitter: boolean };

/** What reading X may cost. */
export function XLimits() {
  const { data: x, error: loadError, reload } = useApi<OnX>('/api/sources/x');
  const { error, change } = useChange();
  if (!x) return loadError ? <p role="alert" className="notice warn">The limits could not be loaded. {loadError}</p> : null;
  const put = (what: string, body: object) => change(async () => { await send('PUT', `/api/sources/${what}`, body); await reload(); });
  return (
    <>
      {x.people > 0 && x.isLimitReached && <p className="notice warn">This month’s limit is reached. Reading goes on next month, or when you raise it.</p>}
      {error && <p role="alert" className="notice warn">{error}</p>}
      <NumberBox key={`limit-${x.monthlyLimit}`} label="Monthly limit for X in dollars" value={x.monthlyLimit} onDone={(value) => put('x/limit', { value })} />
      <NumberBox key={`day-${x.perDay}`} label="At most this many posts of one person a day (5 or more)" value={x.perDay} onDone={(value) => put('x/per-day', { value })} />
      <p className="hint">{plural(x.people, 'person').replace('persons', 'people')} read on X, and about {dollars(x.spent)} spent this month. X charges half a cent for every post and, once, a cent for every new person. Replies and reposts are not read.</p>
      <label className="check"><input type="checkbox" checked={x.nitter} onChange={() => put('nitter', { on: !x.nitter })} />Read people through Nitter who can’t be read anywhere else</label>
      <p className="hint">Nitter shows posts from X without an account. Its public instances are run by volunteers, often stop working, and are outside X’s terms. Each person is read at most twice a day.</p>
    </>
  );
}

type Panel = Saved & { title: string; name: string; label: string; url: string; none: string; hint: ReactNode; children?: ReactNode };

function KeyPanel({ title, name, label, url, saved, none, hint, reload, children }: Panel) {
  const { error, change } = useChange('');
  const [typed, setTyped] = useState('');
  const [isBusy, setBusy] = useState(false);
  const save = (e: FormEvent) => {
    e.preventDefault();
    if (!typed.trim() || isBusy) return;
    setBusy(true);
    void change(async () => {
      await ask(url, { key: typed });
      setTyped('');
      await reload();
    }).finally(() => setBusy(false));
  };
  const remove = () => change(async () => { await send('DELETE', url); await reload(); });
  return (
    <section aria-label={title} className="panel">
      <div className="head">
        <h2>{title}</h2>
        {saved && <button type="button" className="btn small" aria-label={`Remove the ${name}`} onClick={remove}>Remove key</button>}
      </div>
      <p>{saved ? <>Saved. It ends in {saved.ending}.</> : none}</p>
      <form onSubmit={save} className="addform">
        <label>{label}<input type="password" value={typed} onChange={(e) => setTyped(e.target.value)} placeholder={saved ? 'A new one replaces it' : undefined} autoComplete="off" spellCheck={false} /></label>
        <button type="submit" className="btn primary" disabled={isBusy}>Save</button>
      </form>
      {error && <p role="alert" className="notice warn">{error}</p>}
      <p className="hint">{hint}</p>
      {children}
    </section>
  );
}
