import { useState } from 'react';
import { useApi } from './api';
import { Loading } from './Loading';
import { lastOpened, Tile } from './Tile';
import type { ListData } from './types';

export const SavedPage = () => <StoryList url="/api/saved" title="Saved" label="Saved stories" empty="There is nothing saved yet. Save a story on its page." />;

/** Everything here was read, so the tiles don't say it. */
export const ReadPage = () => (
  <StoryList url="/api/read-stories" title="Read items" label="Read stories" marksRead={false}
    empty="Nothing has been read yet. A story you open moves here from Today the next time that page is loaded." />
);

function StoryList({ url, title, label, empty, marksRead }: { url: string; title: string; label: string; empty: string; marksRead?: boolean }) {
  const { data, error } = useApi<ListData>(url);
  const [last] = useState(lastOpened);
  return (
    <main className="front">
      <h1>{title}</h1>
      {error && <p role="alert" className="notice warn">This page could not be loaded. {error}</p>}
      {!data && !error && <Loading />}
      {data?.stories.length === 0 && <p className="notice">{empty}</p>}
      <section aria-label={label} className="grid">
        {data?.stories.map((s) => (
          <Tile key={s.id} isLast={last === s.id} marksRead={marksRead} tile={{ ...s, storyId: s.id, newest: s.updated, developing: false, needsAction: false, link: null, isUpdated: false }} />
        ))}
      </section>
    </main>
  );
}
