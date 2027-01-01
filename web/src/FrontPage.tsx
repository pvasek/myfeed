import { useEffect, useState } from 'react';
import { send, useApi, useChange } from './api';
import { LeftOut } from './LeftOut';
import { Loading } from './Loading';
import { useOpened } from './opened';
import { Link } from './router';
import { lastOpened, Tile } from './Tile';
import { day, time } from './text';
import { unread } from './types';
import type { FrontData, Keys, Spending } from './types';

/** When this version of the app was built; nothing while developing. */
const released = () => import.meta.env.VITE_RELEASED as string | undefined;

export function FrontPage({ front, error: loadError, reload }: { front?: FrontData; error?: string; reload: () => Promise<void> }) {
  const spending = useApi<Spending>('/api/spending');
  const keys = useApi<Keys>('/api/keys').data;
  const { error, change } = useChange();
  const [last] = useState(lastOpened);
  const newest = front?.newest ?? null;
  useEffect(() => {
    // Only a convenience for the next visit, so nothing is said when it fails.
    if (newest) send('POST', '/api/visit', { newest }).catch(() => {});
  }, [newest]);

  const markRead = () => change(async () => { await send('POST', '/api/read', { newest }); await reload(); });
  const undo = () => change(async () => { await send('POST', '/api/read/undo'); await reload(); });

  const opened = useOpened();
  const tiles = front ? unread(front) : [];
  const [lead, ...rest] = tiles;
  const side = rest.slice(0, 2);
  const under = rest.slice(2, 4);
  return (
    <main className="front">
      {loadError && <p role="alert" className="notice warn">This page could not be loaded. {loadError}</p>}
      {!front && !loadError && <Loading>Loading your feed…</Loading>}
      {error && <p role="alert" className="notice warn">{error}</p>}
      {keys && !keys.claude && (
        <p className="notice warn">Claude doesn’t sort or summarize anything yet, because it needs your own key. Add it in <Link href="/settings"><u>Settings</u></Link>.</p>
      )}
      {spending.data?.limitReached && (
        <p className="notice warn">This month’s spending limit for Claude has been reached. New items are shown unscreened.</p>
      )}
      {front && front.newest === null && <p className="notice">There is no edition yet. The first one is built after the next collection from your sources, or when you start it in <Link href="/settings"><u>Settings</u></Link>. <Link href="/welcome"><u>Go through the setup</u></Link></p>}
      {front && front.newest !== null && front.tiles.length === 0 && (
        <>
          <div className="done">
            <span>Nothing new since your last visit.</span>
            {front.canUndo && <button type="button" className="btn" onClick={undo}>Undo</button>}
          </div>
          {front.leftOut.length > 0 && <section aria-label="More stories" className="grid"><LeftOut items={front.leftOut} /></section>}
        </>
      )}
      {front && front.tiles.length > 0 && (
        <>
          {!lead && <p className="notice">You have read every story since your last visit. They are among the <Link href="/read"><u>read items</u></Link>.</p>}
          {lead && (
            <section aria-label="Top stories" className="topstories">
              <Tile tile={lead} size="lead" isLast={last === lead.storyId} />
              {side.length > 0 && <div className="sides">{side.map((t) => <Tile key={t.storyId} tile={t} size="side" isLast={last === t.storyId} />)}</div>}
              {under.length > 0 && <div className="under" data-testid="under-lead">{under.map((t) => <Tile key={t.storyId} tile={t} isLast={last === t.storyId} />)}</div>}
            </section>
          )}
          <section aria-label="More stories" className="grid">
            {rest.slice(4).map((t) => <Tile key={t.storyId} tile={t} isLast={last === t.storyId} />)}
            <LeftOut items={front.leftOut} />
          </section>
          {tiles.some((t) => !opened.ids.has(t.storyId)) && (
            <div className="done">
              <span>That’s everything since your last visit. Mark it read, and the next one starts from here.</span>
              <button type="button" className="btn primary" onClick={markRead}>Mark read</button>
            </div>
          )}
        </>
      )}
      <footer className="meta">
        <Link href="/items">Everything collected</Link>
        <a href="/.auth/logout">Sign out</a>
        {released() && <span>Released {day(released()!)}, {time(released()!)}</span>}
      </footer>
    </main>
  );
}
