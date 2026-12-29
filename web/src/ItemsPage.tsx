import { useApi } from './api';
import { Loading } from './Loading';
import { Original, useOpened } from './opened';
import { dayName, dollars, moment, plural, time } from './text';
import { stepNames } from './Tuning';
import type { Spending } from './types';

type Failing = { title: string; address: string; reason: string; failures: number; lastSuccess: string | null };
type Status = { lastRun: { finished: string; newItems: number; channels: number; failed: number } | null; failing: Failing[] };
type Item = { id: string; title: string; link: string | null; excerpt: string; source: string; published: string; isRead: boolean };
type LeftOut = Item & { reason: string };
type Day = { date: string; items: Item[] };


/** Everything collected in the last seven days, and how collecting is going. */
export function ItemsPage() {
  const status = useApi<Status>('/api/status');
  const items = useApi<{ days: Day[]; leftOut: LeftOut[] }>('/api/items');
  const spending = useApi<Spending>('/api/spending');
  const error = status.error ?? items.error;
  const { isItemRead } = useOpened();

  return (
    <main className="front">
      <h1>Everything collected</h1>
      {status.data && (
        <p className="meta">
          {status.data.lastRun
            ? `${plural(status.data.lastRun.newItems, 'new item')} at ${moment(status.data.lastRun.finished)}`
            : 'Nothing has been collected yet.'}
        </p>
      )}
      <div>
        {error && <p role="alert" className="notice warn">This page could not be loaded. {error}</p>}
        {!items.data && !error && <Loading />}
        {spending.data?.limitReached && (
          <p className="notice warn">This month’s spending limit for Claude has been reached. New items are shown unscreened.</p>
        )}
        {items.data?.days.length === 0 && <p className="notice">No new items in the last seven days.</p>}
        {items.data?.days.map((day) => (
          <section key={day.date} aria-label={dayName(day.date)} className="day">
            <h2>{dayName(day.date)}</h2>
            <ul className="items">
              {day.items.map((item) => (
                <li key={item.id} className={isItemRead(item) ? 'read' : undefined}>
                  {item.link ? <Original id={item.id} href={item.link}>{item.title}</Original> : <span>{item.title}</span>}
                  <small className="meta">{item.source} · {time(item.published)}{isItemRead(item) && ' · Read'}</small>
                </li>
              ))}
            </ul>
          </section>
        ))}
        {items.data && items.data.leftOut.length > 0 && (
          <section aria-label="Left out" className="day">
            <details>
              <summary>{plural(items.data.leftOut.length, 'item')} left out</summary>
              <ul className="items">
                {items.data.leftOut.map((item) => (
                  <li key={item.id} className={isItemRead(item) ? 'read' : undefined}>
                    {item.link ? <Original id={item.id} href={item.link}>{item.title}</Original> : <span>{item.title}</span>}
                    <small className="meta">{item.source} · {item.reason}{isItemRead(item) && ' · Read'}</small>
                  </li>
                ))}
              </ul>
            </details>
          </section>
        )}
        {spending.data && (
          <section aria-label="Claude this month" className="day">
            <details>
              <summary>Claude this month: {dollars(spending.data.total)} of ${spending.data.limit}</summary>
              <ul className="items">
                {spending.data.steps.map((s) => (
                  <li key={s.step}>
                    <span>{stepNames[s.step] ?? s.step}</span>
                    <small className="meta">{dollars(s.cost)} · {plural(s.calls, 'call')}</small>
                  </li>
                ))}
              </ul>
            </details>
          </section>
        )}
        {status.data && status.data.failing.length > 0 && (
          <section aria-label="Failing channels" className="day">
            <details>
              <summary>{plural(status.data.failing.length, 'failing channel')}</summary>
              <ul className="items">
                {status.data.failing.map((f) => (
                  <li key={f.address}>
                    <span>{f.title}</span>
                    <small className="meta">{f.reason} {plural(f.failures, 'failure')} in a row.</small>
                  </li>
                ))}
              </ul>
            </details>
          </section>
        )}
      </div>
      <footer className="meta"><a href="/.auth/logout">Sign out</a></footer>
    </main>
  );
}
