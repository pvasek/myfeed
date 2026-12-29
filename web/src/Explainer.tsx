import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { ask } from './api';
import { Original } from './opened';
import type { ExplainerData, Source, StoryData } from './types';

/**
 * The summary, short and in full. The full one is normally written ahead of time. When it isn't there yet, opening the story has it written.
 * It brings its own short version. Until then, the one from the last edition is shown.
 */
export function Summary({ story }: { story: StoryData }) {
  const [explainer, setExplainer] = useState(story.explainer);
  const [state, setState] = useState<{ isWriting: boolean; problem?: string }>({ isWriting: story.explainerIsDue });

  const write = useCallback(async () => {
    setState({ isWriting: true });
    try {
      const written = await ask<{ explainer: ExplainerData | null }>(`/api/stories/${story.id}/explainer`, {});
      if (written.explainer) setExplainer(written.explainer);
      setState({ isWriting: false });
    } catch (e) {
      setState({ isWriting: false, problem: (e as Error).message });
    }
  }, [story.id]);
  useEffect(() => { if (story.explainerIsDue) void write(); }, [story.explainerIsDue, write]);

  const short = explainer?.inShort || story.summary;
  const only = story.sources.length === 1 ? story.sources[0] : undefined;
  return (
    <>
      <div className="short">
        <span className="label">In short</span>
        {short
          ? <p>{short}</p>
          : <><p>{story.sources[0]?.excerpt}</p><small className="meta">There is no summary yet. This is the start of the first source.</small></>}
        {short && story.fromExcerpts && <small className="meta">Written from excerpts: only excerpts of the sources were available.</small>}
      </div>
      {only?.link && <Original id={only.itemId} className="btn primary big" href={only.link}>Read at {only.outlet || 'the source'} ↗</Original>}
      <div aria-live="polite" className="writing">
        {state.isWriting && (
          <div className="notice busy">
            <span className="spinner" aria-hidden="true" />
            <span>
              <b>{explainer ? 'Updating the full summary…' : 'Writing the full summary…'}</b>
              <small>{explainer ? 'The story has new sources. Until this is ready, you see the earlier version.' : 'It appears here by itself, usually within half a minute.'}</small>
            </span>
          </div>
        )}
        {state.isWriting && !explainer && <div className="skeleton" aria-hidden="true"><i /><i /><i /><i /></div>}
      </div>
      {state.problem && (
        <div role="alert" className="notice warn retry">
          <span>The full summary could not be written. {state.problem}</span>
          <button type="button" className="btn small" onClick={write}>Try again</button>
        </div>
      )}
      {explainer && <Parts explainer={explainer} sources={story.sources} />}
    </>
  );
}

function Parts({ explainer: { sections: [first, ...others], diagram, numbers, forYou, uncertain }, sources }: { explainer: ExplainerData; sources: Source[] }) {
  const text = (t: string) => <Cited text={t} sources={sources} />;
  const section = (s: ExplainerData['sections'][number], key: number) => (
    <section key={key}>
      <h2>{s.title}</h2>
      {s.paragraphs.map((p, i) => <p key={i}>{text(p)}</p>)}
      {s.points.length > 0 && <ul>{s.points.map((p, i) => <li key={i}>{text(p)}</li>)}</ul>}
      {s.code && <pre tabIndex={0}><code>{s.code}</code></pre>}
    </section>
  );
  return (
    <section aria-label="Full summary" className="explainer">
      {first && section(first, 0)}
      {diagram && (
        <section>
          <h2>{diagram.title}</h2>
          <ol className={diagram.inOrder ? 'boxes ordered' : 'boxes'}>
            {diagram.boxes.map((b, i) => (
              <li key={i}>
                {diagram.inOrder && <span className="n" aria-hidden="true">{i + 1}</span>}
                <b>{b.name}</b>
                <span>{text(b.text)}</span>
              </li>
            ))}
          </ol>
          {diagram.caption && <p className="caption">{text(diagram.caption)}</p>}
        </section>
      )}
      {numbers.length > 0 && (
        <section>
          <h2>Key numbers</h2>
          <ul className="numbers">{numbers.map((n, i) => <li key={i}><b>{n.value}</b><span>{text(n.label)}</span></li>)}</ul>
        </section>
      )}
      {others.map((s, i) => section(s, i + 1))}
      {forYou && <section className="foryou"><h2 className="label">What it means for you</h2><p>{text(forYou)}</p></section>}
      {uncertain && <section className="uncertain"><h2>What’s uncertain</h2><p>{text(uncertain)}</p></section>}
    </section>
  );
}

/** Text with small numbers that lead to the sources, in place of [1]. */
function Cited({ text, sources }: { text: string; sources: Source[] }) {
  const parts: ReactNode[] = [];
  let from = 0;
  for (const found of text.matchAll(/\s*\[(\d+)\]/g)) {
    const source = sources[Number(found[1]) - 1];
    const isNext = from > 0 && from === found.index;
    parts.push(text.slice(from, found.index));
    from = found.index + found[0].length;
    if (!source) continue;
    const name = `Source ${found[1]}: ${source.outlet}`;
    parts.push(<sup key={found.index} className={isNext ? 'next' : undefined}>{source.link ? <Original id={source.itemId} href={source.link} aria-label={name} title={name}>{found[1]}</Original> : found[1]}</sup>);
  }
  parts.push(text.slice(from));
  return <>{parts}</>;
}
