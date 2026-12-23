import { createContext, useCallback, useContext, useState } from 'react';
import { send } from './api';

/** What was opened since the stories were loaded. The server remembers it for the next time. */
export type Opened = { ids: ReadonlySet<string>; open: (id: string) => void };

export const OpenedContext = createContext<Opened>({ ids: new Set(), open: () => {} });
export const useOpened = () => useContext(OpenedContext);

export function useOpenedStories() {
  const [ids, setIds] = useState<ReadonlySet<string>>(new Set());
  const open = useCallback((id: string) => {
    send('POST', `/api/stories/${id}/open`).then(() => setIds((s) => new Set(s).add(id)), () => {});
  }, []);
  const forget = useCallback(() => setIds(new Set()), []);
  return { ids, open, forget };
}
