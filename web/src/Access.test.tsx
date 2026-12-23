import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open } from './testing';

const admin = { email: 'admin@example.com', isAdministrator: true, isSignedIn: true };
const friend = { email: 'friend@example.com', since: '2026-11-27T10:00:00Z' };
const show = (path: string, me: object, people: object[] = [], answers: object = {}) =>
  open(path, { '/api/front': front([]), '/api/me': me, '/api/access': { administrator: 'admin@example.com', people }, ...answers });
const account = async () => {
  await userEvent.click(screen.getByRole('button', { name: 'Account' }));
  return screen.findByRole('menu', { name: 'Account' });
};

describe('the account menu', () => {
  test('shows who is signed in, and leads the administrator to the list and out', async () => {
    show('/', admin);
    const menu = await account();
    expect(within(menu).getByText('admin@example.com')).toBeTruthy();
    expect(within(menu).getByRole('menuitem', { name: 'Sign out' }).getAttribute('href')).toBe('/.auth/logout');
    await userEvent.click(within(menu).getByRole('menuitem', { name: 'Who has access' }));
    expect(await screen.findByRole('heading', { name: 'Who has access' })).toBeTruthy();
    expect(screen.queryByRole('menu')).toBeNull();
  });

  test('gives anyone else only the way out', async () => {
    show('/', { ...admin, email: 'friend@example.com', isAdministrator: false });
    const menu = await account();
    expect(within(menu).getAllByRole('menuitem').map((i) => i.textContent)).toEqual(['Sign out']);
  });

  test('says that nobody signs in on this computer', async () => {
    show('/', { ...admin, isSignedIn: false });
    const menu = await account();
    expect(within(menu).getByText(/Sign-in is off/)).toBeTruthy();
    expect(within(menu).queryByRole('menuitem', { name: 'Sign out' })).toBeNull();
  });

  test('closes with Escape', async () => {
    show('/', admin);
    await account();
    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('menu')).toBeNull();
  });
});

describe('who has access', () => {
  test('shows the administrator, who cannot be removed, and the approved people', async () => {
    show('/access', admin, [friend]);
    const list = await screen.findByRole('list', { name: 'People with access' });
    expect(within(list).getAllByRole('listitem').map((i) => i.textContent)).toEqual([
      expect.stringMatching(/admin@example\.com.*Administrator/), expect.stringMatching(/friend@example\.com.*27 Nov 2026/)]);
    expect(within(list).getAllByRole('button').map((b) => b.getAttribute('aria-label'))).toEqual(['Remove friend@example.com']);
  });

  test('an address is approved, the list follows and the field is empty again', async () => {
    const { server } = show('/access', admin, [], { 'POST /api/access': { added: true } });
    const field = await screen.findByRole('textbox', { name: 'Google account' });
    await userEvent.type(field, 'friend@example.com');
    server.answers['/api/access'] = { administrator: 'admin@example.com', people: [friend] };
    await userEvent.click(screen.getByRole('button', { name: 'Give access' }));
    expect(await screen.findByRole('button', { name: 'Remove friend@example.com' })).toBeTruthy();
    expect(server.sent).toEqual([{ method: 'POST', url: '/api/access', body: { email: 'friend@example.com' } }]);
    expect((field as HTMLInputElement).value).toBe('');
  });

  test('a refusal is explained and what was typed stays', async () => {
    show('/access', admin, [], { 'POST /api/access': () => Response.json({ error: 'That is not one email address.' }, { status: 422 }) });
    const field = await screen.findByRole('textbox', { name: 'Google account' });
    await userEvent.type(field, 'friend{Enter}');
    expect((await screen.findByRole('alert')).textContent).toBe('That is not one email address.');
    expect((field as HTMLInputElement).value).toBe('friend');
  });

  test('a person is removed with one press', async () => {
    const { server } = show('/access', admin, [{ ...friend, email: 'a+b@example.com' }]);
    const button = await screen.findByRole('button', { name: 'Remove a+b@example.com' });
    server.answers['/api/access'] = { administrator: 'admin@example.com', people: [] };
    await userEvent.click(button);
    await waitFor(() => expect(screen.queryByRole('button', { name: /Remove/ })).toBeNull());
    expect([server.sent[0]!.method, server.sent[0]!.url]).toEqual(['DELETE', '/api/access?email=a%2Bb%40example.com']);
  });

  test('is not for anyone else', async () => {
    show('/access', { ...admin, isAdministrator: false });
    expect(await screen.findByText(/Only the administrator/)).toBeTruthy();
    expect(screen.queryByRole('textbox')).toBeNull();
  });

  test('says when no administrator is set', async () => {
    show('/access', { email: null, isAdministrator: true, isSignedIn: false }, [], { '/api/access': { administrator: null, people: [] } });
    expect(await screen.findByText(/No administrator is set/)).toBeTruthy();
  });
});
