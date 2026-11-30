import { useApi } from './api';
import { DayPage } from './DayPage';
import { FrontPage } from './FrontPage';
import { Header } from './Header';
import { ItemsPage } from './ItemsPage';
import { Link, usePath } from './router';
import { SavedPage } from './SavedPage';
import { SourcesPage } from './SourcesPage';
import { StoryPage } from './StoryPage';
import type { FrontData } from './types';
import './styles.css';

export function App() {
  const path = usePath();
  const front = useApi<FrontData>('/api/front');
  const [, page, argument] = path.split('/');

  return (
    <>
      <Header front={front.data} />
      {path === '/' ? <FrontPage front={front.data} error={front.error} reload={front.reload} />
        : page === 'story' && argument ? <StoryPage key={argument} id={argument} onChange={() => void front.reload()} />
        : page === 'day' && argument ? <DayPage key={argument} date={argument} />
        : path === '/saved' ? <SavedPage />
        : path === '/sources' ? <SourcesPage />
        : path === '/items' ? <ItemsPage />
        : <main className="front"><p className="notice">There is no such page.</p><Link href="/" className="btn">Go to the front page</Link></main>}
    </>
  );
}
