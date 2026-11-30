import { render, screen, within } from '@testing-library/react';
import { ItemsPage as App } from './ItemsPage';

const serve = (answers: Record<string, unknown>) =>
  vi.stubGlobal('fetch', async (url: string) => Response.json(answers[url] ?? (url === '/api/spending' ? spending : null)));

const spending = { month: '2026-11', total: 1.5, limit: 20, limitReached: false, steps: [{ step: 'screen', calls: 30, cost: 1.5 }] };

const status = { lastRun: { finished: '2026-11-28T06:00:00Z', newItems: 12, channels: 40, failed: 2 }, failing: [] as unknown[] };
const item = (title: string, link: string | null = 'https://example.com/x') =>
  ({ id: title, title, link, excerpt: '', source: 'Example', published: '2026-11-28T06:00:00Z' });

test('shows when the last collection finished', async () => {
  serve({ '/api/status': status, '/api/items': { days: [], leftOut: [] } });
  render(<App />);
  expect(await screen.findByText(/12 new items/)).toBeTruthy();
});

test('says so when nothing has been collected yet', async () => {
  serve({ '/api/status': { lastRun: null, failing: [] }, '/api/items': { days: [], leftOut: [] } });
  render(<App />);
  expect(await screen.findByText(/Nothing has been collected yet/)).toBeTruthy();
});

test('lists items under their day, linking to the original', async () => {
  serve({ '/api/status': status, '/api/items': { leftOut: [], days: [{ date: '2026-11-28', items: [item('First')] }, { date: '2026-11-27', items: [item('Second')] }] } });
  render(<App />);
  const day = await screen.findByRole('region', { name: /28 November/ });
  expect(within(day).getByRole('link', { name: 'First' }).getAttribute('href')).toBe('https://example.com/x');
  expect(within(day).getByText(/Example/)).toBeTruthy();
  expect(within(day).queryByText('Second')).toBeNull();
});

test('shows markup in a title as text', async () => {
  serve({ '/api/status': status, '/api/items': { leftOut: [], days: [{ date: '2026-11-28', items: [item('<img src=x>')] }] } });
  render(<App />);
  expect(await screen.findByText('<img src=x>')).toBeTruthy();
});

test('an item without a link is shown without one', async () => {
  serve({ '/api/status': status, '/api/items': { leftOut: [], days: [{ date: '2026-11-28', items: [item('No link', null)] }] } });
  render(<App />);
  expect(await screen.findByText('No link')).toBeTruthy();
  expect(screen.queryByRole('link', { name: 'No link' })).toBeNull();
});

test('offers sign-out', async () => {
  serve({ '/api/status': status, '/api/items': { days: [], leftOut: [] } });
  render(<App />);
  expect((await screen.findByRole('link', { name: 'Sign out' })).getAttribute('href')).toBe('/.auth/logout');
});

test('lists failing channels with their reason', async () => {
  const failing = [{ title: 'Broken blog', address: 'https://b.example/feed', reason: 'The page was not found (404).', failures: 9, lastSuccess: null }];
  serve({ '/api/status': { ...status, failing }, '/api/items': { days: [], leftOut: [] } });
  render(<App />);
  const list = await screen.findByRole('region', { name: /failing/i });
  expect(within(list).getByText('Broken blog')).toBeTruthy();
  expect(within(list).getByText(/not found \(404\)/)).toBeTruthy();
});

test('an empty list explains itself', async () => {
  serve({ '/api/status': status, '/api/items': { days: [], leftOut: [] } });
  render(<App />);
  expect(await screen.findByText(/No new items in the last seven days/)).toBeTruthy();
});

test('a failing server is explained instead of an empty page', async () => {
  vi.stubGlobal('fetch', async () => new Response('', { status: 500 }));
  render(<App />);
  expect(await screen.findByRole('alert')).toBeTruthy();
});

test('lists left out items with the reason', async () => {
  serve({ '/api/status': status, '/api/items': { days: [], leftOut: [{ ...item('An ad'), reason: 'Marketing' }] } });
  render(<App />);
  const list = await screen.findByRole('region', { name: /left out/i });
  expect(within(list).getByText('An ad')).toBeTruthy();
  expect(within(list).getByText(/Marketing/)).toBeTruthy();
});

test('shows what Claude has cost this month by step', async () => {
  serve({ '/api/status': status, '/api/items': { days: [], leftOut: [] } });
  render(<App />);
  const list = await screen.findByRole('region', { name: /Claude this month/i });
  expect(within(list).getByText(/\$1\.50 of \$20/)).toBeTruthy();
  expect(within(list).getByText(/Screening/)).toBeTruthy();
});

test('says so when the spending limit is reached', async () => {
  serve({ '/api/status': status, '/api/items': { days: [], leftOut: [] }, '/api/spending': { ...spending, total: 20.1, limitReached: true } });
  render(<App />);
  expect(await screen.findByText(/spending limit for Claude has been reached/)).toBeTruthy();
});
