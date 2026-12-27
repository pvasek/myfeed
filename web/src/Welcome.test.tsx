import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open, tile, tuningBase } from './testing';

const me = { email: 'friend@example.com', isAdministrator: false, isSignedIn: true, isSetUp: false };
const x = { hasToken: false, isLimitReached: false };
const channel = (id: string) => ({ id, kind: 'Feed', address: `https://${id}.example/feed`, title: `Channel ${id}`, state: 'Active', isMirror: false, isDigest: false, labels: [], lastPost: null, failures: 0, lastError: null, weight: null, received: 0, kept: 0, suggested: null, group: 'Unknown', isUnusuallySilent: false });
const sources = (more: object = {}) => ({ people: [], others: [], suggestions: [], queued: 0, x, canUndo: null, ...more });
const show = (path = '/', answers: object = {}) =>
  open(path, { '/api/front': front([], { newest: null }), '/api/me': me, '/api/keys': { claude: null, x: null }, '/api/sources': sources(), '/api/tuning': tuningBase, ...answers });
const step = (name: string) => screen.findByRole('heading', { name, level: 1 });
const next = async (name: string) => userEvent.click(await screen.findByRole('link', { name }));

describe('a new person', () => {
  test('is led through the setup instead of an empty front page', async () => {
    show();
    expect(await step('Connect Claude')).toBeTruthy();
    expect(screen.queryByText(/no edition yet/i)).toBeNull();
    const steps = within(screen.getByRole('list', { name: 'Setup' })).getAllByRole('link');
    expect(steps.map((s) => s.textContent)).toEqual(['1Claude', '2Sources', '3Topics', '4X', '5Ready']);
    expect(steps.filter((s) => s.getAttribute('aria-current') === 'step').map((s) => s.textContent)).toEqual(['1Claude']);
  });

  test('can go through it without giving anything, and back', async () => {
    show();
    await next('Skip for now');
    await step('Choose your sources');
    await next('Skip for now');
    await step('Say what matters to you');
    await next('Skip for now');
    await step('Read people on X');
    await next('Back');
    await step('Say what matters to you');
  });

  test('saves a key, sees the limit, and goes on', async () => {
    const { server } = show('/', { 'POST /api/keys/claude': { saved: true } });
    await userEvent.type(await screen.findByLabelText('Claude API key'), 'sk-ant-api03-mine');
    server.answers['/api/keys'] = { claude: { ending: 'mine' }, x: null };
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('link', { name: 'Continue' })).toBeTruthy();
    expect(screen.getByLabelText('Monthly limit in dollars')).toBeTruthy();
  });

  test('adds sources and can take them back', async () => {
    const { server } = show('/welcome/sources', {
      'POST /api/sources/add': { kind: 'Feed', found: [{ address: 'https://a.example/feed', title: 'Channel a', isFollowed: false, latest: [] }], handles: [], ignored: [], also: [], toDecide: 0 },
    });
    await step('Choose your sources');
    const box = await screen.findByRole('textbox', { name: 'Add a source' });
    server.answers['/api/sources'] = sources({ others: [channel('a')] });
    await userEvent.type(box, 'a.example{Enter}');
    const list = await screen.findByRole('region', { name: 'Your sources' });
    expect(screen.getByRole('link', { name: 'Continue' })).toBeTruthy();
    await userEvent.click(within(list).getByRole('button', { name: 'Remove Channel a' }));
    expect(server.sent.at(-1)).toMatchObject({ method: 'DELETE', url: '/api/sources/channels/a' });
  });

  test('sees only the first of many sources', async () => {
    show('/welcome/sources', { '/api/sources': sources({ others: Array.from({ length: 30 }, (_, i) => channel(`c${i}`)) }) });
    const list = await screen.findByRole('region', { name: 'Your sources' });
    expect(within(list).getAllByRole('listitem').map((l) => l.querySelector('b')!.textContent)[0]).toBe('Channel c0');
    expect(within(list).getAllByRole('listitem').length).toBe(8);
    expect(list.textContent).toContain('and 22 more');
  });

  test('gives people on X only after the token', async () => {
    const { server } = show('/welcome/x', { 'POST /api/keys/x': { saved: true } });
    await step('Read people on X');
    expect(screen.queryByRole('region', { name: 'Add a source' })).toBeNull();
    await userEvent.type(await screen.findByLabelText('X bearer token'), 'token');
    server.answers['/api/keys'] = { claude: null, x: { ending: 'oken' } };
    server.answers['/api/sources'] = sources({ x: { ...x, hasToken: true } });
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('region', { name: 'Add a source' })).toBeTruthy();
    expect(await screen.findByLabelText(/Monthly limit for X/)).toBeTruthy();
  });

  test('sees at the end what is still missing', async () => {
    show('/welcome/ready', { '/api/sources': sources({ others: [channel('a'), channel('b')] }), '/api/tuning': { ...tuningBase, topics: [{ id: 't', name: 'Databases', weight: 'Normal' }] } });
    await step('Ready');
    expect(await screen.findByText(/a new one every day from 6:00/)).toBeTruthy();
    const list = await screen.findByRole('list', { name: 'What is set' });
    const rows = within(list).getAllByRole('listitem').map((l) => l.textContent);
    expect(rows).toEqual([
      expect.stringMatching(/^Claude.*No key yet/), expect.stringMatching(/^Sources.*2 sources/), expect.stringMatching(/^Topics.*1 topic/), expect.stringMatching(/^X.*Not used/)]);
    expect(within(list).getByRole('link', { name: 'Add a key' }).getAttribute('href')).toBe('/welcome');
    expect(await screen.findByRole('button', { name: 'Build now' })).toBeTruthy();
  });

  test('finishes, and then has the front page', async () => {
    const { server } = show('/welcome/ready');
    await step('Ready');
    await screen.findByRole('button', { name: 'Open your feed' });
    expect(screen.queryByRole('button', { name: 'Build now' })).toBeNull(); // nothing to read yet
    server.answers['/api/me'] = { ...me, isSetUp: true };
    await userEvent.click(await screen.findByRole('button', { name: 'Open your feed' }));
    expect(await screen.findByText(/no edition yet/i)).toBeTruthy();
    expect(server.sentTo('/api/me/setup').length).toBe(1);
    expect(window.location.pathname).toBe('/');
  });

  test('can build the first edition there and read it', async () => {
    const { server } = show('/welcome/ready', { '/api/sources': sources({ others: [channel('a')] }) });
    const button = await screen.findByRole('button', { name: 'Build now' });
    server.answers['/api/edition/build'] = { state: 'Running' };
    await userEvent.click(button);
    await screen.findByRole('button', { name: 'Building…' });
    server.answers['/api/edition/build'] = { state: 'Built' };
    server.answers['/api/front'] = front([tile('first')]);
    server.answers['/api/me'] = { ...me, isSetUp: true }; // because there is an edition
    await userEvent.click(await screen.findByRole('link', { name: 'Read it' }, { timeout: 4500 }));
    expect(await screen.findByRole('link', { name: 'Story first' })).toBeTruthy();
  }, 10000);

  test('can leave it for later', async () => {
    const { server } = show();
    await step('Connect Claude');
    server.answers['/api/me'] = { ...me, isSetUp: true };
    await userEvent.click(await screen.findByRole('button', { name: 'Set up later' }));
    expect(await screen.findByText(/no edition yet/i)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Go through the setup' }).getAttribute('href')).toBe('/welcome');
  });
});

test('nobody is stuck in the setup when something can’t be loaded', async () => {
  show('/', { '/api/keys': () => new Response('', { status: 500 }) });
  expect((await screen.findByRole('alert')).textContent).toMatch(/could not be loaded/);
  expect(screen.getByRole('button', { name: 'Set up later' })).toBeTruthy();
});

test('someone who is set up gets the front page, and can go through the setup again', async () => {
  show('/', { '/api/front': front([tile('a')]), '/api/me': { ...me, isSetUp: true } });
  await screen.findByRole('link', { name: 'Story a' });
  expect(screen.queryByText('Connect Claude')).toBeNull();
  await userEvent.click(screen.getByRole('button', { name: 'Account' }));
  await userEvent.click(await screen.findByRole('menuitem', { name: 'Settings' }));
  await userEvent.click(await screen.findByRole('link', { name: 'Go through the setup again' }));
  expect(await step('Connect Claude')).toBeTruthy();
});

describe('subscriptions of another reader', () => {
  const file = new File(['<opml/>'], 'feeds.opml', { type: 'text/xml' });

  test('are imported from a file', async () => {
    const { server } = show('/sources', { 'POST /api/sources/import': { added: 12, skipped: 1 } });
    await userEvent.upload(await screen.findByLabelText(/Import from another reader/), file);
    expect(await screen.findByText(/12 sources were added/)).toBeTruthy();
    expect(server.sent).toEqual([{ method: 'POST', url: '/api/sources/import', body: { text: '<opml/>' } }]);
  });

  test('nothing new and a wrong file are said', async () => {
    const { server } = show('/sources', { 'POST /api/sources/import': { added: 0, skipped: 0 } });
    const input = await screen.findByLabelText(/Import from another reader/);
    await userEvent.upload(input, file);
    expect(await screen.findByText(/Nothing new/)).toBeTruthy();
    server.answers['POST /api/sources/import'] = () => Response.json({ error: 'That is not an OPML file.' }, { status: 422 });
    await userEvent.upload(input, file);
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe('That is not an OPML file.'));
  });
});
