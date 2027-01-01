import { useEffect, useRef } from 'react';
import { send, useApi, useChange } from './api';
import { Link } from './router';

type Build = { state: 'None' | 'Running' | 'Built' | 'NothingNew' | 'Busy' | 'Failed' };
const AskAgainAfter = 3000;

const outcomes: Partial<Record<Build['state'], string>> = {
  NothingNew: 'There is nothing new that is worth an edition.',
  Busy: 'Your sources are being read already. Try again in a few minutes.',
  Failed: 'The edition could not be built. Try again.',
};

/** Starts an edition at once. It goes on when the page is closed. */
export function BuildNow({ onBuilt }: { onBuilt: () => void }) {
  const { data, error: loadError, reload } = useApi<Build>('/api/edition/build');
  const { error, change } = useChange('The build could not be started. ');
  const state = data?.state;
  const wasRunning = useRef(false);
  const done = useRef(onBuilt);
  done.current = onBuilt;

  useEffect(() => {
    // Without an edition there can still be something new under Left out.
    if ((state === 'Built' || state === 'NothingNew') && wasRunning.current) done.current();
    if (state) wasRunning.current = state === 'Running';
  }, [state]);

  useEffect(() => {
    if (state !== 'Running') return;
    const timer = setInterval(() => void reload(), AskAgainAfter);
    return () => clearInterval(timer);
  }, [state, reload]);

  return (
    <>
      <div className="buildnow">
        <button type="button" className="btn" disabled={state === 'Running'} onClick={() => change(async () => { await send('POST', '/api/edition/build'); await reload(); })}>
          {state === 'Running' ? 'Building…' : 'Build now'}
        </button>
        <span role="status" className="hint">
          {state === 'Running' && 'Reading your sources and putting the edition together. This can take several minutes, and you can leave this page.'}
          {state === 'Built' && <>Your edition is ready. <Link href="/"><u>Read it</u></Link></>}
          {state && outcomes[state]}
        </span>
      </div>
      {(error ?? loadError) && <p role="alert" className="notice warn">{error ?? `The state of the build could not be loaded. ${loadError}`}</p>}
      <p className="hint">Build now doesn’t wait for the time above. Every build uses Claude with your key, within your monthly limit.</p>
    </>
  );
}
