import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open, story, tile } from './testing';

beforeEach(() => sessionStorage.clear());

const tileOf = async (name: string) => (await screen.findByRole('link', { name })).closest('article')!;

describe('tiles', () => {
  test('show title, subtitle, topic and outlet, in order', async () => {
    open('/', { '/api/front': front([tile('a'), tile('b'), tile('c'), tile('d')]) });
    const titles = (await screen.findAllByRole('article')).map((a) => within(a).getByRole('heading').textContent);
    expect(titles).toEqual(['Story a', 'Story b', 'Story c', 'Story d']);
    const a = await tileOf('Story a');
    expect(within(a).getByText('Subtitle of a')).toBeTruthy();
    expect(within(a).getByText('AI')).toBeTruthy();
    expect(within(a).getByText(/Example/)).toBeTruthy();
  });

  test('the fourth and fifth story fill the space under the lead, and the order stays', async () => {
    open('/', { '/api/front': front(['a', 'b', 'c', 'd', 'e', 'f'].map((id) => tile(id))) });
    const top = await screen.findByRole('region', { name: 'Top stories' });
    const under = within(top).getByTestId('under-lead');
    expect(within(under).getAllByRole('heading').map((h) => h.textContent)).toEqual(['Story d', 'Story e']);
    expect(within(top).getAllByRole('heading').map((h) => h.textContent)).toEqual(['a', 'b', 'c', 'd', 'e'].map((id) => `Story ${id}`));
    expect(within(screen.getByRole('region', { name: 'More stories' })).getAllByRole('heading').map((h) => h.textContent)).toEqual(['Story f']);
  });

  test('show the number of posts only for a story with several', async () => {
    open('/', { '/api/front': front([tile('a', { posts: 4 }), tile('b')]) });
    expect(within(await tileOf('Story a')).getByText('4 posts')).toBeTruthy();
    expect(within(await tileOf('Story b')).queryByText(/post/)).toBeNull();
  });

  test('are marked when they need action, are developing or were updated', async () => {
    open('/', { '/api/front': front([tile('a', { needsAction: true }), tile('b', { developing: true }), tile('c', { isUpdated: true }), tile('d')]) });
    expect(within(await tileOf('Story a')).getByText('Needs action')).toBeTruthy();
    expect(within(await tileOf('Story b')).getByText('Developing')).toBeTruthy();
    expect(within(await tileOf('Story c')).getByText('Updated')).toBeTruthy();
    expect(within(await tileOf('Story d')).queryByText(/Needs action|Developing|Updated/)).toBeNull();
  });

  test('show a picture from our own storage, or none', async () => {
    open('/', { '/api/front': front([tile('a', { image: '0123456789abcdef0123456789abcdef' }), tile('b')]) });
    expect((await tileOf('Story a')).querySelector('img')!.getAttribute('src')).toBe('/images/0123456789abcdef0123456789abcdef.jpg');
    expect((await tileOf('Story b')).querySelector('img')).toBeNull();
  });

  test('lead to their story page, and a single source also straight to the original', async () => {
    open('/', { '/api/front': front([tile('a'), tile('b', { posts: 3, link: null })]) });
    const a = await tileOf('Story a');
    expect(within(a).getByRole('link', { name: 'Story a' }).getAttribute('href')).toBe('/story/a');
    expect(within(a).getByRole('link', { name: /Example/ }).getAttribute('href')).toBe('https://example.com/a');
    expect(within(await tileOf('Story b')).queryByRole('link', { name: /Example/ })).toBeNull();
  });

  test('show markup as text', async () => {
    open('/', { '/api/front': front([tile('a', { title: '<img src=x onerror=alert(1)>' })]) });
    expect(await screen.findByText('<img src=x onerror=alert(1)>')).toBeTruthy();
  });
});

describe('since the last visit', () => {
  test('the server is told which editions are on screen', async () => {
    const { server } = open('/', { '/api/front': front([tile('a')]) });
    await tileOf('Story a');
    await waitFor(() => expect(server.sentTo('/api/visit')).toEqual([{ method: 'POST', url: '/api/visit', body: { newest: '2026-11-28T05:00:00Z' } }]));
  });

  test('nothing new explains itself', async () => {
    open('/', { '/api/front': front([]) });
    expect(await screen.findByText(/Nothing new since your last visit/)).toBeTruthy();
  });

  test('a day without stories still says what was left out', async () => {
    const leftOut = [{ itemId: 'x', title: 'Again', link: null, outlet: 'Blog', reason: 'Adds nothing new to “A”', category: 'repeat', isKept: false, isRead: false }];
    open('/', { '/api/front': front([], { leftOut }) });
    expect(within(await screen.findByRole('region', { name: 'Left out' })).getByText('Nothing new in them')).toBeTruthy();
  });

  test('before the first edition the page explains itself', async () => {
    open('/', { '/api/front': front([], { newest: null }) });
    expect(await screen.findByText(/no edition yet/i)).toBeTruthy();
  });

  test('Mark read moves to what is on the page, and can be undone', async () => {
    const { server } = open('/', { '/api/front': front([tile('a')]) });
    await tileOf('Story a');
    server.answers['/api/front'] = front([], { canUndo: true });
    await userEvent.click(screen.getByRole('button', { name: 'Mark read' }));

    expect(server.sentTo('/api/read')[0]!.body).toEqual({ newest: '2026-11-28T05:00:00Z' });
    const undo = await screen.findByRole('button', { name: 'Undo' });
    server.answers['/api/front'] = front([tile('a')]);
    await userEvent.click(undo);
    expect(server.sentTo('/api/read/undo').length).toBe(1);
    expect(await tileOf('Story a')).toBeTruthy();
  });

  test('a change that fails is said, and the page stays as it was', async () => {
    const { server } = open('/', { '/api/front': front([tile('a')]) });
    await tileOf('Story a');
    server.answers['POST /api/read'] = new Response('', { status: 500 });
    await userEvent.click(screen.getByRole('button', { name: 'Mark read' }));
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(await tileOf('Story a')).toBeTruthy();
  });

  test('a page that cannot be loaded says so', async () => {
    open('/', { '/api/front': () => new Response('', { status: 500 }) });
    expect(await screen.findByRole('alert')).toBeTruthy();
  });

  test('says so when the spending limit is reached', async () => {
    open('/', { '/api/front': front([tile('a')]), '/api/spending': { total: 20, limit: 20, limitReached: true, steps: [] } });
    expect(await screen.findByText(/spending limit for Claude has been reached/)).toBeTruthy();
  });
});

describe('read stories', () => {
  beforeEach(() => { Element.prototype.scrollIntoView = () => {}; });
  const isRead = async (name: string) => within(await tileOf(name)).queryByText('Read') !== null;

  const titles = async () => (await screen.findAllByRole('article')).map((a) => within(a).getByRole('heading').textContent);

  test('are not on the page when it is loaded, and not counted', async () => {
    open('/', { '/api/front': front([tile('a', { isRead: true }), tile('b'), tile('c')]) });
    expect(await titles()).toEqual(['Story b', 'Story c']);
    await userEvent.click(screen.getByRole('button', { name: 'Since your last visit' }));
    expect(screen.getByRole('menuitemradio', { name: /Since your last visit/ }).textContent).toContain('2 stories');
  });

  test('stay in place, marked, until the page is loaded again', async () => {
    const answers = { '/api/front': front([tile('a'), tile('b'), tile('c')]), '/api/stories/b': story('b') };
    const { server, unmount } = open('/', answers);
    await userEvent.click(await screen.findByRole('link', { name: 'Story b' }));
    await waitFor(() => expect(server.sentTo('/api/stories/b/open').length).toBe(1));
    server.answers['/api/front'] = front([tile('a'), tile('b', { isRead: true }), tile('c')], { saved: 1 });
    await userEvent.click(await screen.findByRole('button', { name: 'Save' }));
    await screen.findByRole('button', { name: 'Saved' });
    expect(screen.getByRole('link', { name: /^Saved/ }).textContent).toBe('Saved1');
    await userEvent.click(screen.getByRole('link', { name: /Back to the front page/ }));
    expect(await titles()).toEqual(['Story a', 'Story b', 'Story c']);
    expect((await tileOf('Story b')).classList).toContain('read');

    unmount();
    open('/', server.answers);
    expect(await titles()).toEqual(['Story a', 'Story c']);
  });

  test('when all are read, the page says where they are and still offers the rest', async () => {
    const leftOut = [{ itemId: 'x', title: 'Buy now', link: null, outlet: 'Shop', reason: 'Sells something', category: 'marketing', isKept: false, isRead: false }];
    open('/', { '/api/front': front([tile('a', { isRead: true })], { leftOut }) });
    expect(within((await screen.findByRole('region', { name: 'More stories' })).closest('main')!).getByRole('link', { name: 'read items' }).getAttribute('href')).toBe('/read');
    expect(screen.queryByRole('article')).toBeNull();
    expect(screen.getByRole('region', { name: 'Left out' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Mark read' })).toBeNull();
  });

  test('Mark read is offered only while something is unread', async () => {
    open('/', { '/api/front': front([tile('a'), tile('b')]) });
    for (const name of ['Story a', 'Story b']) {
      expect(screen.queryByRole('button', { name: 'Mark read' }) ?? await screen.findByRole('button', { name: 'Mark read' })).toBeTruthy();
      await userEvent.click(within(await tileOf(name)).getByRole('link', { name: /Example/ }));
      await waitFor(async () => expect(await isRead(name)).toBe(true));
    }
    expect(screen.queryByRole('button', { name: 'Mark read' })).toBeNull();
  });

  test('a story is read as soon as its page was open', async () => {
    const { server } = open('/', { '/api/front': front([tile('a'), tile('b')]), '/api/stories/b': story('b') });
    await userEvent.click(await screen.findByRole('link', { name: 'Story b' }));
    await waitFor(() => expect(server.sentTo('/api/stories/b/open').length).toBe(1));
    await userEvent.click(await screen.findByRole('link', { name: /front page/i }));
    expect([await isRead('Story a'), await isRead('Story b')]).toEqual([false, true]);
  });

  test.each([['a click', '[MouseLeft]'], ['the middle button', '[MouseMiddle]']])('going straight to the original with %s counts too', async (_, button) => {
    const { server } = open('/', { '/api/front': front([tile('a'), tile('b')]) });
    await userEvent.pointer({ keys: button, target: within(await tileOf('Story b')).getByRole('link', { name: /Example/ }) });
    expect(await isRead('Story b')).toBe(true);
    expect(await isRead('Story a')).toBe(false);
    expect(server.sentTo('/api/stories/b/open').length).toBe(1);
  });

  test('what could not be recorded is not shown as read', async () => {
    open('/', { '/api/front': front([tile('b')]), 'POST /api/stories/b/open': new Response('', { status: 500 }) });
    await userEvent.click(within(await tileOf('Story b')).getByRole('link', { name: /Example/ }));
    await waitFor(async () => expect(await isRead('Story b')).toBe(false));
  });

  test('after the page is loaded again the server decides, so a story that grew is unread', async () => {
    const { server } = open('/', { '/api/front': front([tile('a'), tile('b')]) });
    await userEvent.click(within(await tileOf('Story b')).getByRole('link', { name: /Example/ }));
    expect(await isRead('Story b')).toBe(true);
    server.answers['/api/front'] = front([tile('b', { isUpdated: true })]);
    await userEvent.click(screen.getByRole('button', { name: 'Mark read' }));
    await waitFor(async () => expect(await isRead('Story b')).toBe(false));
  });
});

describe('last opened', () => {
  test('the tile opened last is marked and in view on return', async () => {
    const seen: Element[] = [];
    Element.prototype.scrollIntoView = function () { seen.push(this); };
    open('/', { '/api/front': front([tile('a'), tile('b')]), '/api/stories/b': story('b') });
    await userEvent.click(await screen.findByRole('link', { name: 'Story b' }));
    await userEvent.click(await screen.findByRole('link', { name: /front page/i }));

    const b = await tileOf('Story b');
    expect(within(b).getByText('Last opened')).toBeTruthy();
    expect(seen).toContain(b);
    expect(within(await tileOf('Story a')).queryByText('Last opened')).toBeNull();
  });

  test('also after the browser’s own back button', async () => {
    Element.prototype.scrollIntoView = () => {};
    open('/', { '/api/front': front([tile('a'), tile('b')]), '/api/stories/a': story('a') });
    await userEvent.click(await screen.findByRole('link', { name: 'Story a' }));
    await screen.findByText('The summary in a few sentences.');
    window.history.back();
    expect(within(await tileOf('Story a')).getByText('Last opened')).toBeTruthy();
  });

  test('a page opened afresh marks nothing', async () => {
    open('/', { '/api/front': front([tile('a')]) });
    expect(within(await tileOf('Story a')).queryByText('Last opened')).toBeNull();
  });
});

describe('left out', () => {
  const leftOut = [
    { itemId: 'x', title: 'Buy now', link: 'https://example.com/x', outlet: 'Shop', reason: 'Sells something', category: 'marketing', isKept: false },
    { itemId: 'y', title: 'Join us', link: null, outlet: 'Club', reason: 'A webinar', category: 'event', isKept: false },
    { itemId: 'z', title: 'Buy more', link: null, outlet: 'Shop', reason: 'Sells something', category: 'marketing', isKept: true },
  ];

  test('a tile says how many there are, by reason', async () => {
    open('/', { '/api/front': front([tile('a')], { leftOut }) });
    const box = await screen.findByRole('region', { name: 'Left out' });
    expect(within(box).getByText('3 items')).toBeTruthy();
    expect(within(box).getByText('Marketing').parentElement!.textContent).toContain('2');
    expect(within(box).getByText('Events').parentElement!.textContent).toContain('1');
    expect(within(box).queryByText('Buy now')).toBeNull();
  });

  test('opened, it lists them with the reason, and one can be kept', async () => {
    const { server } = open('/', { '/api/front': front([tile('a')], { leftOut }) });
    const box = await screen.findByRole('region', { name: 'Left out' });
    await userEvent.click(within(box).getByRole('button', { name: /Show all 3/ }));
    expect(within(box).getByText(/A webinar/)).toBeTruthy();

    await userEvent.click(within(box).getByRole('button', { name: 'Keep Buy now' }));
    expect(server.sentTo('/api/kept/x').length).toBe(1);
    expect(within(box).getAllByText(/in the next edition/).length).toBe(2);
  });

  test('one whose original was opened is marked', async () => {
    const linked = leftOut.map((i) => ({ ...i, link: `https://example.com/${i.itemId}` }));
    open('/', { '/api/front': front([tile('a')], { leftOut: linked }), 'POST /api/items/x/open': { storyId: null } });
    const box = await screen.findByRole('region', { name: 'Left out' });
    await userEvent.click(within(box).getByRole('button', { name: /Show all 3/ }));
    await userEvent.click(within(box).getByRole('link', { name: 'Buy now' }));
    await waitFor(() => expect(within(box).getAllByText(/· Read/).length).toBe(1));
  });

  test('there is no tile when nothing was left out', async () => {
    open('/', { '/api/front': front([tile('a')]) });
    await tileOf('Story a');
    expect(screen.queryByRole('region', { name: 'Left out' })).toBeNull();
  });
});

describe('header', () => {
  test('leads to every page and shows how many stories are saved', async () => {
    open('/', { '/api/front': front([tile('a')], { saved: 3 }) });
    await tileOf('Story a');
    const nav = screen.getByRole('navigation', { name: 'Main' });
    expect(within(nav).getAllByRole('link').map((l) => l.getAttribute('href'))).toEqual(['/', '/sources', '/saved', '/read']);
    expect(within(nav).getByText('3')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Sign out' }).getAttribute('href')).toBe('/.auth/logout');
  });

  test('the date menu lists the last seven days with their stories and a calendar', async () => {
    open('/', { '/api/front': front([tile('a')]), '/api/days/2026-11-26': { date: '2026-11-26', tiles: [tile('old')], items: [] } });
    await tileOf('Story a');
    await userEvent.click(screen.getByRole('button', { name: /Since your last visit/ }));
    const menu = screen.getByRole('menu');
    expect(within(menu).getAllByRole('menuitemradio').length).toBe(8);
    expect(within(menu).getByLabelText('Another day')).toBeTruthy();

    await userEvent.click(within(menu).getByRole('menuitemradio', { name: /26 November/ }));
    expect(await screen.findByText('Story old')).toBeTruthy();
    expect(window.location.pathname).toBe('/day/2026-11-26');
    expect(screen.queryByRole('menu')).toBeNull();
  });

  test('the menu closes with Escape', async () => {
    open('/', { '/api/front': front([tile('a')]) });
    await tileOf('Story a');
    await userEvent.click(screen.getByRole('button', { name: /Since your last visit/ }));
    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('menu')).toBeNull();
  });
});

describe('the line at the end', () => {
  afterEach(() => vi.unstubAllEnvs());

  test('says when this version was released', async () => {
    vi.stubEnv('VITE_RELEASED', new Date(2026, 11, 29, 14, 50).toISOString());
    open('/', { '/api/front': front([tile('a')]) });
    expect(await screen.findByText('Released 29 Dec 2026, 14:50')).toBeTruthy();
  });

  test('says nothing about it while developing', async () => {
    open('/', { '/api/front': front([tile('a')]) });
    await screen.findByText('Everything collected');
    expect(screen.queryByText(/^Released/)).toBeNull();
  });
});
