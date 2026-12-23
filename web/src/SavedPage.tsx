import { useState } from 'react';
import { useApi } from './api';
import { lastOpened, Tile } from './Tile';
import type { SavedData } from './types';

export function SavedPage() {
  const { data, error } = useApi<SavedData>('/api/saved');
  const [last] = useState(lastOpened);
  return (
    <main className="front">
      <h1>Saved</h1>
      {error && <p role="alert" className="notice warn">This page could not be loaded. {error}</p>}
      {data?.stories.length === 0 && <p className="notice">There is nothing saved yet. Save a story on its page.</p>}
      <section aria-label="Saved stories" className="grid">
        {data?.stories.map((s) => (
          <Tile key={s.id} isLast={last === s.id} tile={{ ...s, storyId: s.id, newest: s.updated, developing: false, needsAction: false, link: null, isUpdated: false }} />
        ))}
      </section>
    </main>
  );
}
