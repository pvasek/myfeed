import { useMemo } from 'react';
import { AccessPage } from './AccessPage';
import { useApi } from './api';
import { DayPage } from './DayPage';
import { FrontPage } from './FrontPage';
import { Header } from './Header';
import { ItemsPage } from './ItemsPage';
import { OpenedContext, useOpenedStories } from './opened';
import { Link, usePath } from './router';
import { SavedPage } from './SavedPage';
import { SourcesPage } from './SourcesPage';
import { StoryPage } from './StoryPage';
import type { FrontData, Me } from './types';
import './styles.css';

export function App() {
  const path = usePath();
  const front = useApi<FrontData>('/api/front');
  const me = useApi<Me>('/api/me').data;
  const { ids, open, forget } = useOpenedStories();
  const opened = useMemo(() => ({ ids, open }), [ids, open]);
  const reload = async () => { await front.reload(); forget(); };
  const [, page, argument] = path.split('/');

  return (
    <OpenedContext.Provider value={opened}>
      <Header front={front.data} me={me} />
      {path === '/' ? <FrontPage front={front.data} error={front.error} reload={reload} />
        : page === 'story' && argument ? <StoryPage key={argument} id={argument} onChange={() => void reload()} />
        : page === 'day' && argument ? <DayPage key={argument} date={argument} />
        : path === '/saved' ? <SavedPage />
        : path === '/sources' ? <SourcesPage />
        : path === '/access' ? <AccessPage me={me} />
        : path === '/items' ? <ItemsPage />
        : <main className="front"><p className="notice">There is no such page.</p><Link href="/" className="btn">Go to the front page</Link></main>}
    </OpenedContext.Provider>
  );
}
