import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { read, useApi } from './api';
import { Loading } from './Loading';
import { lastOpened, Tile } from './Tile';
import type { ListData, ReadData } from './types';

export function SavedPage() {
  const { data, error } = useApi<ListData>('/api/saved');
  return <StoryList stories={data?.stories} error={error} title="Saved" label="Saved stories" empty="There is nothing saved yet. Save a story on its page." />;
}

const readStories = '/api/read-stories';

/** Everything here was read, so the tiles don't say it. */
export function ReadPage() {
  const first = useApi<ReadData>(readStories);
  const [more, setMore] = useState<ReadData>();
  const [error, setError] = useState<string>();
  const isBusy = useRef(false);
  const next = more ? more.next : first.data?.next;

  const load = useCallback(async () => {
    if (!next || isBusy.current) return;
    isBusy.current = true;
    setError(undefined);
    try {
      const part = await read<ReadData>(`${readStories}?before=${encodeURIComponent(next)}`);
      setMore((m) => ({ stories: [...(m?.stories ?? []), ...part.stories], next: part.next }));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      isBusy.current = false;
    }
  }, [next]);

  // A story that was opened again meanwhile can come twice.
  const stories = first.data && [...first.data.stories, ...(more?.stories ?? [])].filter((s, i, all) => all.findIndex((x) => x.id === s.id) === i);
  return (
    <StoryList stories={stories} error={first.error} title="Read items" label="Read stories" marksRead={false}
      empty={next ? undefined : 'Nothing has been read yet. A story you open moves here from Today the next time that page is loaded.'}>
      {error && <p role="alert" className="notice warn">More could not be loaded. {error}</p>}
      {next && <More load={load} isAutomatic={!error} />}
    </StoryList>
  );
}

/** Loads more shortly before it comes into view. After a failure only by hand, so that it doesn't fail over and over. */
function More({ load, isAutomatic }: { load: () => Promise<void>; isAutomatic: boolean }) {
  const button = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (!isAutomatic || !button.current || !('IntersectionObserver' in window)) return;
    const observer = new IntersectionObserver((entries) => { if (entries.some((e) => e.isIntersecting)) void load(); }, { rootMargin: '600px' });
    observer.observe(button.current);
    return () => observer.disconnect();
  }, [load, isAutomatic]);
  return <button ref={button} type="button" className="btn" onClick={() => void load()}>Show more</button>;
}

type ListProps = { stories?: ListData['stories']; error?: string; title: string; label: string; empty?: string; marksRead?: boolean; children?: ReactNode };

function StoryList({ stories, error, title, label, empty, marksRead, children }: ListProps) {
  const [last] = useState(lastOpened);
  return (
    <main className="front">
      <h1>{title}</h1>
      {error && <p role="alert" className="notice warn">This page could not be loaded. {error}</p>}
      {!stories && !error && <Loading />}
      {stories?.length === 0 && empty && <p className="notice">{empty}</p>}
      <section aria-label={label} className="grid">
        {stories?.map((s) => (
          <Tile key={s.id} isLast={last === s.id} marksRead={marksRead} tile={{ ...s, storyId: s.id, newest: s.updated, developing: false, needsAction: false, link: null, isUpdated: false }} />
        ))}
      </section>
      {children}
    </main>
  );
}
