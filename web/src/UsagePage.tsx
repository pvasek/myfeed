import { useState } from 'react';
import { useApi } from './api';
import { Loading } from './Loading';
import { Link } from './router';
import { dayName, dollars, monthName, shortDay } from './text';

type Service = 'claude' | 'x';
type Part = { service: Service; what: string; count: number; cost: number };
type Day = { date: string; parts: Part[] };
type OfService = { spent: number; limit: number | null; expected: number | null; limitOn: string | null };
export type UsageData = { month: string; earlier: string | null; daysKnown: number; claude: OfService; x: OfService; days: Day[] };

const services: [Service, string][] = [['claude', 'Claude'], ['x', 'X']];
// In the order in which a day goes.
const names: [string, string][] = [
  ['posts', 'Posts downloaded'], ['accounts', 'People looked up'],
  ['screen', 'Posts and articles screened'], ['site', 'Sites without a feed read'], ['edition', 'Editions put together'], ['summary', 'Short summaries written'],
  ['explain', 'Full summaries written'], ['ask', 'Questions answered'], ['resolve', 'People searched for'], ['learn', 'Lessons drawn from your reading'],
];
const placeOf = (what: string) => names.findIndex(([key]) => key === what);

const costOf = (parts: Part[], service?: Service) => parts.filter((p) => !service || p.service === service).reduce((sum, p) => sum + p.cost, 0);
const price = (cost: number) => (cost > 0 && cost < 0.005 ? 'under $0.01' : dollars(cost));

/** What Claude and X were used for, what it cost, and what the month will probably cost. */
export function UsagePage({ month }: { month?: string }) {
  const { data, error, missing } = useApi<UsageData>(month ? `/api/usage/${month}` : '/api/usage');
  return (
    <main className="front sourcespage">
      <h1>Usage</h1>
      {missing ? <p className="notice">There is no such month. <Link href="/usage"><u>Show this month</u></Link></p>
        : error && <p role="alert" className="notice warn">This page could not be loaded. {error}</p>}
      {!data && !error && <Loading />}
      {data && <Month key={data.month} data={data} />}
    </main>
  );
}

function Month({ data }: { data: UsageData }) {
  const [picked, setPicked] = useState<string>();
  const { claude, x, days, month } = data;
  const isOver = claude.expected === null || x.expected === null;
  const parts = days.filter((d) => !picked || d.date === picked).flatMap((d) => d.parts);
  return (
    <>
      {(data.earlier || isOver) && (
        <nav aria-label="Months" className="tabs">
          {data.earlier && <Link className="btn" href={`/usage/${data.earlier}`}>← {monthName(data.earlier)}</Link>}
          {isOver && <Link className="btn" href="/usage">This month</Link>}
        </nav>
      )}
      <section aria-label="Total" className="panel">
        <div className="total">
          <h2>{isOver ? `Used in ${monthName(month)}` : `Expected for ${monthName(month)}`}</h2>
          <b>{dollars(isOver ? claude.spent + x.spent : claude.expected! + x.expected!)}</b>
          {!isOver && <p>{dollars(claude.spent + x.spent)} used so far</p>}
        </div>
        <ul className="services">{services.map(([key, name]) => <OneService key={key} service={key} name={name} usage={data[key]} />)}</ul>
        <p className="hint">{!isOver && `${basis(data.daysKnown)} `}Costs are calculated from list prices, so the bills can differ a little.</p>
      </section>
      {days.length === 0 ? <p className="notice">Nothing was used in this month{isOver ? '' : ' yet'}.</p> : (
        <>
          <section aria-label="By day" className="panel">
            <div className="head">
              <h2>By day</h2>
              <p className="legend">{services.map(([key, name]) => <span key={key}><i className={`swatch ${key}`} />{name}</span>)}</p>
            </div>
            <Chart month={month} days={days} picked={picked} pick={(date) => setPicked(date === picked ? undefined : date)} />
            <details>
              <summary>Show as a table</summary>
              <table className="table">
                <thead><tr><th scope="col">Day</th><th scope="col">Claude</th><th scope="col">X</th><th scope="col">Together</th></tr></thead>
                <tbody>{days.map((d) => <tr key={d.date}><th scope="row">{shortDay(d.date)}</th><td>{price(costOf(d.parts, 'claude'))}</td><td>{price(costOf(d.parts, 'x'))}</td><td>{price(costOf(d.parts))}</td></tr>)}</tbody>
              </table>
            </details>
          </section>
          <section aria-label="Details" className="panel">
            <div className="head">
              <h2>{picked ? dayName(picked) : `All of ${monthName(month)}`}</h2>
              {picked ? <button type="button" className="btn small" onClick={() => setPicked(undefined)}>Show the whole month</button> : <span className="hint">Choose a day above to see only that one</span>}
            </div>
            <Details parts={parts} />
          </section>
        </>
      )}
    </>
  );
}

const basis = (days: number) => (days === 0 ? 'A rough guess, because only today is known.'
  : days < 7 ? `Still a rough guess, from the last ${days === 1 ? 'day' : `${days} days`}.` : `Goes by the average of the last ${days} days.`);

function OneService({ service, name, usage: { spent, limit, expected, limitOn } }: { service: Service; name: string; usage: OfService }) {
  const share = (value: number) => `${limit ? Math.min(100, (value / limit) * 100) : 0}%`;
  const isReached = limit !== null && spent >= limit;
  return (
    <li>
      <span className="name"><i className={`swatch ${service}`} /><b>{name}</b></span>
      <span>{dollars(spent)} used{limit !== null && expected !== null && <>, {dollars(expected)} expected, limit {Number.isInteger(limit) ? `$${limit}` : dollars(limit)}</>}</span>
      {limit !== null && expected !== null && <span className={`meter ${service}`} aria-hidden="true"><i style={{ width: share(expected) }} /><i style={{ width: share(spent) }} /></span>}
      {isReached ? <span className="reached">The limit is reached. It goes on next month.</span> : limitOn && <span className="reached">Would reach the limit around {shortDay(limitOn)}, and then pause until next month.</span>}
    </li>
  );
}

/** Round numbers from zero to just above the highest day, at most four. */
export function scaleOf(highest: number) {
  const least = Math.max(highest, 0.03) / 3;
  const size = 10 ** Math.floor(Math.log10(least));
  const step = [1, 2, 5, 10].map((n) => n * size).find((s) => s >= least - 1e-9)!;
  const count = Math.ceil(Math.max(highest, 0.03) / step - 1e-9);
  return { top: count * step, ticks: Array.from({ length: count + 1 }, (_, i) => ({ at: i / count, name: `$${step < 1 ? (i * step).toFixed(2) : i * step}` })) };
}

/** One column for every day of the month, Claude below and X on top of it. Pressing one shows its details. */
function Chart({ month, days, picked, pick }: { month: string; days: Day[]; picked?: string; pick: (date: string) => void }) {
  const [shown, setShown] = useState<string>();
  const used = new Map(days.map((d) => [d.date, d.parts]));
  const [year, number] = month.split('-').map(Number) as [number, number];
  const dates = Array.from({ length: new Date(year, number, 0).getDate() }, (_, i) => `${month}-${String(i + 1).padStart(2, '0')}`);
  const { top, ticks } = scaleOf(Math.max(...days.map((d) => costOf(d.parts))));
  const height = (cost: number) => ({ height: `${(cost / top) * 100}%` });
  return (
    <div className="chart">
      <div className="ticks" aria-hidden="true">{ticks.map((t) => <span key={t.at} style={{ bottom: `${t.at * 100}%` }}><small>{t.name}</small></span>)}</div>
      <ul className="bars" onPointerLeave={() => setShown(undefined)}>
        {dates.map((date, i) => {
          const parts = used.get(date);
          const [claude, x] = [costOf(parts ?? [], 'claude'), costOf(parts ?? [], 'x')];
          return (
            <li key={date} aria-hidden={parts ? undefined : true}>
              {parts && (
                <button type="button" aria-pressed={picked === date} aria-label={`${dayName(date)}: ${price(claude + x)}, Claude ${price(claude)}, X ${price(x)}`}
                  onPointerEnter={() => setShown(date)} onFocus={() => setShown(date)} onBlur={() => setShown(undefined)} onClick={() => pick(date)}>
                  {x > 0 && <i className="x" style={height(x)} />}
                  {claude > 0 && <i className="claude" style={height(claude)} />}
                </button>
              )}
              {i % 7 === 0 && <small aria-hidden="true">{i + 1}</small>}
              {parts && shown === date && (
                <span aria-hidden="true" className={`tip${i < 10 ? ' first' : i > dates.length - 10 ? ' last' : ''}`}>
                  <span>{dayName(date)}</span>
                  <span><b>{price(claude)}</b> Claude</span>
                  <span><b>{price(x)}</b> X</span>
                </span>
              )}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function Details({ parts }: { parts: Part[] }) {
  const rows = new Map<string, Part>();
  for (const p of parts) {
    const row = rows.get(p.service + p.what);
    rows.set(p.service + p.what, row ? { ...row, count: row.count + p.count, cost: row.cost + p.cost } : p);
  }
  return (
    <table className="table">
      <thead><tr><th scope="col">What</th><th scope="col">How many</th><th scope="col">Cost</th></tr></thead>
      <tbody>
        {[...rows.values()].sort((a, b) => placeOf(a.what) - placeOf(b.what)).map((p) => (
          <tr key={p.service + p.what}>
            <th scope="row"><i className={`swatch ${p.service}`} />{names[placeOf(p.what)]?.[1] ?? p.what}<small>{p.service === 'x' ? 'X' : 'Claude'}</small></th>
            <td>{p.count.toLocaleString('en-US')}</td>
            <td>{price(p.cost)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
