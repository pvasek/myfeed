import { useState } from 'react';
import { send, useChange } from './api';
import { plural } from './text';
import type { LeftOutItem } from './types';

const names: Record<string, string> = {
  marketing: 'Marketing', event: 'Events', hiring: 'Hiring', minor: 'Minor updates', links: 'Link lists', 'off-topic': 'Off topic',
  muted: 'Muted', limit: 'Over the limit', other: 'Other',
};

export function LeftOut({ items }: { items: LeftOutItem[] }) {
  const [isOpen, setOpen] = useState(false);
  const [kept, setKept] = useState<string[]>([]);
  const { error, change } = useChange();
  if (items.length === 0) return null;

  const groups = Object.entries(Object.groupBy(items, (i) => i.category)) as [string, LeftOutItem[]][];
  const keep = (id: string) => change(async () => {
    await send('POST', `/api/kept/${id}`);
    setKept((k) => [...k, id]);
  });
  return (
    <section aria-label="Left out" className="leftout">
      <div className="head"><h3>Left out</h3><span className="meta">{plural(items.length, 'item')}</span></div>
      <ul>
        {groups.sort((a, b) => b[1].length - a[1].length).map(([category, list]) => (
          <li key={category}>
            <span className="group"><span>{names[category] ?? category}</span><span className="meta">{list.length}</span></span>
            {isOpen && list.map((i) => (
              <span key={i.itemId} className="one">
                <span>
                  {i.link ? <a href={i.link} target="_blank" rel="noreferrer">{i.title}</a> : i.title}
                  <small>{i.outlet} · {i.reason}</small>
                </span>
                {i.isKept || kept.includes(i.itemId)
                  ? <small className="meta">in the next edition</small>
                  : <button type="button" className="btn small" aria-label={`Keep ${i.title}`} onClick={() => keep(i.itemId)}>Keep</button>}
              </span>
            ))}
          </li>
        ))}
      </ul>
      {error && <p role="alert" className="notice warn">{error}</p>}
      <button type="button" className="btn" aria-expanded={isOpen} onClick={() => setOpen(!isOpen)}>
        {isOpen ? 'Hide' : `Show all ${items.length}`}
      </button>
    </section>
  );
}
