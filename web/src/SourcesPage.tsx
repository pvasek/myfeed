import { useState, type ChangeEvent, type FormEvent, type KeyboardEvent } from 'react';
import { ask, send, useApi, useChange } from './api';
import { Loading } from './Loading';
import { Link } from './router';
import { day, plural } from './text';
import { Renaming } from './Tuning';
import { WeightButtons, type Weight } from './WeightButtons';

export type Channel = {
  id: string; kind: string; address: string; title: string; state: string; isMirror: boolean; isDigest: boolean; labels: string[];
  lastPost: string | null; failures: number; lastError: string | null;
  weight: Weight | null; received: number; kept: number; suggested: Weight | null; group: string; isUnusuallySilent: boolean;
};
type Person = { id: string; name: string; handle: string | null; weight: Weight | null; channels: Channel[] };
type Suggestion = {
  id: string; handle: string; kind: string; address: string; title: string; evidence: string; isStrong: boolean;
  lastPost: string | null; isMirror: boolean; replaces?: string | null;
};
export type Sources = { people: Person[]; others: Channel[]; suggestions: Suggestion[]; queued: number; x: { hasToken: boolean; isLimitReached: boolean }; canUndo: 'Archived' | 'Removed' | null };
type Change = (work: () => Promise<unknown>) => Promise<void>;

/** One line of the list: a person with all the places where they are read, or a source that is nobody's. */
export type Row = { id: string; title: string; href: string; places: Channel[]; types: string[]; weight: Weight | null; person?: Person };

const typeOrder = ['X', 'Feed', 'Site', 'Bluesky', 'Mastodon'];
const typesOf = (places: Channel[]) => typeOrder.filter((t) => places.some((c) => c.kind === t && c.state === 'Active'));

export const rowsOf = (data: Sources): Row[] => [
  ...data.people.map((p) => ({
    id: p.id, title: p.handle ? '@' + p.handle : p.name, href: p.handle ? `https://x.com/${p.handle}` : p.channels[0]?.address ?? '', places: p.channels, types: typesOf(p.channels), weight: p.weight, person: p,
  })),
  ...data.others.map((c) => ({ id: c.id, title: c.title, href: c.address, places: [c], types: typesOf([c]), weight: c.weight })),
].sort((a, b) => a.title.replace('@', '').localeCompare(b.title.replace('@', ''), 'en', { sensitivity: 'base' }));

export const removeRow = (row: Row) => send('DELETE', row.person ? `/api/sources/people/${row.id}` : `/api/sources/channels/${row.id}`);

export function SourcesPage() {
  const { data, error: loadError, reload } = useApi<Sources>('/api/sources');
  const { error, change } = useChange();
  const doing: Change = (work) => change(async () => { await work(); await reload(); });
  return (
    <main className="front sourcespage">
      <h1>Sources</h1>
      {loadError && <p role="alert" className="notice warn">This page could not be loaded. {loadError}</p>}
      {!data && !loadError && <Loading />}
      {error && <p role="alert" className="notice warn">{error}</p>}
      {data && (
        <>
          <AddSource reload={reload} />
          <Suggestions list={data.suggestions} change={doing} />
          <List data={data} change={doing} />
        </>
      )}
    </main>
  );
}

// ---- Adding

type Found = { address: string; title: string; isFollowed: boolean; latest: { title: string; published: string | null }[] };
type Answer = { kind: string; found: Found[]; handles: string[]; ignored: string[]; also: { kind: string; address: string; title: string }[]; toDecide: number };

/** One box for everything. The server finds out what was typed. */
export function AddSource({ reload }: { reload: () => Promise<void> }) {
  const [typed, setTyped] = useState('');
  const [answer, setAnswer] = useState<Answer>();
  const [chosen, setChosen] = useState<string[]>([]);
  const [isBusy, setBusy] = useState(false);
  const { error, change } = useChange('');

  const add = (e: FormEvent) => {
    e.preventDefault();
    if (!typed.trim() || isBusy) return;
    setAnswer(undefined);
    setChosen([]);
    setBusy(true);
    void change(async () => {
      setAnswer(await ask<Answer>('/api/sources/add', { text: typed }));
      setTyped('');
      await reload();
    }).finally(() => setBusy(false));
  };
  // A list that is pasted has many lines, so the box can hold them. Enter still adds.
  const key = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); e.currentTarget.form?.requestSubmit(); }
  };
  const choose = (kind: string, f: Found) => change(async () => {
    await send('POST', '/api/sources/channels', { kind, address: f.address, title: f.title });
    setChosen((c) => [...c, f.address]);
    await reload();
  });

  return (
    <section aria-label="Add a source" className="panel">
      <form onSubmit={add} className="addform">
        <label>Add a source<textarea rows={1} value={typed} onChange={(e) => setTyped(e.target.value)} onKeyDown={key} placeholder="example.com or @name" autoComplete="off" autoCapitalize="off" spellCheck={false} /></label>
        <button type="submit" className="btn primary" disabled={isBusy}>{isBusy ? 'Looking…' : 'Add'}</button>
      </form>
      <p className="hint">A site, a feed or an X handle. For someone on X, their own site, Bluesky and Mastodon are looked for as well.</p>
      {error && <p role="alert" className="notice warn">{error}</p>}
      {answer && <div role="status">{answer.kind === 'X' ? <People answer={answer} /> : <FoundList answer={answer} chosen={chosen} choose={choose} />}</div>}
      <Import reload={reload} />
    </section>
  );
}

function People({ answer: { handles, ignored, also, toDecide } }: { answer: Answer }) {
  return (
    <div className="notice">
      {handles.length === 0 && <p>You already follow {ignored.length > 0 ? 'the others' : 'them'}.</p>}
      {handles.length === 1 && (
        <>
          <p><b>@{handles[0]}</b> was added.{also.length === 0 && toDecide === 0 && ' They were found nowhere else.'}</p>
          {also.length > 0 && <p>Also found and added: {also.map((a, i) => <span key={a.address}>{i > 0 && ', '}<a href={a.address} target="_blank" rel="noreferrer"><u>{a.title}</u></a> ({a.kind})</span>)}.</p>}
          {toDecide > 0 && <p>{toDecide === 1 ? 'One more place' : `${toDecide} more places`} may be theirs. Please decide below.</p>}
        </>
      )}
      {handles.length > 1 && <p>{handles.length} people were added. Their other places are looked for in the next collections.</p>}
      {ignored.length > 0 && <p>Left out, because they are no X handles: {ignored.join(', ')}</p>}
    </div>
  );
}

function FoundList({ answer: { kind, found }, chosen, choose }: { answer: Answer; chosen: string[]; choose: (kind: string, f: Found) => void }) {
  return (
    <div className="foundlist">
      {found.length > 1 && <p>This site has several feeds. Choose what you want to follow.</p>}
      {found.map((f) => (
        <div key={f.address} className="found">
          <div className="head">
            <span><b>{f.title}</b> <span className="chip quiet">{kind}</span></span>
            {f.isFollowed ? <span className="chip quiet">Already followed</span>
              : found.length === 1 || chosen.includes(f.address) ? <span className="chip">Added</span>
              : <button type="button" className="btn small" aria-label={`Add ${f.title}`} onClick={() => choose(kind, f)}>Add</button>}
          </div>
          <small className="meta">{f.address}</small>
          <ul>{f.latest.slice(0, 5).map((e, i) => <li key={i}>{e.title}{e.published && <small className="meta"> {day(e.published)}</small>}</li>)}</ul>
        </div>
      ))}
    </div>
  );
}


/** Brings the feeds that another reader exported. */
function Import({ reload }: { reload: () => Promise<void> }) {
  const [message, setMessage] = useState<string>();
  const { error, change } = useChange('');
  const read = (e: ChangeEvent<HTMLInputElement>) => {
    const input = e.target;
    const file = input.files?.[0];
    if (!file) return;
    setMessage(undefined);
    void change(async () => {
      const { added } = await ask<{ added: number }>('/api/sources/import', { text: await file.text() });
      setMessage(added === 0 ? 'Nothing new was in the file.' : `${plural(added, 'source')} ${added === 1 ? 'was' : 'were'} added.`);
      await reload();
    }).finally(() => { input.value = ''; });
  };
  return (
    <>
      <label className="import"><input type="file" accept=".opml,.xml" onChange={read} /><span>Import from another reader</span> (an OPML file)</label>
      {error && <p role="alert" className="notice warn">{error}</p>}
      {message && <p className="notice">{message}</p>}
    </>
  );
}

// ---- What only the reader can decide

function Suggestions({ list, change }: { list: Suggestion[]; change: Change }) {
  if (list.length === 0) return null;
  const decide = (s: Suggestion, action: string) => change(() => send('POST', `/api/sources/suggestions/${s.id}/${action}`));
  return (
    <section aria-label="For you to decide" className="panel">
      <h2>For you to decide <span className="meta">{list.length}</span></h2>
      <ul className="rows">
        {list.map((s) => (
          <li key={s.id}>
            <div>
              <span>{s.handle && <>Is this @{s.handle}? </>}<a href={s.address} target="_blank" rel="noreferrer"><u>{s.title}</u></a></span>
              <p className="hint">{s.evidence}{s.lastPost && ` Last post ${day(s.lastPost)}.`}</p>
            </div>
            <div className="buttons">
              <button type="button" className="btn small" aria-label={`Confirm ${s.title}`} onClick={() => decide(s, 'confirm')}>{s.replaces ? 'Use this address' : 'Yes, add it'}</button>
              <button type="button" className="btn small" aria-label={`Reject ${s.title}`} onClick={() => decide(s, 'reject')}>{s.replaces ? 'Not this one' : 'No'}</button>
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}

// ---- The list

const filters: { name: string; has: (row: Row) => boolean; isAlways?: boolean }[] = [
  { name: 'All', has: (r) => r.types.length > 0, isAlways: true },
  { name: 'Feeds', has: (r) => r.types.includes('Feed'), isAlways: true },
  { name: 'Sites', has: (r) => r.types.includes('Site'), isAlways: true },
  { name: 'X', has: (r) => r.types.includes('X'), isAlways: true },
  { name: 'Bluesky', has: (r) => r.types.includes('Bluesky') },
  { name: 'Mastodon', has: (r) => r.types.includes('Mastodon') },
  { name: 'Not read', has: (r) => r.types.length === 0 },
];

function List({ data, change }: { data: Sources; change: Change }) {
  const [name, setName] = useState('All');
  const [wanted, setWanted] = useState('');
  const rows = rowsOf(data);
  if (rows.length === 0) return null;
  const shownFilters = filters.map((f) => ({ ...f, count: rows.filter(f.has).length })).filter((f) => f.isAlways || f.count > 0);
  const filter = shownFilters.find((f) => f.name === name) ?? shownFilters[0]!;
  const text = wanted.trim().toLowerCase();
  const shown = rows.filter((r) => filter.has(r) && (!text || [r.title, ...r.places.flatMap((c) => [c.title, c.address])].some((t) => t.toLowerCase().includes(text))));
  return (
    <section aria-label="Your sources" className="panel">
      <div className="head">
        <div role="group" aria-label="Show" className="tabs">
          {shownFilters.map((f) => (
            <button key={f.name} type="button" className={`btn${f === filter ? ' on' : ''}`} aria-pressed={f === filter} onClick={() => setName(f.name)}>{f.name}<small>{f.count}</small></button>
          ))}
        </div>
        <input type="search" className="field" aria-label="Find a source" placeholder="Find" value={wanted} onChange={(e) => setWanted(e.target.value)} />
      </div>
      <Notes data={data} rows={rows} change={change} />
      {filter.name === 'Not read' && <p className="hint">No place of these works at the moment. People are looked for again once a month.</p>}
      {shown.length === 0 && <p className="hint">Nothing here.</p>}
      <ul className="sourcelist">{shown.map((r) => <Line key={r.id} row={r} change={change} />)}</ul>
    </section>
  );
}

/** What is worth knowing about the list as a whole. */
function Notes({ data, rows, change }: { data: Sources; rows: Row[]; change: Change }) {
  const dead = rows.flatMap((r) => r.places).filter((c) => c.kind !== 'X' && c.state === 'Active' && ['Silent', 'Broken'].includes(c.group)).length;
  const isOnX = rows.some((r) => r.types.includes('X'));
  return (
    <>
      {isOnX && !data.x.hasToken && <p className="notice warn">Nothing is read from X yet, because it needs your own token. Add it in <Link href="/settings"><u>Settings</u></Link>.</p>}
      {isOnX && data.x.hasToken && data.x.isLimitReached && <p className="notice warn">This month’s limit for X is reached. Reading goes on next month, or when you raise it in <Link href="/settings"><u>Settings</u></Link>.</p>}
      {data.queued > 0 && <p className="hint">Other places of {data.queued} {data.queued === 1 ? 'person' : 'people'} are looked for in the next collections.</p>}
      {(dead > 0 || data.canUndo) && (
        <p className="hint note">
          {dead > 0 && <>{plural(dead, 'source')} {dead === 1 ? 'has' : 'have'} been silent for over three years or can’t be read. <button type="button" className="btn small" onClick={() => change(() => ask('/api/sources/archive-dead', {}))}>Archive {dead === 1 ? 'it' : 'them'}</button> <button type="button" className="btn small" onClick={() => change(() => ask('/api/sources/remove-dead', {}))}>Remove {dead === 1 ? 'it' : 'them'}</button></>}
          {data.canUndo && <button type="button" className="btn small" onClick={() => change(() => ask('/api/sources/archive-dead/undo', {}))}>Undo {data.canUndo === 'Removed' ? 'removing' : 'archiving'}</button>}
        </p>
      )}
    </>
  );
}

const latest = (places: Channel[]) => places.map((c) => c.lastPost).filter((d) => d !== null).sort().at(-1);
const sum = (places: Channel[], of: 'received' | 'kept') => places.reduce((n, c) => n + c[of], 0);
const about = (places: Channel[]) => {
  const [last, received] = [latest(places), sum(places, 'received')];
  return [last && day(last), received > 0 && `${sum(places, 'kept')} of ${received} kept`].filter(Boolean).join(' · ');
};

function Line({ row, change }: { row: Row; change: Change }) {
  const [isOpen, setOpen] = useState(false);
  const { places, person } = row;
  const single = person ? undefined : places[0]!;
  return (
    <li>
      <div className="sourceline">
        {row.href ? <a href={row.href} target="_blank" rel="noreferrer">{row.title}</a> : <span>{row.title}</span>}
        <span className="chips">
          {row.types.map((t) => <span key={t} className="chip quiet">{t}</span>)}
          {row.weight && row.weight !== 'Normal' && <span className="chip">{row.weight === 'Boost' ? 'Boosted' : 'Muted'}</span>}
          {places.map((c) => <Problems key={c.id} channel={c} />)}
          {single?.state === 'Archived' && <span className="chip quiet">Archived</span>}
        </span>
        <span className="meta">{about(places)}</span>
        <span className="quick">
          {single && <Suggested channel={single} change={change} />}
          {single?.state === 'Archived' && <Restore channel={single} change={change} />}
          {person?.handle && row.types.length === 0 && <button type="button" className="btn small" aria-label={`Read ${row.title} on X`} onClick={() => change(() => send('PUT', `/api/sources/people/${person.id}/x`, { on: true }))}>Read on X</button>}
          <button type="button" className="morebtn" aria-label={`Change ${row.title}`} aria-expanded={isOpen} onClick={() => setOpen(!isOpen)}>
            <svg width="18" height="18" viewBox="0 0 24 24" aria-hidden="true"><circle cx="5" cy="12" r="2" /><circle cx="12" cy="12" r="2" /><circle cx="19" cy="12" r="2" /></svg>
          </button>
        </span>
      </div>
      {isOpen && (person ? <PersonMore row={row} person={person} change={change} /> : <div className="sourcemore"><Tools channel={single!} change={change} /></div>)}
    </li>
  );
}

function Problems({ channel: c }: { channel: Channel }) {
  if (c.state !== 'Active') return null;
  return (
    <>
      {c.isUnusuallySilent && ['Recent', 'ThisYear'].includes(c.group) && <span className="chip warn">Unusually silent</span>}
      {c.failures > 0 && <span className="chip warn">{c.lastError}</span>}
    </>
  );
}

const weigh = (c: Channel, weight: Weight | null) => send('PUT', `/api/sources/channels/${c.id}/weight`, { weight });

function Suggested({ channel: c, change }: { channel: Channel; change: Change }) {
  if (!c.suggested || c.suggested === c.weight) return null;
  return <button type="button" className="btn small" aria-label={`${c.suggested} ${c.title} as suggested`} onClick={() => change(() => weigh(c, c.suggested))}>Suggested: {c.suggested}</button>;
}

function Restore({ channel: c, change }: { channel: Channel; change: Change }) {
  return <button type="button" className="btn small" aria-label={`Restore ${c.title}`} onClick={() => change(() => send('POST', `/api/sources/channels/${c.id}/restore`))}>Restore</button>;
}

/** What can be changed about one source. */
function Tools({ channel: c, change, isOfPerson }: { channel: Channel; change: Change; isOfPerson?: boolean }) {
  const [isRenaming, setRenaming] = useState(false);
  if (isRenaming) return <Renaming label="New name" value={c.title} onDone={(title) => { setRenaming(false); void change(() => send('PUT', `/api/sources/channels/${c.id}`, { title })); }} />;
  return (
    <span className="buttons">
      {(!isOfPerson || c.weight) && <WeightButtons name={c.title} weight={c.weight} onChange={(weight) => change(() => weigh(c, weight))} />}
      {c.kind === 'Feed' && (
        <label className="check" title="A newsletter that points to what others wrote"><input type="checkbox" checked={c.isDigest} aria-label={`${c.title} is a digest`}
          onChange={() => change(() => send('PUT', `/api/sources/channels/${c.id}`, { isDigest: !c.isDigest }))} />Digest</label>
      )}
      <button type="button" className="btn small" aria-label={`Rename ${c.title}`} onClick={() => setRenaming(true)}>Rename</button>
      <button type="button" className="btn small" aria-label={`Remove ${c.title}`} onClick={() => change(() => send('DELETE', `/api/sources/channels/${c.id}`))}>Remove</button>
    </span>
  );
}

/** Where a person is read, and what can be changed about that. */
function PersonMore({ row, person, change }: { row: Row; person: Person; change: Change }) {
  const [site, setSite] = useState('');
  const [message, setMessage] = useState<string>();
  const [isBusy, setBusy] = useState(false);
  const isOnX = row.types.includes('X');
  const url = `/api/sources/people/${person.id}`;
  const look = (e: FormEvent) => {
    e.preventDefault();
    if (isBusy) return;
    setMessage(undefined);
    setBusy(true);
    void change(async () => {
      const { followed, toDecide } = await ask<{ followed: number; toDecide: number }>(`${url}/resolve`, { site });
      setMessage(followed + toDecide === 0 ? 'Nothing new was found.' : [followed > 0 && `${followed} added.`, toDecide > 0 && `${toDecide} for you to decide, above the list.`].filter(Boolean).join(' '));
    }).finally(() => setBusy(false));
  };
  return (
    <div className="sourcemore">
      <ul className="places">
        {row.places.filter((c) => c.kind !== 'X').map((c) => (
          <li key={c.id}>
            <span className="chip quiet">{c.kind}</span>
            <a href={c.address} target="_blank" rel="noreferrer">{c.title}</a>
            {c.isMirror && <span className="chip warn">Unofficial copy of X</span>}
            {c.state === 'Archived' && <span className="chip quiet">Archived</span>}
            <span className="meta">{about([c])}</span>
            <span className="quick"><Suggested channel={c} change={change} />{c.state === 'Archived' && <Restore channel={c} change={change} />}<Tools channel={c} change={change} isOfPerson /></span>
          </li>
        ))}
      </ul>
      <div className="buttons">
        {person.handle && <label className="check"><input type="checkbox" checked={isOnX} aria-label={`Read ${row.title} on X itself`} onChange={() => change(() => send('PUT', `${url}/x`, { on: !isOnX }))} />Read on X</label>}
        <WeightButtons name={row.title} weight={person.weight} onChange={(weight) => change(() => send('PUT', `${url}/weight`, { weight }))} />
        <button type="button" className="btn small" aria-label={`Stop following ${row.title}`} onClick={() => change(() => removeRow(row))}>Stop following</button>
      </div>
      {person.handle && (
        <form onSubmit={look} className="lookform">
          <input className="field" aria-label={`Site of ${row.title}`} placeholder="Their site, if you know it" value={site} onChange={(e) => setSite(e.target.value)} autoComplete="off" />
          <button type="submit" className="btn small" disabled={isBusy}>{isBusy ? 'Looking…' : 'Look for other places'}</button>
          {message && <span role="status" className="hint">{message}</span>}
        </form>
      )}
    </div>
  );
}
