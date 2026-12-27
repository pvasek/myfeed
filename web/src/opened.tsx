import { createContext, useCallback, useContext, useMemo, useState, type AnchorHTMLAttributes } from 'react';
import { ask, send } from './api';

type Item = { id: string; storyId?: string | null; isRead: boolean };

/** What was opened since the pages were loaded: stories, and originals of items. The server remembers it for the next time. */
export type Opened = { ids: ReadonlySet<string>; open: (id: string) => void; openItem: (id: string) => void; isItemRead: (item: Item) => boolean };

export const OpenedContext = createContext<Opened>({ ids: new Set(), open: () => {}, openItem: () => {}, isItemRead: (i) => i.isRead });
export const useOpened = () => useContext(OpenedContext);

const nothing: ReadonlySet<string> = new Set();

export function useOpenedStories() {
  const [ids, setIds] = useState(nothing);
  const [items, setItems] = useState(nothing);
  const open = useCallback((id: string) => {
    send('POST', `/api/stories/${id}/open`).then(() => setIds((s) => new Set(s).add(id)), () => {});
  }, []);
  const openItem = useCallback((id: string) => {
    ask<{ storyId: string | null }>(`/api/items/${id}/open`, {}).then(({ storyId }) => {
      setItems((s) => new Set(s).add(id));
      if (storyId) setIds((s) => new Set(s).add(storyId)); // it was the last of its sources
    }, () => {});
  }, []);
  const forget = useCallback(() => { setIds(nothing); setItems(nothing); }, []);
  const opened = useMemo<Opened>(
    () => ({ ids, open, openItem, isItemRead: (i) => i.isRead || items.has(i.id) || (!!i.storyId && ids.has(i.storyId)) }),
    [ids, items, open, openItem],
  );
  return { opened, forget };
}

/** Leads to the original of an item, in a new tab, and marks the item as read. */
export function Original({ id, ...link }: { id: string; href: string } & AnchorHTMLAttributes<HTMLAnchorElement>) {
  const { openItem } = useOpened();
  return <a {...link} target="_blank" rel="noreferrer" onClick={() => openItem(id)} onAuxClick={(e) => e.button === 1 && openItem(id)} />;
}
