import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open, tile, xBase } from './testing';

const me = { email: 'friend@example.com', isAdministrator: false, isSignedIn: true };
const show = (keys: object, answers: object = {}) => open('/settings', { '/api/front': front([]), '/api/me': me, '/api/keys': { claude: null, x: null, ...keys }, ...answers });
const claude = () => screen.findByRole('region', { name: 'Claude' });
const x = () => screen.findByRole('region', { name: 'X' });

describe('settings', () => {
  test('are in the account menu of everyone', async () => {
    open('/', { '/api/front': front([]), '/api/me': me, '/api/keys': { claude: null, x: null } });
    await userEvent.click(screen.getByRole('button', { name: 'Account' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Settings' }));
    expect(await screen.findByRole('heading', { name: 'Settings', level: 1 })).toBeTruthy();
  });

  test('say which keys are saved, by their ends only', async () => {
    show({ claude: { ending: '1234' } });
    expect(within(await claude()).getByText(/ends in 1234/)).toBeTruthy();
    expect(within(await claude()).getByRole('button', { name: 'Remove the Claude key' })).toBeTruthy();
    expect(within(await x()).getByText(/No token yet/)).toBeTruthy();
    expect(within(await x()).queryByRole('button', { name: /Remove/ })).toBeNull();
  });

  test('a key is saved, hidden while typing, and the field is empty again', async () => {
    const { server } = show({}, { 'POST /api/keys/claude': { saved: true } });
    const field = within(await claude()).getByLabelText('Claude API key') as HTMLInputElement;
    expect([field.type, field.autocomplete]).toEqual(['password', 'off']);
    await userEvent.type(field, 'sk-ant-api03-mine');
    server.answers['/api/keys'] = { claude: { ending: 'mine' }, x: null };
    await userEvent.click(within(await claude()).getByRole('button', { name: 'Save' }));
    expect(await within(await claude()).findByText(/ends in mine/)).toBeTruthy();
    expect(server.sent).toEqual([{ method: 'POST', url: '/api/keys/claude', body: { key: 'sk-ant-api03-mine' } }]);
    expect(field.value).toBe('');
  });

  test('a refusal is shown at the key it is about', async () => {
    show({}, { 'POST /api/keys/x': () => Response.json({ error: 'That is not a bearer token from X.' }, { status: 422 }) });
    await userEvent.type(within(await x()).getByLabelText('X bearer token'), 'short{Enter}');
    expect((await within(await x()).findByRole('alert')).textContent).toBe('That is not a bearer token from X.');
    expect(within(await claude()).queryByRole('alert')).toBeNull();
  });

  test('a key is removed', async () => {
    const { server } = show({ x: { ending: '5678' } });
    const button = within(await x()).getByRole('button', { name: 'Remove the X token' });
    server.answers['/api/keys'] = { claude: null, x: null };
    await userEvent.click(button);
    await waitFor(async () => expect(within(await x()).queryByText(/ends in/)).toBeNull());
    expect([server.sent[0]!.method, server.sent[0]!.url]).toEqual(['DELETE', '/api/keys/x']);
  });
});

describe('what X may cost', () => {
  test('is shown with what was spent, and can be changed', async () => {
    const { server } = show({}, { '/api/sources/x': { ...xBase, people: 2, spent: 1.5 } });
    const limit = await within(await x()).findByLabelText(/Monthly limit for X/);
    expect((await x()).textContent).toMatch(/2 people read on X, and about \$1\.50 spent/);
    expect((await x()).textContent).not.toMatch(/limit is reached/);
    await userEvent.clear(limit);
    await userEvent.type(limit, '5{Enter}');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/x/limit', body: { value: 5 } });
  });

  test('says when the limit is reached', async () => {
    show({}, { '/api/sources/x': { ...xBase, people: 1, isLimitReached: true } });
    expect(await within(await x()).findByText(/limit is reached/)).toBeTruthy();
    expect((await x()).textContent).toMatch(/1 person read on X/);
  });

  test('Nitter is off, explains the risks, and can be switched on', async () => {
    const { server } = show({});
    const nitter = await within(await x()).findByRole('checkbox', { name: /Nitter/ }) as HTMLInputElement;
    expect(nitter.checked).toBe(false);
    expect((await x()).textContent).toMatch(/volunteers.*outside X’s terms/);
    await userEvent.click(nitter);
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/nitter', body: { on: true } });
  });
});

describe('without a Claude key', () => {
  test('the front page says what is missing and leads to the settings', async () => {
    open('/', { '/api/front': front([tile('a')]), '/api/keys': { claude: null, x: null } });
    const notice = (await screen.findByText(/Claude doesn’t sort or summarize/)).closest('p')!;
    expect(within(notice).getByRole('link', { name: 'Settings' }).getAttribute('href')).toBe('/settings');
  });

  test('with one, nothing is said', async () => {
    open('/', { '/api/front': front([tile('a')]), '/api/keys': { claude: { ending: '1234' }, x: null } });
    await screen.findByRole('link', { name: 'Story a' });
    expect(screen.queryByText(/Claude doesn’t sort/)).toBeNull();
  });
});
