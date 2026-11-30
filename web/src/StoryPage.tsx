import { useEffect, useState, type FormEvent } from 'react';
import { send, useApi, useChange } from './api';
import { Link } from './router';
import { plural, shortDay } from './text';
import { rememberOpened } from './Tile';
import type { StoryData } from './types';

const Back = () => <Link href="/" className="back">← Back to the front page</Link>;

export function StoryPage({ id, onChange }: { id: string; onChange: () => void }) {
  const { data: story, error, missing } = useApi<StoryData>(`/api/stories/${id}`);
  const exists = story !== undefined;
  useEffect(() => {
    if (!exists) return;
    rememberOpened(id);
    send('POST', `/api/stories/${id}/open`).catch(() => {});
  }, [id, exists]);

  if (missing) return <main className="story"><Back /><p className="notice">There is no such story.</p></main>;
  if (error) return <main className="story"><Back /><p role="alert" className="notice warn">This page could not be loaded. {error}</p></main>;
  if (!story) return <main className="story"><Back /></main>;

  const only = story.sources.length === 1 ? story.sources[0] : undefined;
  return (
    <main className="story">
      <Back />
      <div className="headline">
        <div className="kicker">
          {story.topic && <span>{story.topic}</span>}
          {story.sources.length > 1 && <span className="chip">{plural(story.sources.length, 'post')}</span>}
          {story.needsAction && <span className="chip warn">Needs action</span>}
          {story.developing && <span className="chip quiet">Developing</span>}
        </div>
        <h1>{story.title}</h1>
        {story.subtitle && <p className="dek">{story.subtitle}</p>}
      </div>
      {story.image && <img className="wide" src={`/images/${story.image}.jpg`} alt="" />}
      <div className="columns">
        <article>
          <div className="short">
            <span className="label">In short</span>
            {story.summary
              ? <p>{story.summary}</p>
              : <><p>{story.sources[0]?.excerpt}</p><small className="meta">There is no summary yet. This is the start of the first source.</small></>}
            {story.summary && story.fromExcerpts && <small className="meta">Written from excerpts: only excerpts of the sources were available.</small>}
          </div>
          {only?.link && <a className="btn primary big" href={only.link} target="_blank" rel="noreferrer">Read at {only.outlet || 'the source'} ↗</a>}
          <Ask id={id} />
        </article>
        <aside aria-label="Sources" className="sources">
          <span className="label">{plural(story.sources.length, 'source')}</span>
          <ol>
            {story.sources.map((s, i) => (
              <li key={i}>
                <span className="n">{i + 1}</span>
                <span className="what">
                  <span className="meta">{s.outlet} · {shortDay(s.published)} {s.isNew && <span className="chip solid">New</span>}</span>
                  {s.link ? <a href={s.link} target="_blank" rel="noreferrer">{s.title}</a> : <b>{s.title}</b>}
                </span>
              </li>
            ))}
          </ol>
          <Save story={story} onChange={onChange} />
          <Feedback story={story} />
          {(story.why.reason || story.why.weights.length > 0) && (
            <section aria-label="Why it’s here" className="why">
              <span className="label">Why it’s here</span>
              {story.why.reason && <p>{story.why.reason}</p>}
              {story.why.weights.map((w) => <p key={w} className="meta">{w}</p>)}
            </section>
          )}
        </aside>
      </div>
    </main>
  );
}

function Save({ story, onChange }: { story: StoryData; onChange: () => void }) {
  const [isSaved, setSaved] = useState(story.isSaved);
  const { error, change } = useChange();
  const toggle = () => change(async () => {
    await send(isSaved ? 'DELETE' : 'PUT', `/api/saved/${story.id}`);
    setSaved(!isSaved);
    onChange();
  });
  return (
    <div className="buttons">
      <button type="button" className={`btn${isSaved ? ' on' : ''}`} aria-pressed={isSaved} onClick={toggle}>{isSaved ? 'Saved' : 'Save'}</button>
      {error && <p role="alert" className="notice warn">{error}</p>}
    </div>
  );
}

function Feedback({ story }: { story: StoryData }) {
  const [given, setGiven] = useState(story.feedback);
  const { error, change } = useChange();
  const give = (value: number) => change(async () => {
    const next = given === value ? 0 : value;
    await send('PUT', `/api/feedback/${story.id}`, { value: next });
    setGiven(next);
  });
  return (
    <div className="buttons">
      <button type="button" className={`btn${given === 1 ? ' on' : ''}`} aria-pressed={given === 1} onClick={() => give(1)}>More like this</button>
      <button type="button" className={`btn${given === -1 ? ' on' : ''}`} aria-pressed={given === -1} onClick={() => give(-1)}>Less like this</button>
      {error && <p role="alert" className="notice warn">{error}</p>}
    </div>
  );
}

function Ask({ id }: { id: string }) {
  const [question, setQuestion] = useState('');
  const [answer, setAnswer] = useState('');
  const [problem, setProblem] = useState<string>();
  const [isBusy, setBusy] = useState(false);

  const ask = async (e: FormEvent) => {
    e.preventDefault();
    if (!question.trim() || isBusy) return;
    setAnswer(''); setProblem(undefined); setBusy(true);
    try {
      await stream(`/api/stories/${id}/ask`, { question }, (text) => setAnswer((a) => a + text));
    } catch (x) {
      setProblem((x as Error).message);
    } finally {
      setBusy(false);
    }
  };
  return (
    <form className="ask" onSubmit={ask}>
      <label htmlFor="ask">Ask about this story</label>
      <div>
        <input id="ask" value={question} maxLength={1000} autoComplete="off" onChange={(e) => setQuestion(e.target.value)} />
        <button type="submit" className="btn primary" disabled={isBusy}>Ask Claude</button>
      </div>
      <div aria-live="polite">{answer && <p className="answer">{answer}</p>}</div>
      {problem && <p role="alert" className="notice warn">{problem}</p>}
    </form>
  );
}

/** Reads an answer line by line. Without its last line it is not complete. */
async function stream(url: string, body: object, onText: (text: string) => void) {
  const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  if (!response.body) throw new Error('The answer could not be read.');
  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let rest = '';
  let isDone = false;
  for (;;) {
    const { value, done } = await reader.read();
    rest += decoder.decode(value, { stream: !done });
    const lines = rest.split('\n');
    rest = lines.pop()!;
    for (const line of lines.filter(Boolean)) {
      const part = JSON.parse(line) as { text?: string; error?: string; done?: boolean };
      if (part.error) throw new Error(part.error);
      if (part.text) onText(part.text);
      if (part.done) isDone = true;
    }
    if (done) break;
  }
  if (!isDone) throw new Error(response.ok ? 'The answer broke off.' : `The server answered ${response.status}.`);
}
