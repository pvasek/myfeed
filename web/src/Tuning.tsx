import { useState, type FormEvent } from 'react';
import { send } from './api';
import { BuildNow } from './BuildNow';
import { dollars } from './text';
import { WeightButtons, type Weight } from './WeightButtons';

export type Topic = { id: string; name: string; weight: Weight };
export type Learned = { id: string; text: string; isMine: boolean };
export type Step = { step: string; model: string; costs: { model: string; perMonth: number | null }[] };
export type TuningData = { topics: Topic[]; editionHour: number; howMuch: string; perPerson: number; learned: Learned[]; limit: number; steps: Step[] };
type Change = (work: () => Promise<unknown>) => Promise<void>;

/** A text that turns into a box, and is sent with Enter. */
export function Renaming({ label, value, onDone }: { label: string; value: string; onDone: (text: string) => void }) {
  const [text, setText] = useState(value);
  const submit = (e: FormEvent) => { e.preventDefault(); onDone(text); };
  return <form onSubmit={submit}><input className="field" aria-label={label} value={text} onChange={(e) => setText(e.target.value)} autoFocus /></form>;
}

export function Topics({ topics, change }: { topics: Topic[]; change: Change }) {
  const [renaming, setRenaming] = useState<string>();
  const [added, setAdded] = useState('');
  const put = (t: Topic, next: Partial<Topic>) => change(() => send('PUT', `/api/tuning/topics/${t.id}`, { name: next.name ?? t.name, weight: next.weight ?? t.weight }));
  const add = (e: FormEvent) => {
    e.preventDefault();
    if (!added.trim()) return;
    void change(() => send('POST', '/api/tuning/topics', { name: added }));
    setAdded('');
  };
  return (
    <section aria-label="Topics" className="panel">
      <h2>Topics</h2>
      <ul className="rows">
        {topics.map((t) => (
          <li key={t.id}>
            <div>{renaming === t.id
              ? <Renaming label="New name" value={t.name} onDone={(name) => { setRenaming(undefined); void put(t, { name }); }} />
              : <b>{t.name}</b>}</div>
            <div className="buttons">
              <WeightButtons name={t.name} weight={t.weight} onChange={(w) => put(t, { weight: w ?? 'Normal' })} />
              <button type="button" className="btn small" aria-label={`Rename ${t.name}`} onClick={() => setRenaming(t.id)}>Rename</button>
              <button type="button" className="btn small" aria-label={`Remove ${t.name}`} onClick={() => change(() => send('DELETE', `/api/tuning/topics/${t.id}`))}>Remove</button>
            </div>
          </li>
        ))}
      </ul>
      <form onSubmit={add}><input className="field" aria-label="New topic" placeholder="New topic" value={added} onChange={(e) => setAdded(e.target.value)} /></form>
    </section>
  );
}

/** A number that is sent with Enter or when the box is left. */
export function NumberBox({ label, value, onDone }: { label: string; value: number; onDone: (value: number) => void }) {
  const [text, setText] = useState(String(value));
  const done = () => { const n = Number(text); if (text.trim() && Number.isFinite(n) && n !== value) onDone(n); };
  return (
    <form onSubmit={(e) => { e.preventDefault(); done(); }} className="inline">
      <label>{label}<input className="field number" inputMode="decimal" value={text} onChange={(e) => setText(e.target.value)} /></label>
    </form>
  );
}

export const hourName = (hour: number) => `${hour}:00`;

export function DailyEdition({ hour, change, onBuilt }: { hour: number; change: Change; onBuilt: () => void }) {
  return (
    <section aria-label="Daily edition" className="panel">
      <h2>Daily edition</h2>
      <div className="models">
        <label>Comes out from
          <select className="field" value={hour} onChange={(e) => change(() => send('PUT', '/api/tuning/edition-hour', { value: Number(e.target.value) }))}>
            {Array.from({ length: 24 }, (_, h) => <option key={h} value={h}>{hourName(h)}</option>)}
          </select>
        </label>
      </div>
      <p className="hint">Once a day, everything new is put together into stories, so that all posts about the same thing become one article. It is built when your sources are next read after this time, which can take up to two hours. Until then, new posts are under “Everything collected”.</p>
      <BuildNow onBuilt={onBuilt} />
    </section>
  );
}

export function Length({ howMuch, perPerson, change }: { howMuch: string; perPerson: number; change: Change }) {
  return (
    <section aria-label="Length" className="panel">
      <h2>Length</h2>
      <div className="choices">
        {['Less', 'Normal', 'More'].map((v) => (
          <label key={v} className="check">
            <input type="radio" name="how-much" checked={howMuch === v} onChange={() => change(() => send('PUT', '/api/tuning/how-much', { value: v }))} />{v}
          </label>
        ))}
      </div>
      <p className="hint">Less shows at most 12 stories, Normal 25 and More 50. These are limits and not goals: a quiet day has few stories or none. While many are unread, fewer are added, and the others wait for up to a week. What doesn’t fit is in Left out.</p>
      <NumberBox label="At most this many items of one person a day" value={perPerson} onDone={(value) => change(() => send('PUT', '/api/tuning/per-person', { value }))} />
    </section>
  );
}

export function LearnedList({ learned, change }: { learned: Learned[]; change: Change }) {
  const [editing, setEditing] = useState<string>();
  return (
    <section aria-label="What was learned" className="panel">
      <h2>What was learned about you</h2>
      {learned.length === 0 && <p className="hint">Nothing yet. Once a week, what you open, save, keep and ask more or less of becomes a few sentences here.</p>}
      <ul className="rows">
        {learned.map((l) => (
          <li key={l.id}>
            <div>{editing === l.id
              ? <Renaming label="New wording" value={l.text} onDone={(text) => { setEditing(undefined); void change(() => send('PUT', `/api/tuning/learned/${l.id}`, { text })); }} />
              : <span>{l.text}</span>}{l.isMine && <span className="chips"><span className="chip">Yours</span></span>}</div>
            <div className="buttons">
              <button type="button" className="btn small" aria-label={`Edit “${l.text}”`} onClick={() => setEditing(l.id)}>Edit</button>
              <button type="button" className="btn small" aria-label={`Delete “${l.text}”`} onClick={() => change(() => send('DELETE', `/api/tuning/learned/${l.id}`))}>Delete</button>
            </div>
          </li>
        ))}
      </ul>
      <p className="hint">Your own settings always count more. A deleted sentence doesn’t come back.</p>
    </section>
  );
}

export const stepNames: Record<string, string> = {
  screen: 'Screening', edition: 'Grouping and ranking', summary: 'Short summaries', explain: 'Full summaries', ask: 'Ask', site: 'Sites without a feed', resolve: 'Finding people', learn: 'Learning',
};
const modelNames: Record<string, string> = { 'claude-haiku-5-5': 'Haiku 5.5', 'claude-sonnet-5-6': 'Sonnet 5.6', 'claude-opus-5-5': 'Opus 5.5' };

export function Models({ steps, change }: { steps: Step[]; change: Change }) {
  return (
    <>
      <div className="models">
        {steps.map((s) => (
          <label key={s.step}>{stepNames[s.step] ?? s.step}
            <select className="field" value={s.model} onChange={(e) => change(() => send('PUT', `/api/tuning/models/${s.step}`, { value: e.target.value }))}>
              {s.costs.map((c) => <option key={c.model} value={c.model}>{modelNames[c.model] ?? c.model}{c.perMonth !== null && `, about ${dollars(c.perMonth)} a month`}</option>)}
            </select>
          </label>
        ))}
      </div>
      <p className="hint">Expected costs go by what each step used in the last 30 days.</p>
    </>
  );
}
