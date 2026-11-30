import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open, story, tile } from './testing';

beforeEach(() => sessionStorage.clear());

const source = (n: number, more: object = {}) =>
  ({ outlet: `Outlet ${n}`, title: `Source ${n}`, link: `https://example.com/${n}`, excerpt: `Excerpt ${n}`, published: '2026-11-27T10:00:00Z', isPost: false, isNew: false, ...more });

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

  test('can be saved and unsaved', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a') });
    await userEvent.click(await screen.findByRole('button', { name: 'Save' }));
    expect(server.sent.filter((s) => s.method === 'PUT').map((s) => s.url)).toEqual(['/api/saved/a']);
    await userEvent.click(await screen.findByRole('button', { name: 'Saved' }));
    expect(server.sent.filter((s) => s.method === 'DELETE').map((s) => s.url)).toEqual(['/api/saved/a']);
    expect(await screen.findByRole('button', { name: 'Save' })).toBeTruthy();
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

  test('explains itself when empty', async () => {
    open('/saved', { '/api/front': front([]) });
    expect(await screen.findByText(/nothing saved/i)).toBeTruthy();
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
