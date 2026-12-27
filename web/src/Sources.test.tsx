import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open } from './testing';

const channel = (id: string, more: object = {}) => ({
  id, kind: 'Feed', address: `https://${id}.example/feed`, title: `Channel ${id}`, state: 'Active', isMirror: false, isDigest: false, labels: [],
  lastPost: '2026-11-27T10:00:00Z', failures: 0, lastError: null, weight: null, received: 0, kept: 0, suggested: null, group: 'Recent', isUnusuallySilent: false, ...more,
});
const person = (id: string, channels: object[] = [], more: object = {}) => ({ id, name: id, handle: id, weight: null, channels, ...more });
const onX = (id: string) => channel(`${id}-x`, { kind: 'X', address: `https://x.com/${id}`, title: `${id} · X` });
const suggestion = (id: string, more: object = {}) => ({
  id, handle: 'one', kind: 'Bluesky', address: `https://${id}.example/`, title: `Found ${id}`, evidence: 'It has the same handle, which may be a coincidence.', isStrong: false,
  lastPost: '2026-11-20T10:00:00Z', isMirror: false, ...more,
});
const sources = (more: object = {}) => ({ people: [], others: [], suggestions: [], queued: 0, x: { hasToken: true, isLimitReached: false }, canUndo: null, ...more });

const show = (more: object = {}, answers: object = {}) => open('/sources', { '/api/front': front([]), '/api/sources': sources(more), ...answers });
const region = (name: string) => screen.findByRole('region', { name });
const list = () => region('Your sources');
const names = async () => within(await list()).queryAllByRole('link').map((l) => l.textContent);
const line = async (name: string) => within(await list()).getByRole('link', { name }).closest('li')!;
const more = async (name: string) => { await userEvent.click(within(await list()).getByRole('button', { name: `Change ${name}` })); return within(await line(name)); };

describe('the list', () => {
  const everything = {
    people: [person('zoe', [onX('zoe'), channel('b', { kind: 'Bluesky', lastPost: '2026-11-28T10:00:00Z', received: 4, kept: 1 })]), person('ann', [channel('m', { kind: 'Mastodon' }), channel('f')]), person('gone')],
    others: [channel('a', { title: 'Blog', received: 40, kept: 12 }), channel('s', { kind: 'Site', title: 'Site' }), channel('old', { title: 'Old', state: 'Archived' })],
  };

  test('has one line for each source and person, with the types and the last post', async () => {
    show(everything);
    expect(await names()).toEqual(['@ann', 'Blog', 'Site', '@zoe']);
    expect((await line('@zoe')).textContent).toMatch(/XBluesky.*28 Nov 2026 · 1 of 4 kept/);
    expect((await line('Blog')).textContent).toMatch(/Feed.*27 Nov 2026 · 12 of 40 kept/);
    expect(within(await list()).getByRole('link', { name: '@zoe' }).getAttribute('href')).toBe('https://x.com/zoe');
  });

  test.each([['All', 4, ['@ann', 'Blog', 'Site', '@zoe']], ['Feeds', 2, ['@ann', 'Blog']], ['Sites', 1, ['Site']], ['X', 1, ['@zoe']], ['Bluesky', 1, ['@zoe']], ['Mastodon', 1, ['@ann']], ['Not read', 2, ['@gone', 'Old']]])(
    'can show only %s', async (name, count, shown) => {
      show(everything);
      await userEvent.click(within(await list()).getByRole('button', { name: `${name}${count}` }));
      expect(await names()).toEqual(shown);
      expect(within(await list()).getByRole('button', { name: `${name}${count}` }).getAttribute('aria-pressed')).toBe('true');
    });

  test('always offers the main types, and others only when there are any', async () => {
    show({ others: [channel('a')] });
    expect(within(within(await list()).getByRole('group', { name: 'Show' })).getAllByRole('button').map((b) => b.textContent)).toEqual(['All1', 'Feeds1', 'Sites0', 'X0']);
  });

  test('can be searched, also by the places of a person', async () => {
    show(everything);
    await userEvent.type(within(await list()).getByRole('searchbox'), 'channel M');
    expect(await names()).toEqual(['@ann']);
  });

  test('says what is wrong with a source', async () => {
    show({ others: [channel('f', { failures: 3, lastError: 'The page was not found (404).' }), channel('u', { isUnusuallySilent: true }), channel('old', { isUnusuallySilent: true, group: 'Quiet' })] });
    expect((await line('Channel f')).textContent).toContain('404');
    expect((await line('Channel u')).textContent).toContain('Unusually silent');
    expect((await line('Channel old')).textContent).not.toContain('silent');
  });

  test('is not there without sources', async () => {
    show();
    await region('Add a source');
    expect(screen.queryByRole('region', { name: 'Your sources' })).toBeNull();
  });

  test('a page that cannot be loaded says so', async () => {
    show({}, { '/api/sources': () => new Response('', { status: 500 }) });
    expect(await screen.findByRole('alert')).toBeTruthy();
  });
});

describe('changing a source', () => {
  test('its buttons are there only when they are asked for', async () => {
    show({ others: [channel('a')] });
    expect(within(await list()).queryByRole('button', { name: 'Remove Channel a' })).toBeNull();
    expect((await more('Channel a')).getByRole('button', { name: 'Remove Channel a' })).toBeTruthy();
  });

  test('it can be removed', async () => {
    const { server } = show({ others: [channel('a')] });
    await userEvent.click((await more('Channel a')).getByRole('button', { name: 'Remove Channel a' }));
    expect(server.sent.map((s) => [s.method, s.url])).toEqual([['DELETE', '/api/sources/channels/a']]);
  });

  test('it can be renamed', async () => {
    const { server } = show({ others: [channel('a')] });
    const box = await more('Channel a');
    await userEvent.click(box.getByRole('button', { name: 'Rename Channel a' }));
    await userEvent.clear(box.getByLabelText('New name'));
    await userEvent.type(box.getByLabelText('New name'), 'Better{Enter}');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/channels/a', body: { title: 'Better' } });
  });

  test('it can be marked as a digest', async () => {
    const { server } = show({ others: [channel('a')] });
    await userEvent.click((await more('Channel a')).getByRole('checkbox', { name: 'Channel a is a digest' }));
    expect(server.sent[0]!.body).toEqual({ isDigest: true });
  });

  test('an archived one can be restored', async () => {
    const { server } = show({ others: [channel('a', { state: 'Archived' })] });
    await userEvent.click(within(await list()).getByRole('button', { name: 'Not read1' }));
    await userEvent.click(within(await list()).getByRole('button', { name: 'Restore Channel a' }));
    expect(server.sent[0]!.url).toBe('/api/sources/channels/a/restore');
  });
});

describe('changing a person', () => {
  const zoe = person('zoe', [onX('zoe'), channel('b', { kind: 'Bluesky', title: 'Zoe · Bluesky', isMirror: true })]);

  test('shows the places where they are read, and each can be removed', async () => {
    const { server } = show({ people: [zoe] });
    const box = await more('@zoe');
    const places = box.getByRole('list');
    expect(within(places).getAllByRole('listitem').map((l) => l.textContent)).toEqual([expect.stringMatching(/^BlueskyZoe · BlueskyUnofficial copy of X/)]);
    await userEvent.click(within(places).getByRole('button', { name: 'Remove Zoe · Bluesky' }));
    expect(server.sent[0]).toMatchObject({ method: 'DELETE', url: '/api/sources/channels/b' });
  });

  test('X can be switched off, and the person removed', async () => {
    const { server } = show({ people: [zoe] });
    const box = await more('@zoe');
    await userEvent.click(box.getByRole('checkbox', { name: 'Read @zoe on X itself' }));
    await userEvent.click(box.getByRole('button', { name: 'Stop following @zoe' }));
    expect(server.sent).toEqual([{ method: 'PUT', url: '/api/sources/people/zoe/x', body: { on: false } }, { method: 'DELETE', url: '/api/sources/people/zoe', body: {} }]);
  });

  test('someone who is read nowhere can be read on X', async () => {
    const { server } = show({ people: [person('gone')] });
    await userEvent.click(within(await list()).getByRole('button', { name: 'Not read1' }));
    await userEvent.click(within(await list()).getByRole('button', { name: 'Read @gone on X' }));
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/people/gone/x', body: { on: true } });
  });

  test.each([[{ followed: 1, toDecide: 2 }, /1 added\. 2 for you to decide/], [{ followed: 0, toDecide: 0 }, /Nothing new/]])('other places can be looked for with their site: %o', async (answer, said) => {
    const { server } = show({ people: [zoe] }, { 'POST /api/sources/people/zoe/resolve': answer });
    const box = await more('@zoe');
    await userEvent.type(box.getByLabelText('Site of @zoe'), 'zoe.example');
    await userEvent.click(box.getByRole('button', { name: 'Look for other places' }));
    expect(server.sent[0]!.body).toEqual({ site: 'zoe.example' });
    expect((await box.findByRole('status')).textContent).toMatch(said);
  });
});

describe('adding', () => {
  const found = (n: number, more: object = {}) => ({
    kind: 'Feed', handles: [], ignored: [], also: [], toDecide: 0,
    found: Array.from({ length: n }, (_, i) => ({ address: `https://a.example/${i}`, title: `Blog ${i}`, isFollowed: false, latest: [{ title: 'First post', published: '2026-11-27T10:00:00Z' }] })), ...more,
  });
  const people = (handles: string[], more: object = {}) => found(0, { kind: 'X', handles, ...more });
  const add = async (text: string, answer: unknown) => {
    const { server } = show({}, { 'POST /api/sources/add': answer });
    const box = within(await region('Add a source'));
    await userEvent.type(box.getByLabelText('Add a source'), text);
    await userEvent.click(box.getByRole('button', { name: 'Add' }));
    return { server, box };
  };

  test('one box takes everything, and says what it was and what it brings', async () => {
    const { server, box } = await add('a.example', found(1));
    const answer = await box.findByRole('status');
    expect(answer.textContent).toMatch(/Blog 0 FeedAdded.*First post/);
    expect(server.sent).toEqual([{ method: 'POST', url: '/api/sources/add', body: { text: 'a.example' } }]);
    expect((box.getByLabelText('Add a source') as HTMLTextAreaElement).value).toBe('');
  });

  test('Enter adds, and a pasted list keeps its lines', async () => {
    const { server } = show({}, { 'POST /api/sources/add': people(['one', 'two']) });
    const box = (await region('Add a source')).querySelector('textarea')!;
    await userEvent.click(box);
    await userEvent.paste('@one\n@two');
    await userEvent.keyboard('{Enter}');
    expect(server.sent[0]!.body).toEqual({ text: '@one\n@two' });
    expect((await screen.findByRole('status')).textContent).toMatch(/2 people were added.*next collections/);
  });

  test('of several feeds the reader chooses', async () => {
    const { server, box } = await add('a.example', found(2));
    await userEvent.click(await box.findByRole('button', { name: 'Add Blog 1' }));
    expect(server.sent[1]).toEqual({ method: 'POST', url: '/api/sources/channels', body: { kind: 'Feed', address: 'https://a.example/1', title: 'Blog 1' } });
    expect(await box.findByText('Added')).toBeTruthy();
    expect(box.getByRole('button', { name: 'Add Blog 0' })).toBeTruthy();
  });

  test('what is already followed says so', async () => {
    const one = found(1);
    const { box } = await add('a.example', { ...one, found: [{ ...one.found[0], isFollowed: true }] });
    expect(await box.findByText('Already followed')).toBeTruthy();
  });

  test('a person is shown with the other places that were found', async () => {
    const { box } = await add('@one', people(['one'], { also: [{ kind: 'Feed', address: 'https://one.example/feed', title: 'Their blog' }], toDecide: 1 }));
    expect((await box.findByRole('status')).textContent).toMatch(/@one was added.*Also found and added: Their blog \(Feed\).*One more place may be theirs/);
  });

  test.each([[people(['one']), /@one was added\. They were found nowhere else/], [people([]), /already follow them/], [people(['one', 'two'], { ignored: ['what?'] }), /Left out.*what\?/]])('other answers are plain: %#', async (answer, said) => {
    const { box } = await add('@one', answer);
    expect((await box.findByRole('status')).textContent).toMatch(said);
  });

  test('a reason is given when it cannot be added, and the text stays', async () => {
    const { box } = await add('a.example', () => Response.json({ error: 'The page was not found (404).' }, { status: 422 }));
    expect((await box.findByRole('alert')).textContent).toBe('The page was not found (404).');
    expect((box.getByLabelText('Add a source') as HTMLTextAreaElement).value).toBe('a.example');
  });
});

describe('notes above the list', () => {
  test('a missing token and a reached limit are said only when someone is read on X', async () => {
    const { unmount } = show({ people: [person('one', [onX('one')])], x: { hasToken: false, isLimitReached: true } });
    expect((await list()).textContent).toMatch(/needs your own token/);
    unmount();
    const second = show({ people: [person('one', [onX('one')])], x: { hasToken: true, isLimitReached: true } });
    expect((await list()).textContent).toMatch(/limit for X is reached/);
    second.unmount();
    show({ others: [channel('a')], x: { hasToken: false, isLimitReached: true } });
    expect((await list()).textContent).not.toMatch(/token|limit/);
  });

  test('people whose other places are still looked for are counted', async () => {
    show({ people: [person('one')], queued: 12 });
    expect((await list()).textContent).toMatch(/Other places of 12 people are looked for/);
  });
});

describe('for the reader to decide', () => {
  test('shows whose it may be, the evidence and the last post', async () => {
    show({ suggestions: [suggestion('a')] });
    const box = await region('For you to decide');
    expect(within(box).getByRole('listitem').textContent).toMatch(/Is this @one\? Found a.*same handle.*Last post 20 Nov 2026/);
    expect(within(box).getByRole('link', { name: 'Found a' }).getAttribute('href')).toBe('https://a.example/');
  });

  test.each([['Confirm Found a', 'confirm'], ['Reject Found a', 'reject']])('%s', async (button, action) => {
    const { server } = show({ suggestions: [suggestion('a')] });
    await userEvent.click(within(await region('For you to decide')).getByRole('button', { name: button }));
    expect(server.sent.map((s) => s.url)).toEqual([`/api/sources/suggestions/a/${action}`]);
  });

  test('a new address for a feed is worded as one, and shows no handle', async () => {
    show({ suggestions: [suggestion('a', { handle: '', replaces: 'c' })] });
    const box = await region('For you to decide');
    expect(box.textContent).not.toContain('@');
    expect(within(box).getByRole('button', { name: 'Confirm Found a' }).textContent).toBe('Use this address');
  });

  test('is not there when nothing waits', async () => {
    show();
    await region('Add a source');
    expect(screen.queryByRole('region', { name: 'For you to decide' })).toBeNull();
  });
});
