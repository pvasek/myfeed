import { AccessPage } from './AccessPage';
import { send, useApi } from './api';
import { DayPage } from './DayPage';
import { FrontPage } from './FrontPage';
import { Header } from './Header';
import { ItemsPage } from './ItemsPage';
import { Loading } from './Loading';
import { OpenedContext, useOpenedStories } from './opened';
import { go, Link, usePath } from './router';
import { ReadPage, SavedPage } from './StoryLists';
import { SettingsPage } from './SettingsPage';
import { SourcesPage } from './SourcesPage';
import { StoryPage } from './StoryPage';
import type { FrontData, Me } from './types';
import { UsagePage } from './UsagePage';
import { WelcomePage } from './WelcomePage';
import './styles.css';

export function App() {
  const path = usePath();
  const front = useApi<FrontData>('/api/front');
  const account = useApi<Me>('/api/me');
  const me = account.data;
  const { opened, forget } = useOpenedStories();
  const reload = async () => { await front.reload(); forget(); };
  // The front page isn't loaded again for this, because what was just read would disappear from it.
  const countSaved = (by: 1 | -1) => front.adjust((f) => ({ ...f, saved: f.saved + by }));
  const finishSetup = async () => { await send('POST', '/api/me/setup'); await account.reload(); go('/'); };
  const [, page, argument] = path.split('/');

  return (
    <OpenedContext.Provider value={opened}>
      <Header front={front.data} me={me} />
      {page === 'welcome' || (path === '/' && me && !me.isSetUp) ? <WelcomePage path={path} finish={finishSetup} onBuilt={() => { void reload(); void account.reload(); }} />
        : path === '/' ? ((me || account.error) ? <FrontPage front={front.data} error={front.error} reload={reload} />
          : <main className="front"><Loading>Loading your feed…</Loading></main>)
        : page === 'story' && argument ? <StoryPage key={argument} id={argument} onSaved={countSaved} />
        : page === 'day' && argument ? <DayPage key={argument} date={argument} />
        : path === '/saved' ? <SavedPage />
        : path === '/read' ? <ReadPage />
        : path === '/sources' ? <SourcesPage />
        : path === '/settings' ? <SettingsPage onBuilt={() => void reload()} />
        : page === 'usage' ? <UsagePage key={argument} month={argument} />
        : path === '/access' ? <AccessPage me={me} error={account.error} />
        : path === '/items' ? <ItemsPage />
        : <main className="front"><p className="notice">There is no such page.</p><Link href="/" className="btn">Go to the front page</Link></main>}
    </OpenedContext.Provider>
  );
}
