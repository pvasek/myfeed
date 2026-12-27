import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open } from './testing';
import { scaleOf } from './UsagePage';

const me = { email: 'a@example.com', isAdministrator: false, isSignedIn: true, isSetUp: true };
const part = (service: string, what: string, count: number, cost: number) => ({ service, what, count, cost });
const usage = (more: object = {}) => ({
  month: '2025-12', earlier: '2025-11', daysKnown: 9,
  claude: { spent: 3, limit: 20, expected: 8.5, limitOn: null }, x: { spent: 1.5, limit: 10, expected: 4, limitOn: null },
  days: [
    { date: '2025-12-20', parts: [part('claude', 'summary', 12, 0.002), part('claude', 'explain', 4, 1), part('x', 'posts', 1100, 1)] },
    { date: '2025-12-21', parts: [part('claude', 'explain', 6, 2), part('x', 'posts', 100, 0.5)] },
  ], ...more,
});
const show = (data: object = usage(), path = '/usage') => open(path, { '/api/front': front([]), '/api/me': me, [`/api${path}`]: data });
const region = (name: string) => screen.findByRole('region', { name });
const rows = async (name: string) => within(await region(name)).getAllByRole('row').slice(1).map((r) => [...r.children].map((c) => c.textContent));

test('is in the account menu', async () => {
  open('/', { '/api/front': front([]), '/api/me': me, '/api/usage': usage() });
  await userEvent.click(screen.getByRole('button', { name: 'Account' }));
  await userEvent.click(await screen.findByRole('menuitem', { name: 'Usage' }));
  expect(await screen.findByRole('heading', { level: 1, name: 'Usage' })).toBeTruthy();
});

test('tells what the month will probably cost, together and for each', async () => {
  show();
  const total = await region('Total');
  expect(within(total).getByRole('heading').textContent).toBe('Expected for December 2025');
  expect(total.textContent).toContain('$12.50$4.50 used so far');
  expect(within(total).getAllByRole('listitem').map((i) => i.textContent)).toEqual(['Claude$3.00 used, $8.50 expected, limit $20', 'X$1.50 used, $4.00 expected, limit $10']);
  expect(total.textContent).toContain('Goes by the average of the last 9 days');
});

test.each([[0, /only today is known/], [1, /rough guess, from the last day\./], [3, /rough guess, from the last 3 days/]])('says how sure that is after %i days', async (daysKnown, text) => {
  show(usage({ daysKnown }));
  expect((await region('Total')).textContent).toMatch(text);
});

test('warns of a limit that is near or reached', async () => {
  show(usage({ claude: { spent: 15, limit: 20, expected: 20, limitOn: '2025-12-28' }, x: { spent: 10, limit: 10, expected: 10, limitOn: null } }));
  const total = await region('Total');
  expect(within(total).getByText(/Would reach the limit around 28 Dec/)).toBeTruthy();
  expect(within(total).getByText(/The limit is reached/)).toBeTruthy();
});

test('lists what was made and downloaded in the month, and on a day that is chosen', async () => {
  show();
  expect(await rows('Details')).toEqual([['Posts downloadedX', '1,200', '$1.50'], ['Short summaries writtenClaude', '12', 'under $0.01'], ['Full summaries writtenClaude', '10', '$3.00']]);

  await userEvent.click(screen.getByRole('button', { name: 'Sunday 21 December: $2.50, Claude $2.00, X $0.50' }));
  expect(within(await region('Details')).getByRole('heading').textContent).toBe('Sunday 21 December');
  expect(await rows('Details')).toEqual([['Posts downloadedX', '100', '$0.50'], ['Full summaries writtenClaude', '6', '$2.00']]);

  await userEvent.click(screen.getByRole('button', { name: 'Show the whole month' }));
  expect((await rows('Details')).length).toBe(3);
});

test('has a column for every day with use, and the same as a table', async () => {
  show();
  const chart = await region('By day');
  expect(within(chart).getAllByRole('button', { name: /December/ }).length).toBe(2);
  expect((await rows('By day'))[0]).toEqual(['20 Dec', '$1.00', '$1.00', '$2.00']);
});

test('a past month has its total only, and leads back', async () => {
  const over = (spent: number) => ({ spent, limit: null, expected: null, limitOn: null });
  show(usage({ month: '2025-11', earlier: null, claude: over(2), x: over(0) }), '/usage/2025-11');
  const total = await region('Total');
  expect(within(total).getByRole('heading').textContent).toBe('Used in November 2025');
  expect(total.textContent).not.toMatch(/expected|limit/);
  expect(screen.getByRole('link', { name: 'This month' }).getAttribute('href')).toBe('/usage');
});

test('explains an empty month and one that does not exist', async () => {
  const { unmount } = show(usage({ days: [], claude: { spent: 0, limit: 20, expected: 0, limitOn: null }, x: { spent: 0, limit: 10, expected: 0, limitOn: null } }));
  expect(await screen.findByText('Nothing was used in this month yet.')).toBeTruthy();
  unmount();
  open('/usage/nothing', { '/api/front': front([]), '/api/me': me });
  expect(await screen.findByText(/There is no such month/)).toBeTruthy();
});

test.each([[0.01, '$0.03'], [0.55, '$0.60'], [1.98, '$2'], [4.2, '$6'], [37, '$40']])('the scale for %d ends at %s', (highest, last) => {
  const { ticks, top } = scaleOf(highest);
  expect(ticks.at(-1)!.name).toBe(last);
  expect(top).toBeGreaterThanOrEqual(highest);
  expect(ticks.length).toBeLessThanOrEqual(5);
});
