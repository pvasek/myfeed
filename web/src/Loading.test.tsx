import { act, screen, waitFor } from '@testing-library/react';
import { front, open, tile } from './testing';

const never = () => new Promise(() => {});
const me = { email: 'a@example.com', isAdministrator: true, isSignedIn: true, isSetUp: true };

test('the front page says that it is loading until the stories are there', async () => {
  let answerMe!: (value: unknown) => void;
  let answerFront!: (value: unknown) => void;
  open('/', { '/api/me': () => new Promise((r) => { answerMe = r; }), '/api/front': () => new Promise((r) => { answerFront = r; }) });
  expect(screen.getByRole('status').textContent).toBe('Loading your feed…');
  await act(async () => answerMe(me));
  expect(screen.getByRole('status').textContent).toBe('Loading your feed…');
  await act(async () => answerFront(front([tile('a')])));
  expect(await screen.findByRole('link', { name: 'Story a' })).toBeTruthy();
  expect(screen.queryByRole('status')).toBeNull();
});

test('a failed load takes the place of the loading sign', async () => {
  open('/', { '/api/me': me, '/api/front': () => new Response('', { status: 500 }) });
  expect((await screen.findByRole('alert')).textContent).toMatch(/could not be loaded/);
  expect(screen.queryByRole('status')).toBeNull();
});

test.each([
  ['/saved', '/api/saved'], ['/read', '/api/read-stories'], ['/items', '/api/items'], ['/day/2026-11-28', '/api/days/2026-11-28'],
  ['/sources', '/api/sources'], ['/settings', '/api/keys'], ['/usage', '/api/usage'], ['/access', '/api/me'], ['/welcome', '/api/keys'],
])('%s says that it is loading', async (page, url) => {
  open(page, { '/api/me': me, [url]: never });
  await waitFor(() => expect(screen.getAllByRole('status').some((s) => s.textContent === 'Loading…')).toBe(true));
});
