import { useState, type FormEvent } from 'react';
import { ask, send, useApi, useChange } from './api';
import { day, dollars, plural } from './text';
import { ClaudeSettings, LearnedList, Length, NumberBox, Renaming, Topics, type TuningData } from './Tuning';
import { WeightButtons, type Weight } from './WeightButtons';

type Channel = {
  id: string; kind: string; address: string; title: string; state: string; isMirror: boolean; isDigest: boolean; labels: string[];
  lastPost: string | null; failures: number; lastError: string | null;
  weight: Weight | null; received: number; kept: number; suggested: Weight | null; group: string; isUnusuallySilent: boolean;
};
type Person = { id: string; name: string; handle: string | null; isCovered: boolean; weight: Weight | null; channels: Channel[] };
type Suggestion = {
  id: string; handle: string; kind: string; address: string; title: string; evidence: string; isStrong: boolean;
  lastPost: string | null; isActive: boolean; isMirror: boolean; replaces?: string | null;
};
type OnX = { handles: string[]; monthlyLimit: number; perDay: number; spent: number; hasToken: boolean };
type Sources = { people: Person[]; others: Channel[]; suggestions: Suggestion[]; queued: number; nitter: boolean; x: OnX; covered: number; notCovered: number; canUndoArchive: boolean };
type Change = (work: () => Promise<unknown>) => Promise<void>;

export function SourcesPage() {
  const { data, error: loadError, reload } = useApi<Sources>('/api/sources');
  const tuning = useApi<TuningData>('/api/tuning');
  const { error, change } = useChange();
  const doing: Change = (work) => change(async () => { await work(); await Promise.all([reload(), tuning.reload()]); });
  return (
    <main className="front sourcespage">
      <h1>Sources</h1>
      {loadError && <p role="alert" className="notice warn">This page could not be loaded. {loadError}</p>}
      {error && <p role="alert" className="notice warn">{error}</p>}
      {data && (
        <>
          <Add reload={reload} />
          {data.queued > 0 && <p className="notice">{plural(data.queued, 'handle')} {data.queued === 1 ? 'is' : 'are'} waiting to be looked up.</p>}
          <Suggestions list={data.suggestions} change={doing} />
          <Health data={data} change={doing} />
          <People people={data.people} covered={data.covered} notCovered={data.notCovered} change={doing} />
          <Others channels={data.others} change={doing} />
          <ReadX x={data.x} change={doing} />
          <Nitter on={data.nitter} notCovered={data.notCovered} change={doing} />
          {tuning.data && (
            <>
              <Topics topics={tuning.data.topics} change={doing} />
              <Length key={tuning.data.perPerson} howMuch={tuning.data.howMuch} perPerson={tuning.data.perPerson} change={doing} />
              <LearnedList learned={tuning.data.learned} change={doing} />
              <ClaudeSettings key={`limit-${tuning.data.limit}`} limit={tuning.data.limit} steps={tuning.data.steps} change={doing} />
            </>
          )}
        </>
      )}
    </main>
  );
}

// ---- Adding

const kinds = [
  { label: 'Feed or site', kind: 'Feed', hint: 'A site or feed address, such as example.com. The feed of a site is found for you.' },
  { label: 'Site without a feed', kind: 'Site', hint: 'A page that lists articles. New links on it become items, once a day.' },
  { label: 'Bluesky', kind: 'Bluesky', hint: 'A handle such as name.bsky.social, or a link to the profile.' },
  { label: 'Mastodon', kind: 'Mastodon', hint: 'An address such as @name@mastodon.social, or a link to the profile.' },
  { label: 'X handles', kind: 'X', hint: 'One or many. Each person is looked for on other networks and sites, and you decide. To read someone on X itself, use “Read on X” below.' },
] as const;

type Found = { address: string; title: string; isFollowed: boolean; latest: { title: string; published: string | null }[] };

function Add({ reload }: { reload: () => Promise<void> }) {
  const [kind, setKind] = useState<(typeof kinds)[number]>(kinds[0]);
  const [typed, setTyped] = useState('');
  const [site, setSite] = useState('');
  const [found, setFound] = useState<Found[]>();
  const [added, setAdded] = useState<string[]>([]);
  const [message, setMessage] = useState<string>();
  const [isBusy, setBusy] = useState(false);
  const { error, change } = useChange('');
  const isOne = kind.kind === 'X' && /^\S+$/.test(typed.trim());

  const reset = () => { setFound(undefined); setAdded([]); setMessage(undefined); };
  const look = (e: FormEvent) => {
    e.preventDefault();
    if (!typed.trim() || isBusy) return;
    reset();
    setBusy(true);
    void change(async () => {
      if (kind.kind !== 'X') {
        setFound((await ask<{ feeds: Found[] }>('/api/sources/preview', { kind: kind.kind, address: typed })).feeds);
        return;
      }
      const answer = await ask<{ added: number; queued: number; found: number }>('/api/sources/people', isOne && site.trim() ? { text: typed, site } : { text: typed });
      setMessage(answer.added === 0 ? 'Nobody new was found in the list.'
        : answer.queued > 0 ? `${answer.added} people were added. They are looked up in the next collections.`
        : `Added, with ${plural(answer.found, 'suggestion')}.${answer.found === 0 ? ' Nothing was found elsewhere. You can give their site.' : ''}`);
      await reload();
    }).finally(() => setBusy(false));
  };
  const add = (f: Found) => change(async () => {
    await send('POST', '/api/sources/channels', { kind: kind.kind, address: f.address, title: f.title });
    setAdded((a) => [...a, f.address]);
    await reload();
  });

  return (
    <section aria-label="Add a source" className="panel">
      <div role="tablist" className="tabs">
        {kinds.map((k) => (
          <button key={k.kind} type="button" role="tab" aria-selected={k === kind} className={`btn${k === kind ? ' on' : ''}`} onClick={() => { setKind(k); reset(); }}>{k.label}</button>
        ))}
      </div>
      <form onSubmit={look} className="addform">
        {kind.kind === 'X'
          ? <label>X handles<textarea rows={3} value={typed} onChange={(e) => setTyped(e.target.value)} /></label>
          : <label>{kind.label}<input value={typed} onChange={(e) => setTyped(e.target.value)} autoComplete="off" /></label>}
        {isOne && <label>Their site, if you know it<input value={site} onChange={(e) => setSite(e.target.value)} autoComplete="off" /></label>}
        <button type="submit" className="btn primary" disabled={isBusy}>Look</button>
      </form>
      <p className="hint">{kind.hint}</p>
      {error && <p role="alert" className="notice warn">{error}</p>}
      {message && <p className="notice">{message}</p>}
      {found?.length === 0 && <p className="notice">No feed was found. Try “Site without a feed” for a page that lists articles.</p>}
      {found?.map((f) => (
        <div key={f.address} className="found">
          <div className="head">
            <b>{f.title}</b>
            {f.isFollowed ? <span className="chip quiet">Already followed</span>
              : added.includes(f.address) ? <span className="chip">Added</span>
              : <button type="button" className="btn small" aria-label={`Add ${f.title}`} onClick={() => add(f)}>Add</button>}
          </div>
          <small className="meta">{f.address}</small>
          <ul>{f.latest.map((e, i) => <li key={i}>{e.title}{e.published && <small className="meta"> {day(e.published)}</small>}</li>)}</ul>
        </div>
      ))}
    </section>
  );
}

// ---- Suggestions

function Suggestions({ list, change }: { list: Suggestion[]; change: Change }) {
  if (list.length === 0) return null;
  const decide = (s: Suggestion, action: string) => change(() => send('POST', `/api/sources/suggestions/${s.id}/${action}`));
  return (
    <section aria-label="Suggestions" className="panel">
      <h2>Suggestions <span className="meta">{list.length}</span></h2>
      <ul className="rows">
        {list.map((s) => (
          <li key={s.id}>
            <div>
              {s.handle && <span className="meta">@{s.handle} </span>}
              <a href={s.address} target="_blank" rel="noreferrer">{s.title}</a>
              <span className="chips">
                <span className={`chip${s.isStrong ? '' : ' quiet'}`}>{s.isStrong ? 'Strong evidence' : 'Weak evidence'}</span>
                {s.isMirror && <span className="chip warn">Unofficial mirror</span>}
                {!s.isActive && <span className="chip quiet">Dormant</span>}
              </span>
              <p className="hint">{s.evidence}{s.lastPost && ` Last post ${day(s.lastPost)}.`}</p>
            </div>
            <div className="buttons">
              <button type="button" className="btn small" aria-label={`Confirm ${s.title}`} onClick={() => decide(s, 'confirm')}>{s.replaces ? 'Use this address' : 'It’s them'}</button>
              <button type="button" className="btn small" aria-label={`Reject ${s.title}`} onClick={() => decide(s, 'reject')}>{s.replaces ? 'Not this one' : 'Someone else'}</button>
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}

// ---- Health

const groups = [
  ['Recent', 'posted in the last 30 days'], ['ThisYear', 'posted in the last year'], ['Quiet', 'quiet for one to three years'],
  ['Silent', 'silent for over three years'], ['Unreadable', 'can’t be read'], ['Broken', 'broken'], ['Unknown', 'not known yet'],
] as const;

function Health({ data, change }: { data: Sources; change: Change }) {
  const channels = [...data.people.flatMap((p) => p.channels), ...data.others].filter((c) => c.state === 'Active');
  const of = (group: string) => channels.filter((c) => c.group === group).length;
  // Read on X are taken off their list instead.
  const dead = channels.filter((c) => c.kind !== 'X' && ['Silent', 'Broken'].includes(c.group)).length;
  if (channels.length === 0 && !data.canUndoArchive) return null;
  return (
    <section aria-label="Health" className="panel">
      <h2>Health <span className="meta">{plural(channels.length, 'source')}</span></h2>
      <ul className="health">{groups.filter(([g]) => of(g) > 0).map(([g, label]) => <li key={g}><b>{of(g)}</b> {label}</li>)}</ul>
      <div className="buttons">
        {dead > 0 && <button type="button" className="btn" onClick={() => change(() => ask('/api/sources/archive-dead', {}))}>Archive the {dead} silent and broken sources</button>}
        {data.canUndoArchive && <button type="button" className="btn" onClick={() => change(() => ask('/api/sources/archive-dead/undo', {}))}>Undo archiving</button>}
      </div>
    </section>
  );
}

// ---- What is followed

function People({ people, covered, notCovered, change }: { people: Person[]; covered: number; notCovered: number; change: Change }) {
  const [onlyMissing, setOnlyMissing] = useState(false);
  if (people.length === 0) return null;
  return (
    <section aria-label="People" className="panel">
      <div className="head">
        <h2>People <span className="meta">{covered} covered, {notCovered} not covered</span></h2>
        <button type="button" className={`btn small${onlyMissing ? ' on' : ''}`} aria-pressed={onlyMissing} onClick={() => setOnlyMissing(!onlyMissing)}>Only not covered</button>
      </div>
      <ul className="rows">
        {people.filter((p) => !onlyMissing || !p.isCovered).map((p) => (
          <li key={p.id}>
            <div>
              <b>{p.name}</b>
              {!p.isCovered && <span className="chips"><span className="chip warn">Not covered</span></span>}
              {p.channels.map((c) => <ChannelRow key={c.id} channel={c} change={change} />)}
            </div>
            <div className="buttons">
              <WeightButtons name={p.name} weight={p.weight} onChange={(weight) => change(() => send('PUT', `/api/sources/people/${p.id}/weight`, { weight }))} />
              {!p.isCovered && <button type="button" className="btn small" aria-label={`Look for ${p.name}`} onClick={() => change(() => ask(`/api/sources/people/${p.id}/resolve`, {}))}>Look again</button>}
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}

function Others({ channels, change }: { channels: Channel[]; change: Change }) {
  if (channels.length === 0) return null;
  return (
    <section aria-label="Other sources" className="panel">
      <h2>Other sources <span className="meta">{channels.length}</span></h2>
      <ul className="rows">{channels.map((c) => <li key={c.id}><ChannelRow channel={c} change={change} /></li>)}</ul>
    </section>
  );
}

function ChannelRow({ channel: c, change }: { channel: Channel; change: Change }) {
  const [name, setName] = useState<string>();
  const weigh = (weight: Weight | null) => change(() => send('PUT', `/api/sources/channels/${c.id}/weight`, { weight }));
  return (
    <div className="channel">
      {name === undefined
        ? <a href={c.address} target="_blank" rel="noreferrer">{c.title}</a>
        : <Renaming label="New name" value={name} onDone={(title) => { setName(undefined); void change(() => send('PUT', `/api/sources/channels/${c.id}`, { title })); }} />}
      <span className="meta">{c.kind === 'Site' ? 'Site' : c.kind}{c.lastPost && ` · ${day(c.lastPost)}`}{c.received > 0 && ` · ${c.kept} of ${c.received} kept`}</span>
      <span className="chips">
        {c.isMirror && <span className="chip warn">Unofficial mirror</span>}
        {c.state === 'Dormant' && <span className="chip quiet">Dormant</span>}
        {c.state === 'Archived' && <span className="chip quiet">Archived</span>}
        {c.isUnusuallySilent && <span className="chip warn">Unusually silent</span>}
        {c.failures > 0 && <span className="chip warn">{c.lastError}</span>}
      </span>
      {c.kind !== 'X' && <span className="buttons">
        {c.suggested && c.suggested !== c.weight && (
          <button type="button" className="btn small" aria-label={`${c.suggested} ${c.title} as suggested`} onClick={() => weigh(c.suggested)}>Suggested: {c.suggested}</button>
        )}
        <WeightButtons name={c.title} weight={c.weight} onChange={weigh} />
        {c.state === 'Archived' && <button type="button" className="btn small" aria-label={`Restore ${c.title}`} onClick={() => change(() => send('POST', `/api/sources/channels/${c.id}/restore`))}>Restore</button>}
        {c.kind === 'Feed' && (
          <label className="check"><input type="checkbox" checked={c.isDigest} aria-label={`${c.title} is a digest`}
            onChange={() => change(() => send('PUT', `/api/sources/channels/${c.id}`, { isDigest: !c.isDigest }))} />Digest</label>
        )}
        <button type="button" className="btn small" aria-label={`Rename ${c.title}`} onClick={() => setName(c.title)}>Rename</button>
        <button type="button" className="btn small" aria-label={`Remove ${c.title}`} onClick={() => change(() => send('DELETE', `/api/sources/channels/${c.id}`))}>Remove</button>
      </span>}
    </div>
  );
}

// ---- X

function ReadX({ x, change }: { x: OnX; change: Change }) {
  const [typed, setTyped] = useState(x.handles.map((h) => '@' + h).join('\n'));
  const [ignored, setIgnored] = useState<string[]>([]);
  const save = (e: FormEvent) => {
    e.preventDefault();
    void change(async () => setIgnored((await ask<{ ignored: string[] }>('/api/sources/x', { text: typed })).ignored));
  };
  return (
    <section aria-label="Read on X" className="panel">
      <h2>Read on X <span className="meta">{x.handles.length}</span></h2>
      {!x.hasToken && <p className="notice warn">Nothing is read from X, because X:BearerToken is not set.</p>}
      {x.handles.length > 0 && x.spent + 0.025 > x.monthlyLimit && <p className="notice warn">This month’s limit is reached. Reading goes on next month, or when you raise it.</p>}
      <form onSubmit={save} className="addform">
        <label>Handles<textarea rows={8} value={typed} onChange={(e) => setTyped(e.target.value)} /></label>
        <button type="submit" className="btn primary">Save</button>
      </form>
      {ignored.length > 0 && <p role="alert" className="notice warn">Not handles, so left out: {ignored.join(', ')}</p>}
      <NumberBox key={`limit-${x.monthlyLimit}`} label="Monthly limit in dollars" value={x.monthlyLimit} onDone={(value) => change(() => send('PUT', '/api/sources/x/limit', { value }))} />
      <NumberBox key={`day-${x.perDay}`} label="At most this many posts of one person a day (5 or more)" value={x.perDay} onDone={(value) => change(() => send('PUT', '/api/sources/x/per-day', { value }))} />
      <p className="hint">About {dollars(x.spent)} spent this month. X charges half a cent for every post and, once, a cent for every new person. Replies and reposts are not read.</p>
    </section>
  );
}

// ---- Nitter

function Nitter({ on, notCovered, change }: { on: boolean; notCovered: number; change: Change }) {
  return (
    <section aria-label="Nitter" className="panel">
      <label className="check">
        <input type="checkbox" checked={on} onChange={() => change(() => send('PUT', '/api/sources/nitter', { on: !on }))} />
        <b>Read X through Nitter for people who are not covered ({notCovered} people)</b>
      </label>
      <p className="hint">
        Nitter shows posts from X without an account. Its public instances are run by volunteers, often stop working, and are outside X’s terms.
        Each person is read at most twice a day, one request a second. Nothing else depends on it.
      </p>
    </section>
  );
}
