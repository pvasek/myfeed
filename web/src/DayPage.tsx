import { useState } from 'react';
import { useApi } from './api';
import { Loading } from './Loading';
import { Original, useOpened } from './opened';
import { Link } from './router';
import { dayName, isDay, time } from './text';
import { lastOpened, Tile } from './Tile';
import type { DayData } from './types';

export function DayPage({ date }: { date: string }) {
  return isDay(date) ? <Day date={date} /> : (
    <main className="front"><p className="notice">There is no such day.</p><Back /></main>
  );
}

const Back = () => <Link href="/" className="btn">Back to since your last visit</Link>;

function Day({ date }: { date: string }) {
  const { data: day, error } = useApi<DayData>(`/api/days/${date}`);
  const [last] = useState(lastOpened);
  const { isItemRead } = useOpened();
  const titles = new Map(day?.tiles.map((t) => [t.storyId, t.title]));
  return (
    <main className="front">
      <h1>{dayName(date)}</h1>
      {error && <p role="alert" className="notice warn">This page could not be loaded. {error}</p>}
      {!day && !error && <Loading />}
      {day && day.tiles.length === 0 && day.items.length === 0 && <p className="notice">Nothing was collected on this day.</p>}
      {day && day.tiles.length > 0 && <section aria-label="Stories" className="grid">{day.tiles.map((t) => <Tile key={t.storyId} tile={t} isLast={last === t.storyId} />)}</section>}
      {day && day.items.length > 0 && (
        <section aria-label="Everything of this day" className="day">
          <h2>Everything of this day</h2>
          <ul className="items">
            {day.items.map((i) => (
              <li key={i.id} className={isItemRead(i) ? 'read' : undefined}>
                {i.link ? <Original id={i.id} href={i.link}>{i.title}</Original> : <span>{i.title}</span>}
                <small className="meta">{i.outlet} · {time(i.published)}{isItemRead(i) && ' · Read'}</small>
                {i.storyId && <Link href={`/story/${i.storyId}`} className="chip">Now part of: {titles.get(i.storyId) ?? 'a story'}</Link>}
              </li>
            ))}
          </ul>
        </section>
      )}
      <Back />
    </main>
  );
}
