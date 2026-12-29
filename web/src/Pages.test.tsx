import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App } from './App';
import { explainer, front, open, story, tile } from './testing';

beforeEach(() => sessionStorage.clear());

const source = (n: number, more: object = {}) =>
  ({ itemId: `i${n}`, isRead: false, outlet: `Outlet ${n}`, title: `Source ${n}`, link: `https://example.com/${n}`, excerpt: `Excerpt ${n}`, published: '2026-11-27T10:00:00Z', isPost: false, isNew: false, ...more });

const lines = (...parts: object[]) => new Response(parts.map((p) => JSON.stringify(p) + '\n').join(''));

describe('story page', () => {
  test('shows title, subtitle, summary and numbered sources', async () => {
    open('/story/a', { '/api/stories/a': story('a', { sources: [source(1), source(2)] }) });
    expect((await screen.findByRole('heading', { level: 1 })).textContent).toBe('Story a');
    expect(screen.getByText('Subtitle of a')).toBeTruthy();
    expect(screen.getByText('The summary in a few sentences.')).toBeTruthy();
    const sources = within(screen.getByRole('complementary', { name: 'Sources' })).getAllByRole('listitem');
    expect(sources.map((s) => s.textContent)).toEqual([expect.stringMatching(/^1.*Outlet 1.*27 Nov.*Source 1/), expect.stringMatching(/^2.*Outlet 2.*Source 2/)]);
    expect(within(sources[0]!).getByRole('link').getAttribute('href')).toBe('https://example.com/1');
  });

  test('says that it is opening until it is there', async () => {
    let finish = (_: Response) => {};
    open('/story/a', { '/api/stories/a': () => new Promise((done) => { finish = done; }) });
    expect(await screen.findByText(/opening the story/i)).toBeTruthy();
    finish(Response.json(story('a')));
    await screen.findByRole('heading', { level: 1 });
    expect(screen.queryByText(/opening the story/i)).toBeNull();
  });

  test('opening is recorded once', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a') });
    await screen.findByRole('heading', { level: 1 });
    await waitFor(() => expect(server.sentTo('/api/stories/a/open').length).toBe(1));
  });

  test('a story with one source leads straight to it', async () => {
    open('/story/a', { '/api/stories/a': story('a') });
    expect((await screen.findByRole('link', { name: /Read at Example/ })).getAttribute('href')).toBe('https://example.com/1');
  });

  test('a story with several sources has no such shortcut', async () => {
    open('/story/a', { '/api/stories/a': story('a', { sources: [source(1), source(2)] }) });
    await screen.findByRole('heading', { level: 1 });
    expect(screen.queryByRole('link', { name: /Read at/ })).toBeNull();
  });

  test('says when only excerpts were available', async () => {
    open('/story/a', { '/api/stories/a': story('a', { fromExcerpts: true }) });
    expect(await screen.findByText(/only excerpts/i)).toBeTruthy();
  });

  test('the originals that were opened are marked among the sources', async () => {
    const { server } = open('/story/a', {
      '/api/stories/a': story('a', { sources: [source(1), source(2, { isRead: true }), source(3)], explainer: explainer({ sections: [{ title: 'What happened', paragraphs: ['It got faster [3].'], points: [], code: '' }] }) }),
      'POST /api/items/i3/open': { storyId: null }, '/api/front': front([]),
    });
    const read = () => within(screen.getByRole('complementary', { name: 'Sources' })).getAllByRole('listitem').map((i) => i.textContent!.includes('· Read'));
    await userEvent.click(await screen.findByRole('link', { name: 'Source 3: Outlet 3' }));
    await waitFor(() => expect(read()).toEqual([false, true, true]));
    expect(server.sentTo('/api/items/i3/open').length).toBe(1);
  });

  test('without a summary it shows the excerpt of the first source', async () => {
    open('/story/a', { '/api/stories/a': story('a', { summary: null }) });
    expect(await screen.findByText('An excerpt.')).toBeTruthy();
    expect(screen.getByText(/no summary yet/i)).toBeTruthy();
  });

  test('marks sources that are new since the last visit', async () => {
    open('/story/a', { '/api/stories/a': story('a', { sources: [source(1), source(2, { isNew: true })] }) });
    const sources = within(await screen.findByRole('complementary', { name: 'Sources' })).getAllByRole('listitem');
    expect(within(sources[1]!).getByText('New')).toBeTruthy();
    expect(within(sources[0]!).queryByText('New')).toBeNull();
  });

  test('an unknown story is explained and leads back', async () => {
    open('/story/nothing', {});
    expect(await screen.findByText(/no such story/i)).toBeTruthy();
    expect(screen.getByRole('link', { name: /front page/i }).getAttribute('href')).toBe('/');
  });

  test('has one Save button, above the headline and not among the sources', async () => {
    open('/story/a', { '/api/stories/a': story('a') });
    const save = await screen.findByRole('button', { name: 'Save' });
    expect(save.closest('.headline')).toBeTruthy();
    expect(within(screen.getByRole('complementary', { name: 'Sources' })).queryByRole('button', { name: 'Save' })).toBeNull();
  });

  test('can be saved and unsaved', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a') });
    await userEvent.click(await screen.findByRole('button', { name: 'Save' }));
    expect(server.sent.filter((s) => s.method === 'PUT').map((s) => s.url)).toEqual(['/api/saved/a']);
    await userEvent.click(await screen.findByRole('button', { name: 'Saved' }));
    expect(server.sent.filter((s) => s.method === 'DELETE').map((s) => s.url)).toEqual(['/api/saved/a']);
    expect(await screen.findByRole('button', { name: 'Save' })).toBeTruthy();
  });
});

describe('the full summary', () => {
  const region = () => screen.findByRole('region', { name: 'Full summary' });

  test('shows every part it has', async () => {
    open('/story/a', { '/api/stories/a': story('a', { explainer: explainer({
      sections: [
        { title: 'What happened', paragraphs: ['It got faster.', 'And smaller.'], points: [], code: '' },
        { title: 'How to turn it on', paragraphs: [], points: ['First', 'Second'], code: 'fast: true' },
      ],
      diagram: { title: 'How a push travels', inOrder: true, boxes: [{ name: 'Push', text: 'Goes to storage.' }, { name: 'Fetch', text: 'Hits a cache.' }], caption: 'The cache does the work.' },
      numbers: [{ value: '80%', label: 'lower latency' }], forYou: 'Try it.', uncertain: 'Only the vendor says so.',
    }) }) });
    const full = within(await region());
    expect(full.getAllByRole('heading').map((h) => h.textContent)).toEqual(
      ['What happened', 'How a push travels', 'Key numbers', 'How to turn it on', 'What it means for you', 'What’s uncertain']);
    for (const text of ['And smaller.', 'Second', 'fast: true', 'Hits a cache.', 'The cache does the work.', '80%', 'lower latency', 'Try it.', 'Only the vendor says so.'])
      expect(full.getByText(text)).toBeTruthy();
  });

  test('leaves out the parts it does not have', async () => {
    open('/story/a', { '/api/stories/a': story('a', { explainer: explainer() }) });
    expect(within(await region()).getAllByRole('heading').map((h) => h.textContent)).toEqual(['What happened']);
  });

  test('numbers in brackets lead to their source', async () => {
    open('/story/a', { '/api/stories/a': story('a', { sources: [source(1), source(2, { link: null })], explainer: explainer({
      sections: [{ title: 'What happened', paragraphs: ['Fast [1]. Small [2]. Odd [9].'], points: [], code: '' }] }) }) });
    const full = within(await region());
    expect(full.getByRole('link', { name: 'Source 1: Outlet 1' }).getAttribute('href')).toBe('https://example.com/1');
    expect(full.getAllByRole('link').length).toBe(1);
    expect((await region()).textContent).toContain('Fast1. Small2. Odd.');
  });

  test('is written when the story is opened, once, and shown when it is there', async () => {
    let finish = (_: Response) => {};
    const { server } = open('/story/a', { '/api/stories/a': story('a', { explainerIsDue: true }), 'POST /api/stories/a/explainer': () => new Promise((done) => { finish = done; }) });
    expect(await screen.findByText(/writing the full summary/i)).toBeTruthy();
    expect(screen.getByText('The summary in a few sentences.')).toBeTruthy();
    finish(Response.json({ explainer: explainer() }));
    expect(await screen.findByText('It got faster.')).toBeTruthy();
    expect(screen.queryByText(/writing the full summary/i)).toBeNull();
    expect(server.sentTo('/api/stories/a/explainer').length).toBe(1);
  });

  test('brings its own short version, which takes the place of the first one', async () => {
    let finish = (_: Response) => {};
    open('/story/a', { '/api/stories/a': story('a', { explainerIsDue: true }), 'POST /api/stories/a/explainer': () => new Promise((done) => { finish = done; }) });
    expect(await screen.findByText('The summary in a few sentences.')).toBeTruthy();
    finish(Response.json({ explainer: explainer() }));
    expect(await screen.findByText('It is faster.')).toBeTruthy();
    expect(screen.queryByText('The summary in a few sentences.')).toBeNull();
  });

  test('without a short version the first one stays', async () => {
    open('/story/a', { '/api/stories/a': story('a', { explainer: explainer({ inShort: '' }) }) });
    await region();
    expect(screen.getByText('The summary in a few sentences.')).toBeTruthy();
  });

  test('is not asked for when it is there or the sources say too little', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a') });
    await screen.findByRole('heading', { level: 1 });
    await waitFor(() => expect(server.sentTo('/api/stories/a/open').length).toBe(1));
    expect(server.sentTo('/api/stories/a/explainer')).toEqual([]);
    expect(screen.queryByRole('region', { name: 'Full summary' })).toBeNull();
  });

  test('an older one stays until the new one is there', async () => {
    let finish = (_: Response) => {};
    open('/story/a', { '/api/stories/a': story('a', { explainer: explainer(), explainerIsDue: true }), 'POST /api/stories/a/explainer': () => new Promise((done) => { finish = done; }) });
    expect(await screen.findByText('It got faster.')).toBeTruthy();
    expect(screen.getByText(/updating the full summary/i)).toBeTruthy();
    finish(Response.json({ explainer: explainer({ forYou: 'New.' }) }));
    expect(await screen.findByText('New.')).toBeTruthy();
    expect(screen.queryByText(/updating the full summary/i)).toBeNull();
  });

  test('a failure says why and can be tried again', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a', { explainerIsDue: true }), 'POST /api/stories/a/explainer': () => Response.json({ error: 'Claude declined to answer.' }, { status: 503 }) });
    expect((await screen.findByRole('alert')).textContent).toContain('Claude declined to answer.');
    server.answers['POST /api/stories/a/explainer'] = { explainer: explainer() };
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText('It got faster.')).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});

describe('asking', () => {
  const ask = async (question: string) => {
    await userEvent.type(await screen.findByLabelText('Ask about this story'), question);
    await userEvent.click(screen.getByRole('button', { name: 'Ask Claude' }));
  };

  test('shows the answer', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a'), 'POST /api/stories/a/ask': () => lines({ text: 'Because ' }, { text: 'of it.' }, { done: true }) });
    await ask('Why?');
    expect(await screen.findByText('Because of it.')).toBeTruthy();
    expect(server.sentTo('/api/stories/a/ask')[0]!.body).toEqual({ question: 'Why?' });
  });

  test('shows what had arrived and the reason when it breaks off', async () => {
    open('/story/a', { '/api/stories/a': story('a'), 'POST /api/stories/a/ask': () => lines({ text: 'Half an' }, { error: 'Claude’s answer was cut off.' }) });
    await ask('Why?');
    expect(await screen.findByText('Half an')).toBeTruthy();
    expect((await screen.findByRole('alert')).textContent).toContain('cut off');
  });

  test('a limit is explained', async () => {
    open('/story/a', { '/api/stories/a': story('a'), 'POST /api/stories/a/ask': () => lines({ error: 'You can ask 20 questions a day.' }) });
    await ask('Why?');
    expect((await screen.findByRole('alert')).textContent).toContain('20 questions a day');
  });

  test('an answer without its end is not taken for complete', async () => {
    open('/story/a', { '/api/stories/a': story('a'), 'POST /api/stories/a/ask': () => lines({ text: 'Half an' }) });
    await ask('Why?');
    expect((await screen.findByRole('alert')).textContent).toMatch(/broke off/);
  });

  test('an empty question is not sent, and a long one cannot be typed', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a') });
    const box = await screen.findByLabelText('Ask about this story');
    expect(box.getAttribute('maxlength')).toBe('1000');
    await userEvent.click(screen.getByRole('button', { name: 'Ask Claude' }));
    expect(server.sentTo('/api/stories/a/ask')).toEqual([]);
  });
});

describe('past days', () => {
  const day = {
    date: '2026-11-26', tiles: [tile('old')],
    items: [{ id: 'i1', title: 'In a story', link: 'https://example.com/i1', outlet: 'Example', published: '2026-11-26T10:00:00Z', storyId: 'old' },
      { id: 'i2', title: 'On its own', link: 'https://example.com/i2', outlet: 'Example', published: '2026-11-26T09:00:00Z', storyId: null }],
  };

  test('a day shows its stories and its items, which lead to their story', async () => {
    open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([]) });
    expect((await screen.findByRole('heading', { level: 1 })).textContent).toContain('26 November');
    expect(screen.getByRole('link', { name: 'Story old' }).getAttribute('href')).toBe('/story/old');
    const items = within(screen.getByRole('region', { name: /Everything/ })).getAllByRole('listitem');
    expect(within(items[0]!).getByRole('link', { name: 'Now part of: Story old' }).getAttribute('href')).toBe('/story/old');
    expect(within(items[1]!).queryByRole('link', { name: /Now part of/ })).toBeNull();
  });

  const readItems = () => within(screen.getByRole('region', { name: /Everything/ })).getAllByRole('listitem').filter((i) => i.textContent!.includes('· Read')).map((i) => i.querySelector('a')!.textContent);

  test('what was read, also as part of a story, is marked', async () => {
    open('/day/2026-11-26', { '/api/days/2026-11-26': { ...day, items: [{ ...day.items[0], isRead: true }, day.items[1]] }, '/api/front': front([]) });
    await screen.findByRole('heading', { level: 1 });
    expect(readItems()).toEqual(['In a story']);
  });

  test.each([['a click', '[MouseLeft]'], ['the middle button', '[MouseMiddle]']])('opening an original with %s marks it', async (_, button) => {
    const { server } = open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([]), 'POST /api/items/i2/open': { storyId: null } });
    await userEvent.pointer({ keys: button, target: await screen.findByRole('link', { name: 'On its own' }) });
    await waitFor(() => expect(readItems()).toEqual(['On its own']));
    expect(server.sentTo('/api/items/i2/open').length).toBe(1);
    expect(screen.queryByText('Read')).toBeNull(); // no story is
  });

  test('the last original of a story marks the story too', async () => {
    open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([]), 'POST /api/items/i1/open': { storyId: 'old' } });
    await userEvent.click(await screen.findByRole('link', { name: 'In a story' }));
    expect(await screen.findByText('Read')).toBeTruthy();
    expect(readItems()).toEqual(['In a story']);
  });

  test('going to a story’s original from its tile marks its item', async () => {
    open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([]) });
    await userEvent.click(await screen.findByRole('link', { name: 'Example ↗' }));
    await waitFor(() => expect(readItems()).toEqual(['In a story']));
  });

  test('what could not be recorded is not marked', async () => {
    const { server } = open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([]), 'POST /api/items/i2/open': new Response('', { status: 500 }) });
    await userEvent.click(await screen.findByRole('link', { name: 'On its own' }));
    await waitFor(() => expect(server.sentTo('/api/items/i2/open').length).toBe(1));
    expect(readItems()).toEqual([]);
  });

  test('looking at a day is not a visit', async () => {
    const { server } = open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([tile('a')]) });
    await screen.findByRole('heading', { level: 1 });
    await new Promise((r) => setTimeout(r, 50));
    expect(server.sentTo('/api/visit')).toEqual([]);
  });

  test('any day can be picked from the calendar', async () => {
    open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/days/2026-03-01': { date: '2026-03-01', tiles: [], items: [] }, '/api/front': front([]) });
    await screen.findByRole('heading', { level: 1 });
    await userEvent.click(screen.getByRole('button', { name: /26 November/ }));
    fireEvent.change(screen.getByLabelText('Another day'), { target: { value: '2026-03-01' } });
    expect(await screen.findByText(/Nothing was collected on this day/)).toBeTruthy();
  });

  test('a bad address is explained', async () => {
    open('/day/yesterday', { '/api/front': front([]) });
    expect(await screen.findByText(/no such day/i)).toBeTruthy();
  });

  test('a story opened from it leads back to it, also after a reload', async () => {
    Element.prototype.scrollIntoView = () => {};
    const { unmount } = open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/stories/old': story('old'), '/api/front': front([]) });
    await userEvent.click(await screen.findByRole('link', { name: 'Story old' }));
    await screen.findByText('The summary in a few sentences.');
    expect(screen.getByRole('button', { name: /26 November/ })).toBeTruthy();

    unmount();
    render(<App />);
    await userEvent.click(await screen.findByRole('link', { name: /Back to Thursday,? 26 November/ }));
    expect((await screen.findByRole('heading', { level: 1 })).textContent).toContain('26 November');
    expect(await screen.findByText('Last opened')).toBeTruthy();
  });

  test('leads back to since the last visit', async () => {
    open('/day/2026-11-26', { '/api/days/2026-11-26': day, '/api/front': front([tile('a')]) });
    await userEvent.click(await screen.findByRole('link', { name: /Back to since your last visit/ }));
    expect(await screen.findByText('Story a')).toBeTruthy();
  });
});

describe('saved', () => {
  test('lists saved stories', async () => {
    open('/saved', { '/api/saved': { stories: [{ id: 'a', title: 'Story a', subtitle: 'S', topic: 'AI', image: null, updated: '2026-11-28T05:00:00Z', posts: 2, outlets: ['Example'] }] }, '/api/front': front([]) });
    expect((await screen.findByRole('link', { name: 'Story a' })).getAttribute('href')).toBe('/story/a');
  });

  test('a story opened from there leads back there', async () => {
    Element.prototype.scrollIntoView = () => {};
    open('/saved', { '/api/saved': { stories: [{ id: 'a', title: 'Story a', subtitle: 'S', topic: 'AI', image: null, updated: '2026-11-28T05:00:00Z', posts: 2, outlets: ['Example'] }] }, '/api/stories/a': story('a'), '/api/front': front([]) });
    await userEvent.click(await screen.findByRole('link', { name: 'Story a' }));
    await userEvent.click(await screen.findByRole('link', { name: /Back to saved stories/ }));
    expect(await screen.findByRole('heading', { level: 1, name: 'Saved' })).toBeTruthy();
    expect(await screen.findByText('Last opened')).toBeTruthy();
  });

  test('explains itself when empty', async () => {
    open('/saved', { '/api/front': front([]) });
    expect(await screen.findByText(/nothing saved/i)).toBeTruthy();
  });
});

describe('read items', () => {
  const read = (id: string) => ({ id, title: `Story ${id}`, subtitle: 'S', topic: 'AI', image: null, updated: '2026-11-28T05:00:00Z', isRead: true, posts: 2, outlets: ['Example'] });

  test('are found from the menu, in the order of the server, without a mark on each', async () => {
    open('/', { '/api/read-stories': { stories: [read('b'), read('a')] }, '/api/front': front([]) });
    await userEvent.click(await screen.findByRole('link', { name: 'Read items' }));
    expect(await screen.findByRole('heading', { level: 1, name: 'Read items' })).toBeTruthy();
    const tiles = await screen.findAllByRole('article');
    expect(tiles.map((t) => within(t).getByRole('heading').textContent)).toEqual(['Story b', 'Story a']);
    expect(screen.queryByText('Read')).toBeNull();
  });

  test('a story opened from there leads back there, and does not return to the front page', async () => {
    Element.prototype.scrollIntoView = () => {};
    const { server } = open('/read', { '/api/read-stories': { stories: [read('a')] }, '/api/stories/a': story('a'), '/api/front': front([tile('a', { isRead: true }), tile('b')]) });
    await userEvent.click(await screen.findByRole('link', { name: 'Story a' }));
    await waitFor(() => expect(server.sentTo('/api/stories/a/open').length).toBe(1));
    await userEvent.click(await screen.findByRole('link', { name: /Back to read items/ }));
    expect(await screen.findByText('Last opened')).toBeTruthy();
    await userEvent.click(screen.getByRole('link', { name: 'Today' }));
    expect(await screen.findByRole('link', { name: 'Story b' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Story a' })).toBeNull();
  });

  test('more of them are loaded when the end comes into view, once each', async () => {
    let reach = () => {};
    vi.stubGlobal('IntersectionObserver', class {
      constructor(seen: (e: object[]) => void) { reach = () => seen([{ isIntersecting: true }]); }
      observe() {} disconnect() {}
    });
    const { server } = open('/read', { '/api/read-stories': { stories: [read('a')], next: 'T+1' }, '/api/front': front([]) });
    await screen.findByRole('button', { name: 'Show more' });
    expect(screen.getAllByRole('article').length).toBe(1);

    server.answers['/api/read-stories?before=T%2B1'] = new Response('', { status: 500 });
    act(() => { reach(); reach(); });
    expect(await screen.findByRole('alert')).toBeTruthy();

    server.answers['/api/read-stories?before=T%2B1'] = { stories: [read('a'), read('b')], next: null };
    await userEvent.click(screen.getByRole('button', { name: 'Show more' }));
    await screen.findByRole('link', { name: 'Story b' });
    expect(screen.getAllByRole('article').map((t) => within(t).getByRole('heading').textContent)).toEqual(['Story a', 'Story b']);
    expect(screen.queryByRole('button', { name: 'Show more' })).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  test('explain themselves when there are none', async () => {
    open('/read', { '/api/front': front([]) });
    expect(await screen.findByText(/Nothing has been read yet/)).toBeTruthy();
  });
});

describe('everything collected', () => {
  test('the plain list is still there', async () => {
    open('/items', {
      '/api/front': front([]),
      '/api/items': { leftOut: [], days: [{ date: '2026-11-28', items: [{ id: 'i', title: 'An item', link: 'https://example.com/i', excerpt: '', source: 'Example', published: '2026-11-28T06:00:00Z' }] }] },
    });
    expect(await screen.findByRole('link', { name: 'An item' })).toBeTruthy();
  });

  test('an unknown page is explained', async () => {
    open('/whatever', { '/api/front': front([]) });
    expect(await screen.findByText(/no such page/i)).toBeTruthy();
  });
});
