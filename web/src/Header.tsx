import { useEffect, useRef, useState } from 'react';
import { go, Link, usePath } from './router';
import { dayName, isDay } from './text';
import type { DayInMenu, FrontData } from './types';

export function Header({ front }: { front?: FrontData }) {
  const path = usePath();
  const nav = [['/', 'Today'], ['/sources', 'Sources'], ['/saved', 'Saved']] as const;
  return (
    <header className="top">
      <div className="inner">
        <Link href="/" className="wordmark" aria-label="Your feed">Your feed<i>.</i></Link>
        <nav aria-label="Main">
          {nav.map(([href, label]) => (
            <Link key={href} href={href} aria-current={path === href ? 'page' : undefined}>
              {label}{href === '/saved' && front && front.saved > 0 && <small>{front.saved}</small>}
            </Link>
          ))}
        </nav>
        <DateMenu days={front?.days ?? []} stories={front?.tiles.length} path={path} />
      </div>
    </header>
  );
}

function DateMenu({ days, stories, path }: { days: DayInMenu[]; stories?: number; path: string }) {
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

  const day = path.startsWith('/day/') ? path.slice(5) : null;
  const pick = (to: string) => { setOpen(false); go(to); };
  return (
    <div className="dates" ref={box}>
      <button type="button" className="datebtn" aria-haspopup="menu" aria-expanded={isOpen} onClick={() => setOpen(!isOpen)}>
        {day && isDay(day) ? dayName(day) : 'Since your last visit'}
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
