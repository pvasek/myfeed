import { useEffect, useRef, useState } from 'react';
import { cameFrom, go, Link, usePath } from './router';
import { dayName, dayOf, isDay } from './text';
import { unread } from './types';
import type { DayInMenu, FrontData, Me } from './types';

export function Header({ front, me }: { front?: FrontData; me?: Me }) {
  const path = usePath();
  const nav = [['/', 'Today'], ['/sources', 'Sources'], ['/saved', 'Saved'], ['/read', 'Read items']] as const;
  return (
    <header className="top">
      <div className="inner">
        <Link href="/" className="logo" aria-label="My feed" title="My feed"><img src="/favicon.svg" alt="" width="34" height="34" /></Link>
        <nav aria-label="Main">
          {nav.map(([href, label]) => (
            <Link key={href} href={href} aria-current={path === href ? 'page' : undefined}>
              {label}{href === '/saved' && front && front.saved > 0 && <small>{front.saved}</small>}
            </Link>
          ))}
        </nav>
        <div className="tools">
          <DateMenu days={front?.days ?? []} stories={front && unread(front).length} path={path} />
          <Account me={me} />
        </div>
      </div>
    </header>
  );
}

/** A menu that closes with Escape and with a press anywhere else. */
function useMenu() {
  const [isOpen, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!isOpen) return;
    const key = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    const click = (e: globalThis.MouseEvent) => !box.current?.contains(e.target as Node) && setOpen(false);
    document.addEventListener('keydown', key);
    document.addEventListener('mousedown', click);
    return () => {
      document.removeEventListener('keydown', key);
      document.removeEventListener('mousedown', click);
    };
  }, [isOpen]);
  return { isOpen, setOpen, box };
}

function Account({ me }: { me?: Me }) {
  const { isOpen, setOpen, box } = useMenu();
  return (
    <div ref={box}>
      <button type="button" className="accountbtn" aria-label="Account" aria-haspopup="menu" aria-expanded={isOpen} onClick={() => setOpen(!isOpen)}>
        <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="8" r="4" /><path d="M4 20.5c1.2-4 4.2-6 8-6s6.8 2 8 6" /></svg>
      </button>
      {isOpen && me && (
        <div role="menu" aria-label="Account" className="menu">
          <p>{me.email}</p>
          <Link href="/settings" role="menuitem" onClick={() => setOpen(false)}>Settings</Link>
          <Link href="/usage" role="menuitem" onClick={() => setOpen(false)}>Usage</Link>
          {me.isAdministrator && <Link href="/access" role="menuitem" onClick={() => setOpen(false)}>Who has access</Link>}
          {me.isSignedIn ? <a href="/.auth/logout" role="menuitem">Sign out</a> : <p>Sign-in is off on this computer.</p>}
        </div>
      )}
    </div>
  );
}

function DateMenu({ days, stories, path }: { days: DayInMenu[]; stories?: number; path: string }) {
  const { isOpen, setOpen, box } = useMenu();
  const day = dayOf(path.startsWith('/story/') ? cameFrom() : path);
  const pick = (to: string) => { setOpen(false); go(to); };
  return (
    <div ref={box}>
      <button type="button" className="datebtn" aria-haspopup="menu" aria-expanded={isOpen} onClick={() => setOpen(!isOpen)}>
        {day ? dayName(day) : 'Since your last visit'}
        <svg width="14" height="14" viewBox="0 0 24 24" aria-hidden="true"><path d="m6 9 6 6 6-6" /></svg>
      </button>
      {isOpen && (
        <div role="menu" aria-label="Choose what to show" className="menu">
          <button type="button" role="menuitemradio" aria-checked={!day} onClick={() => pick('/')}>
            <span>Since your last visit</span>{stories !== undefined && <small>{stories === 1 ? '1 story' : `${stories} stories`}</small>}
          </button>
          {days.map((d) => (
            <button key={d.date} type="button" role="menuitemradio" aria-checked={day === d.date} onClick={() => pick(`/day/${d.date}`)}>
              <span>{dayName(d.date)}</span><small>{d.stories}</small>
            </button>
          ))}
          <label className="another">Another day
            <input type="date" max={days[0]?.date} onChange={(e) => isDay(e.target.value) && pick(`/day/${e.target.value}`)} />
          </label>
        </div>
      )}
    </div>
  );
}
