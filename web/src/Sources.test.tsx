import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open } from './testing';

const channel = (id: string, more: object = {}) => ({
  id, kind: 'Feed', address: `https://${id}.example/feed`, title: `Channel ${id}`, state: 'Active', isMirror: false, isDigest: false, labels: [],
  lastPost: '2026-11-27T10:00:00Z', failures: 0, lastError: null, weight: null, received: 0, kept: 0, suggested: null, group: 'Recent', isUnusuallySilent: false, ...more,
});
const person = (id: string, channels: object[] = [], more: object = {}) => ({ id, name: `Person ${id}`, handle: id, isCovered: channels.length > 0, weight: null, channels, ...more });
const suggestion = (id: string, more: object = {}) => ({
  id, handle: 'one', kind: 'Feed', address: `https://${id}.example/feed`, title: `Found ${id}`, evidence: 'The feed of the site you gave.', isStrong: true,
  lastPost: '2026-11-20T10:00:00Z', isActive: true, isMirror: false, ...more,
});
const sources = (more: object = {}) => ({ people: [], others: [], suggestions: [], queued: 0, nitter: false, x: { handles: [], monthlyLimit: 20, perDay: 10, spent: 0, hasToken: true }, covered: 0, notCovered: 0, canUndoArchive: false, ...more });

const show = (more: object = {}, answers: object = {}) => open('/sources', { '/api/front': front([]), '/api/sources': sources(more), ...answers });
const region = (name: RegExp) => screen.findByRole('region', { name });

describe('what is followed', () => {
  test('people are listed with their channels, the network and the last post', async () => {
    show({ people: [person('one', [channel('a', { kind: 'Bluesky', title: 'One · Bluesky' })])], covered: 1 });
    const people = await region(/People/);
    expect(within(people).getByText('Person one')).toBeTruthy();
    expect(within(people).getByRole('link', { name: /One · Bluesky/ }).getAttribute('href')).toBe('https://a.example/feed');
    expect(within(people).getByText(/27 Nov/)).toBeTruthy();
  });

  test('people who are not covered are marked and counted', async () => {
    show({ people: [person('one', [channel('a')]), person('two')], covered: 1, notCovered: 1 });
    const people = await region(/People/);
    expect(within(people).getByText(/1 covered, 1 not covered/)).toBeTruthy();
    expect(within(people).getByText('Person two').closest('li')!.textContent).toContain('Not covered');
    expect(within(people).getByText('Person one').closest('li')!.textContent).not.toContain('Not covered');
  });

  test('only those not covered can be shown', async () => {
    show({ people: [person('one', [channel('a')]), person('two')], covered: 1, notCovered: 1 });
    const people = await region(/People/);
    await userEvent.click(within(people).getByRole('button', { name: /Only not covered/ }));
    expect(within(people).queryByText('Person one')).toBeNull();
    expect(within(people).getByText('Person two')).toBeTruthy();
  });

  test('mirrors, dormant and failing channels say so', async () => {
    show({ others: [channel('m', { isMirror: true }), channel('d', { state: 'Dormant' }), channel('f', { failures: 3, lastError: 'The page was not found (404).' })] });
    const others = await region(/Other sources/);
    expect(within(others).getByText('Channel m').closest('li')!.textContent).toContain('Unofficial mirror');
    expect(within(others).getByText('Channel d').closest('li')!.textContent).toContain('Dormant');
    expect(within(others).getByText('Channel f').closest('li')!.textContent).toContain('404');
  });

  test('a source can be removed', async () => {
    const { server } = show({ others: [channel('a')] });
    const others = await region(/Other sources/);
    await userEvent.click(within(others).getByRole('button', { name: 'Remove Channel a' }));
    expect(server.sent.map((s) => [s.method, s.url])).toEqual([['DELETE', '/api/sources/channels/a']]);
  });

  test('a source can be renamed', async () => {
    const { server } = show({ others: [channel('a')] });
    const others = await region(/Other sources/);
    await userEvent.click(within(others).getByRole('button', { name: 'Rename Channel a' }));
    const box = within(others).getByLabelText('New name');
    await userEvent.clear(box);
    await userEvent.type(box, 'Better{Enter}');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/channels/a', body: { title: 'Better' } });
  });

  test('a source can be marked as a digest', async () => {
    const { server } = show({ others: [channel('a')] });
    const others = await region(/Other sources/);
    await userEvent.click(within(others).getByRole('checkbox', { name: 'Channel a is a digest' }));
    expect(server.sent[0]!.body).toEqual({ isDigest: true });
  });

  test('a page that cannot be loaded says so', async () => {
    show({}, { '/api/sources': () => new Response('', { status: 500 }) });
    expect(await screen.findByRole('alert')).toBeTruthy();
  });
});

describe('adding', () => {
  const found = { feeds: [{ address: 'https://a.example/feed', title: 'The blog', isFollowed: false, latest: [{ title: 'First post', published: '2026-11-27T10:00:00Z' }] }] };
  const look = async (kind: string, address: string) => {
    const add = await region(/Add a source/);
    await userEvent.click(within(add).getByRole('tab', { name: kind }));
    await userEvent.type(within(add).getByRole('textbox'), address);
    await userEvent.click(within(add).getByRole('button', { name: 'Look' }));
    return add;
  };

  test.each([['Feed or site', 'Feed'], ['Site without a feed', 'Site'], ['Bluesky', 'Bluesky'], ['Mastodon', 'Mastodon']])('%s is previewed before it is added', async (tab, kind) => {
    const { server } = show({}, { 'POST /api/sources/preview': found });
    const add = await look(tab, 'a.example');
    expect(server.sent[0]!.body).toEqual({ kind, address: 'a.example' });
    expect(await within(add).findByText('The blog')).toBeTruthy();
    expect(within(add).getByText(/First post/)).toBeTruthy();

    await userEvent.click(within(add).getByRole('button', { name: 'Add The blog' }));
    expect(server.sent[1]!.body).toEqual({ kind, address: 'https://a.example/feed', title: 'The blog' });
    expect(await within(add).findByText('Added')).toBeTruthy();
  });

  test('what is already followed says so', async () => {
    show({}, { 'POST /api/sources/preview': { feeds: [{ ...found.feeds[0], isFollowed: true }] } });
    const add = await look('Feed or site', 'a.example');
    expect(await within(add).findByText('Already followed')).toBeTruthy();
    expect(within(add).queryByRole('button', { name: /Add The blog/ })).toBeNull();
  });

  test('a reason is given when it cannot be read', async () => {
    show({}, { 'POST /api/sources/preview': () => Response.json({ error: 'The page was not found (404).' }, { status: 422 }) });
    await look('Feed or site', 'a.example');
    expect((await screen.findByRole('alert')).textContent).toContain('404');
  });

  test('a site without a feed points to the other way', async () => {
    show({}, { 'POST /api/sources/preview': { feeds: [] } });
    const add = await look('Feed or site', 'a.example');
    expect(await within(add).findByText(/No feed was found.*Site without a feed/)).toBeTruthy();
  });

  test('one X handle is looked up at once', async () => {
    const { server } = show({}, { 'POST /api/sources/people': { added: 1, queued: 0, found: 2 } });
    const add = await look('X handles', '@one');
    expect(server.sent[0]!.body).toEqual({ text: '@one' });
    expect(await within(add).findByText(/2 suggestions/)).toBeTruthy();
  });

  test('a site can be given with a handle', async () => {
    const { server } = show({}, { 'POST /api/sources/people': { added: 1, queued: 0, found: 0 } });
    const add = await region(/Add a source/);
    await userEvent.click(within(add).getByRole('tab', { name: 'X handles' }));
    await userEvent.type(within(add).getByLabelText(/X handles/), '@one');
    await userEvent.type(within(add).getByLabelText(/Their site/), 'one.example');
    await userEvent.click(within(add).getByRole('button', { name: 'Look' }));
    expect(server.sent[0]!.body).toEqual({ text: '@one', site: 'one.example' });
  });

  test('many handles wait, and the page says so', async () => {
    show({}, { 'POST /api/sources/people': { added: 30, queued: 30, found: 0 } });
    const add = await look('X handles', 'one two');
    expect(await within(add).findByText(/30 people were added.*looked up in the next collections/)).toBeTruthy();
  });

  test('progress of the queue is shown', async () => {
    show({ queued: 12 });
    expect(await screen.findByText(/12 handles are waiting to be looked up/)).toBeTruthy();
  });
});

describe('suggestions', () => {
  test('show what was found, the evidence and the last post', async () => {
    show({ suggestions: [suggestion('a'), suggestion('b', { isStrong: false, isMirror: true, evidence: 'An unofficial mirror.', isActive: false, lastPost: '2023-05-01T10:00:00Z' })] });
    const list = await region(/Suggestions/);
    const [a, b] = within(list).getAllByRole('listitem');
    expect(a!.textContent).toMatch(/@one.*Found a.*The feed of the site you gave.*20 Nov 2026/s);
    expect(a!.textContent).toContain('Strong evidence');
    expect(b!.textContent).toMatch(/Weak evidence/);
    expect(b!.textContent).toMatch(/Unofficial mirror.*Dormant.*1 May 2023/s);
    expect(within(a!).getByRole('link', { name: 'Found a' }).getAttribute('href')).toBe('https://a.example/feed');
  });

  test.each([['Confirm Found a', 'confirm'], ['Reject Found a', 'reject']])('%s', async (button, action) => {
    const { server } = show({ suggestions: [suggestion('a')] });
    await userEvent.click(within(await region(/Suggestions/)).getByRole('button', { name: button }));
    expect(server.sent.map((s) => s.url)).toEqual([`/api/sources/suggestions/a/${action}`]);
  });

  test('a new address for a feed is worded as one, and shows no handle', async () => {
    const { server } = show({ suggestions: [suggestion('a', { handle: '', replaces: 'c' })] });
    const list = await region(/Suggestions/);
    expect(list.textContent).not.toContain('@');
    await userEvent.click(within(list).getByRole('button', { name: 'Confirm Found a' }));
    expect(within(list).getByRole('button', { name: 'Confirm Found a' }).textContent).toBe('Use this address');
    expect(server.sent[0]!.url).toBe('/api/sources/suggestions/a/confirm');
  });

  test('there is no list without suggestions', async () => {
    show();
    await region(/Add a source/);
    expect(screen.queryByRole('region', { name: /Suggestions/ })).toBeNull();
  });

  test('someone not covered can be looked for again', async () => {
    const { server } = show({ people: [person('two')], notCovered: 1 }, { 'POST /api/sources/people/two/resolve': { found: 0 } });
    await userEvent.click(within(await region(/People/)).getByRole('button', { name: 'Look for Person two' }));
    expect(server.sent[0]!.url).toBe('/api/sources/people/two/resolve');
  });
});

describe('Read on X', () => {
  const x = { handles: ['one', 'two'], monthlyLimit: 20, perDay: 10, spent: 1.5, hasToken: true };

  test('are listed with what they cost, and the list can be changed', async () => {
    const { server } = show({ x });
    const box = await region(/Read on X/);
    const list = within(box).getByLabelText('Handles') as HTMLTextAreaElement;
    expect(list.value).toBe('@one\n@two');
    expect(box.textContent).toMatch(/\$1\.50 spent/);
    expect(box.textContent).not.toMatch(/not set|limit is reached/);
    await userEvent.type(list, '{enter}@three');
    await userEvent.click(within(box).getByRole('button', { name: 'Save' }));
    expect(server.sent[0]).toEqual({ method: 'POST', url: '/api/sources/x', body: { text: '@one\n@two\n@three' } });
  });

  test('words that are no handles are named, also after the page is read again', async () => {
    show({ x }, { 'POST /api/sources/x': { ignored: ['what?'] } });
    const box = await region(/Read on X/);
    await userEvent.click(within(box).getByRole('button', { name: 'Save' }));
    expect((await within(box).findByRole('alert')).textContent).toContain('what?');
  });

  test('the limits can be changed', async () => {
    const { server } = show({ x });
    const limit = within(await region(/Read on X/)).getByLabelText(/Monthly limit/);
    await userEvent.clear(limit);
    await userEvent.type(limit, '5{enter}');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/x/limit', body: { value: 5 } });
  });

  test('a missing token and a reached limit are said', async () => {
    show({ x: { ...x, spent: 19.99, hasToken: false } });
    const box = await region(/Read on X/);
    expect(box.textContent).toMatch(/not set/);
    expect(box.textContent).toMatch(/limit is reached/);
  });

  test('someone read on X has no buttons that only stored sources have', async () => {
    show({ people: [person('one', [channel('a', { kind: 'X' })])], covered: 1 });
    expect(within(await region(/^People$/)).queryByRole('button', { name: 'Remove Channel a' })).toBeNull();
  });
});

describe('Nitter', () => {
  test('is off, and the switch explains the risks', async () => {
    show({ notCovered: 5 });
    const box = await region(/Nitter/);
    expect((within(box).getByRole('checkbox') as HTMLInputElement).checked).toBe(false);
    expect(box.textContent).toMatch(/volunteers/);
    expect(box.textContent).toMatch(/outside X’s terms/);
    expect(box.textContent).toMatch(/5 people/);
  });

  test('can be switched on', async () => {
    const { server } = show();
    await userEvent.click(within(await region(/Nitter/)).getByRole('checkbox'));
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/nitter', body: { on: true } });
  });
});
