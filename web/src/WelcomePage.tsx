import type { ReactNode } from 'react';
import { send, useApi, useChange } from './api';
import { Loading } from './Loading';
import { BuildNow } from './BuildNow';
import { Link } from './router';
import { ClaudeKey, XKey, XLimits } from './SettingsPage';
import { AddSource, removeRow, rowsOf, type Row, type Sources } from './SourcesPage';
import { plural } from './text';
import { hourName, NumberBox, Topics, type TuningData } from './Tuning';
import type { Keys } from './types';

const steps = [
  { path: '/welcome', name: 'Claude', title: 'Connect Claude' },
  { path: '/welcome/sources', name: 'Sources', title: 'Choose your sources' },
  { path: '/welcome/topics', name: 'Topics', title: 'Say what matters to you' },
  { path: '/welcome/x', name: 'X', title: 'Read people on X' },
  { path: '/welcome/ready', name: 'Ready', title: 'Ready' },
] as const;
const ShownSources = 8;

/** Leads a new person to their first edition. Everything here can also be changed later. */
export function WelcomePage({ path, finish, onBuilt }: { path: string; finish: () => Promise<void>; onBuilt: () => void }) {
  const at = Math.max(0, steps.findIndex((s) => s.path === path));
  const { name, title } = steps[at]!;
  const keys = useApi<Keys>('/api/keys');
  const sources = useApi<Sources>('/api/sources');
  const tuning = useApi<TuningData>('/api/tuning');
  const { error, change } = useChange();
  const loadError = keys.error ?? sources.error ?? tuning.error;
  const doing = (work: () => Promise<unknown>) => change(async () => { await work(); await Promise.all([keys.reload(), sources.reload(), tuning.reload()]); });

  const part = () => {
    if (!keys.data || !sources.data || !tuning.data) return undefined;
    const rows = rowsOf(sources.data);
    const onX = rows.filter((r) => r.types.includes('X')).length;
    const { topics, limit } = tuning.data;
    const reload = async () => { await Promise.all([keys.reload(), sources.reload()]); };
    const parts: Record<(typeof steps)[number]['name'], { isDone: boolean; content: ReactNode }> = {
      Claude: {
        isDone: !!keys.data.claude,
        content: (
          <>
            <p className="lead">My feed collects what you follow. Claude reads all of it, leaves out the noise, puts the same news together and writes the summaries. It does that with your own key, so you pay only for your feed.</p>
            <ClaudeKey saved={keys.data.claude} reload={reload}>
              <NumberBox key={limit} label="Monthly limit in dollars" value={limit} onDone={(value) => doing(() => send('PUT', '/api/tuning/limit', { value }))} />
            </ClaudeKey>
          </>
        ),
      },
      Sources: {
        isDone: rows.length > 0,
        content: (
          <>
            <p className="lead">Start with a few sites, newsletters or people you already read. An export from another reader brings everything at once.</p>
            <AddSource reload={sources.reload} />
            <Chosen rows={rows} remove={(r) => doing(() => removeRow(r))} />
          </>
        ),
      },
      Topics: {
        isDone: topics.length > 0,
        content: (
          <>
            <p className="lead">Name a few topics. Boost those you never want to miss, and mute those you don’t want to see. Later, your feed also learns from what you open and save.</p>
            <Topics topics={topics} change={doing} />
          </>
        ),
      },
      X: {
        isDone: !!keys.data.x,
        content: (
          <>
            <p className="lead">This is optional. X charges for reading posts, so it needs your own token. Many people also write on Bluesky, Mastodon or their own site, which is free, and these places are found for you.</p>
            <XKey saved={keys.data.x} reload={reload}>{keys.data.x && <XLimits />}</XKey>
            {keys.data.x && <AddSource reload={sources.reload} />}
          </>
        ),
      },
      Ready: {
        isDone: true,
        content: (
          <>
            <ul aria-label="What is set" className="panel rows">
              <Set name="Claude" value={keys.data.claude ? `Key saved, at most $${limit} a month` : 'No key yet, so nothing is sorted or summarized'} missing={keys.data.claude ? undefined : 'Add a key'} href={steps[0].path} />
              <Set name="Sources" value={rows.length > 0 ? plural(rows.length, 'source') : 'None yet, so there is nothing to read'} missing={rows.length > 0 ? undefined : 'Add sources'} href={steps[1].path} />
              <Set name="Topics" value={topics.length > 0 ? plural(topics.length, 'topic') : 'None, so everything counts the same'} href={steps[2].path} />
              <Set name="X" value={!keys.data.x ? 'Not used' : `Token saved, ${onX === 0 ? 'but nobody is followed yet' : `${onX} followed`}`} href={steps[3].path} />
            </ul>
            <p className="lead">Your sources are read every two hours, and your first edition comes after the next time. From then on there is a new one every day from {hourName(tuning.data.editionHour)}. You can change that time in Settings.</p>
            {rows.length > 0 && <BuildNow onBuilt={onBuilt} />}
          </>
        ),
      },
    };
    return parts[name];
  };
  const shown = part();

  return (
    <main className="front sourcespage welcome">
      <ol aria-label="Setup" className="steps">
        {steps.map((s, i) => <li key={s.path}><Link href={s.path} aria-current={i === at ? 'step' : undefined}><span>{i + 1}</span>{s.name}</Link></li>)}
      </ol>
      <h1>{title}</h1>
      {loadError && <p role="alert" className="notice warn">This page could not be loaded. {loadError}</p>}
      {error && <p role="alert" className="notice warn">{error}</p>}
      {!shown && !loadError && <Loading />}
      {shown?.content}
      {(shown || loadError) && (
        <div className="stepbuttons">
          {at > 0 && <Link href={steps[at - 1]!.path} className="btn big">Back</Link>}
          {at < steps.length - 1
            ? <Link href={steps[at + 1]!.path} className={`btn big${shown?.isDone ? ' primary' : ''}`}>{shown?.isDone ? 'Continue' : 'Skip for now'}</Link>
            : <button type="button" className="btn big primary" onClick={() => change(finish)}>Open your feed</button>}
          {at < steps.length - 1 && <button type="button" className="later" onClick={() => change(finish)}>Set up later</button>}
        </div>
      )}
    </main>
  );
}

function Chosen({ rows, remove }: { rows: Row[]; remove: (row: Row) => void }) {
  if (rows.length === 0) return null;
  const shown = rows.slice(0, ShownSources);
  return (
    <section aria-label="Your sources" className="panel">
      <h2>Your sources <span className="meta">{rows.length}</span></h2>
      <ul className="rows">
        {shown.map((r) => (
          <li key={r.id}>
            <div><b>{r.title}</b></div>
            <button type="button" className="btn small" aria-label={`Remove ${r.title}`} onClick={() => remove(r)}>Remove</button>
          </li>
        ))}
      </ul>
      {rows.length > shown.length && <p className="hint">and {rows.length - shown.length} more, all under Sources</p>}
    </section>
  );
}

function Set({ name, value, missing, href }: { name: string; value: string; missing?: string; href: string }) {
  return <li><div><b>{name}</b> <span className="hint">{value}</span></div>{missing && <Link href={href} className="btn small">{missing}</Link>}</li>;
}
