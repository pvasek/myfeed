import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { front, open, story, tile } from './testing';

const channel = (id: string, more: object = {}) => ({
  id, kind: 'Feed', address: `https://${id}.example/feed`, title: `Channel ${id}`, state: 'Active', isMirror: false, isDigest: false, labels: [],
  lastPost: '2026-11-27T10:00:00Z', failures: 0, lastError: null, weight: null, received: 0, kept: 0, suggested: null, group: 'Recent', isUnusuallySilent: false, ...more,
});
const sources = (more: object = {}) => ({ people: [], others: [], suggestions: [], queued: 0, x: { hasToken: true, isLimitReached: false }, canUndo: null, ...more });
const costs = [{ model: 'claude-haiku-5-5', perMonth: 0.45 }, { model: 'claude-sonnet-5-6', perMonth: 9 }, { model: 'claude-opus-5-5', perMonth: 18 }];
const tuning = (more: object = {}) => ({
  topics: [], editionHour: 6, howMuch: 'Normal', perPerson: 5, learned: [], limit: 20, steps: [{ step: 'edition', model: 'claude-opus-5-5', costs }], ...more,
});
const show = (s: object = {}, answers: object = {}) =>
  open('/sources', { '/api/front': front([]), '/api/sources': sources(s), ...answers });
const showSettings = (t: object = {}) => open('/settings', { '/api/front': front([]), '/api/keys': { claude: null, x: null }, '/api/tuning': tuning(t) });
const region = (name: RegExp) => screen.findByRole('region', { name });
const list = () => region(/Your sources/);
const openLine = async (name: string) => userEvent.click(within(await list()).getByRole('button', { name: `Change ${name}` }));

describe('weights', () => {
  test('a source is boosted and muted with one press, and pressing again takes it back', async () => {
    const { server } = show({ others: [channel('a', { weight: 'Boost' })] });
    expect((await list()).textContent).toContain('Boosted');
    await openLine('Channel a');
    const group = within(await list()).getByRole('group', { name: 'Weight of Channel a' });
    expect(within(group).getByRole('button', { name: 'Boost' }).getAttribute('aria-pressed')).toBe('true');
    await userEvent.click(within(group).getByRole('button', { name: 'Mute' }));
    await userEvent.click(within(group).getByRole('button', { name: 'Boost' }));
    expect(server.sent.map((s) => [s.url, s.body])).toEqual([
      ['/api/sources/channels/a/weight', { weight: 'Mute' }], ['/api/sources/channels/a/weight', { weight: null }]]);
  });

  test('a person is weighted as a whole', async () => {
    const { server } = show({ people: [{ id: 'p', name: 'Ann', handle: 'ann', weight: null, channels: [channel('a')] }] });
    await openLine('@ann');
    const group = within(await list()).getByRole('group', { name: 'Weight of @ann' });
    await userEvent.click(within(group).getByRole('button', { name: 'Boost' }));
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/sources/people/p/weight', body: { weight: 'Boost' } });
  });

  test('counts are shown, and the suggestion is applied with one press', async () => {
    const { server } = show({ others: [channel('a', { received: 20, kept: 1, suggested: 'Mute' })] });
    const others = await list();
    expect(within(others).getByText(/1 of 20 kept/)).toBeTruthy();
    await userEvent.click(within(others).getByRole('button', { name: 'Mute Channel a as suggested' }));
    expect(server.sent[0]!.body).toEqual({ weight: 'Mute' });
  });

  test('a suggestion that is already set is not made', async () => {
    show({ others: [channel('a', { received: 20, kept: 1, suggested: 'Mute', weight: 'Mute' })] });
    await list();
    expect(screen.queryByRole('button', { name: /as suggested/ })).toBeNull();
  });
});

describe('health', () => {
  const others = [channel('a'), channel('b', { group: 'Silent' }), channel('c', { group: 'Broken', failures: 9, lastError: 'Gone.' }), channel('d', { group: 'Broken', failures: 9, lastError: 'Gone.' })];

  test('silent and broken ones are archived in one step, with undo', async () => {
    const { server } = show({ others }, { 'POST /api/sources/archive-dead': { archived: 3 } });
    await userEvent.click(within(await list()).getByRole('button', { name: 'Archive them' }));
    expect((await list()).textContent).toMatch(/3 sources have been silent for over three years or can’t be read/);
    expect(server.sent[0]!.url).toBe('/api/sources/archive-dead');
  });

  test('or removed, also with undo', async () => {
    const { server } = show({ others, canUndo: 'Removed' }, { 'POST /api/sources/remove-dead': { removed: 3 } });
    await userEvent.click(within(await list()).getByRole('button', { name: 'Remove them' }));
    expect(server.sent[0]!.url).toBe('/api/sources/remove-dead');
    expect(within(await list()).getByRole('button', { name: 'Undo removing' })).toBeTruthy();
  });

  test('undo is offered while it is possible', async () => {
    const { server } = show({ others: [channel('a')], canUndo: 'Archived' }, { 'POST /api/sources/archive-dead/undo': { restored: 3 } });
    await userEvent.click(within(await list()).getByRole('button', { name: 'Undo archiving' }));
    expect(server.sent[0]!.url).toBe('/api/sources/archive-dead/undo');
  });
});

describe('topics', () => {
  const topics = [{ id: 't', name: 'Databases', weight: 'Normal' }];

  test('are listed, weighted and removed', async () => {
    const { server } = showSettings({ topics });
    const box = await region(/Topics/);
    await userEvent.click(within(within(box).getByRole('group', { name: 'Weight of Databases' })).getByRole('button', { name: 'Boost' }));
    await userEvent.click(within(box).getByRole('button', { name: 'Remove Databases' }));
    expect(server.sent.map((s) => [s.method, s.url, s.body])).toEqual([
      ['PUT', '/api/tuning/topics/t', { name: 'Databases', weight: 'Boost' }], ['DELETE', '/api/tuning/topics/t', {}]]);
  });

  test('are renamed', async () => {
    const { server } = showSettings({ topics });
    const box = await region(/Topics/);
    await userEvent.click(within(box).getByRole('button', { name: 'Rename Databases' }));
    await userEvent.clear(within(box).getByLabelText('New name'));
    await userEvent.type(within(box).getByLabelText('New name'), 'Storage{Enter}');
    expect(server.sent[0]!.body).toEqual({ name: 'Storage', weight: 'Normal' });
  });

  test('are added', async () => {
    const { server } = showSettings();
    await userEvent.type(within(await region(/Topics/)).getByLabelText('New topic'), 'Compilers{Enter}');
    expect(server.sent[0]).toEqual({ method: 'POST', url: '/api/tuning/topics', body: { name: 'Compilers' } });
  });
});

describe('daily edition', () => {
  test('its time is chosen', async () => {
    const { server } = showSettings({ editionHour: 6 });
    const select = within(await region(/Daily edition/)).getByLabelText('Comes out from') as HTMLSelectElement;
    expect([select.value, select.options.length, select.selectedOptions[0]!.textContent]).toEqual(['6', 24, '6:00']);
    await userEvent.selectOptions(select, '18:00');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/tuning/edition-hour', body: { value: 18 } });
  });
});

describe('build now', () => {
  const build = { url: '/api/edition/build', running: { state: 'Running' }, built: { state: 'Built' } };

  test('starts an edition, waits for it and shows it on the front page', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true, toFake: ['setInterval', 'clearInterval'] });
    try {
      const { server } = showSettings();
      const box = await region(/Daily edition/);
      const button = await within(box).findByRole('button', { name: 'Build now' });
      server.answers[build.url] = build.running;
      await userEvent.click(button);
      expect(((await within(box).findByRole('button', { name: 'Building…' })) as HTMLButtonElement).disabled).toBe(true);
      expect(server.sent).toEqual([{ method: 'POST', url: build.url, body: {} }]);

      server.answers[build.url] = build.built;
      server.answers['/api/front'] = front([tile('fresh')]);
      vi.advanceTimersByTime(3000);
      await userEvent.click(await within(box).findByRole('link', { name: 'Read it' }));
      expect(await screen.findByRole('link', { name: 'Story fresh' })).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  test.each([['NothingNew', /nothing new/], ['Busy', /being read already/], ['Failed', /could not be built/]])('says so when the outcome is %s, and can be tried again', async (state, text) => {
    const { server } = showSettings();
    server.answers[build.url] = { state };
    const box = await region(/Daily edition/);
    await userEvent.click(await within(box).findByRole('button', { name: 'Build now' }));
    expect(await within(box).findByText(text)).toBeTruthy();
    expect((within(box).getByRole('button', { name: 'Build now' }) as HTMLButtonElement).disabled).toBe(false);
  });
});

describe('length', () => {
  test('how much to keep is chosen', async () => {
    const { server } = showSettings();
    const box = await region(/Length/);
    expect((within(box).getByRole('radio', { name: 'Normal' }) as HTMLInputElement).checked).toBe(true);
    await userEvent.click(within(box).getByRole('radio', { name: 'Less' }));
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/tuning/how-much', body: { value: 'Less' } });
  });

  test('the limit per person is set', async () => {
    const { server } = showSettings();
    const input = within(await region(/Length/)).getByLabelText(/one person a day/);
    await userEvent.clear(input);
    await userEvent.type(input, '3{Enter}');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/tuning/per-person', body: { value: 3 } });
  });
});

describe('learned', () => {
  const learned = [{ id: 'x', text: 'Likes Ann.', isMine: false }, { id: 'y', text: 'My words.', isMine: true }];

  test('sentences are shown, edited and deleted', async () => {
    const { server } = showSettings({ learned });
    const box = await region(/learned/i);
    expect(within(box).getByText('My words.').closest('li')!.textContent).toContain('Yours');
    await userEvent.click(within(box).getByRole('button', { name: 'Delete “Likes Ann.”' }));
    await userEvent.click(within(box).getByRole('button', { name: 'Edit “Likes Ann.”' }));
    await userEvent.clear(within(box).getByLabelText('New wording'));
    await userEvent.type(within(box).getByLabelText('New wording'), 'Likes Ann a lot.{Enter}');
    expect(server.sent.map((s) => [s.method, s.url, s.body])).toEqual([
      ['DELETE', '/api/tuning/learned/x', {}], ['PUT', '/api/tuning/learned/x', { text: 'Likes Ann a lot.' }]]);
  });

  test('nothing learned yet explains itself', async () => {
    showSettings();
    expect((await region(/learned/i)).textContent).toMatch(/Nothing yet/);
  });
});

describe('spending', () => {
  test('the limit is set', async () => {
    const { server } = showSettings();
    const input = within(await region(/Claude/)).getByLabelText(/limit/i);
    await userEvent.clear(input);
    await userEvent.type(input, '12.5{Enter}');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/tuning/limit', body: { value: 12.5 } });
  });

  test('models are chosen with their expected cost', async () => {
    const { server } = showSettings();
    const select = within(await region(/Claude/)).getByLabelText('Grouping and ranking') as HTMLSelectElement;
    expect([...select.options].map((o) => o.textContent)).toEqual(['Haiku 5.5, about $0.45 a month', 'Sonnet 5.6, about $9.00 a month', 'Opus 5.5, about $18.00 a month']);
    expect(select.value).toBe('claude-opus-5-5');
    await userEvent.selectOptions(select, 'claude-sonnet-5-6');
    expect(server.sent[0]).toEqual({ method: 'PUT', url: '/api/tuning/models/edition', body: { value: 'claude-sonnet-5-6' } });
  });

  test('without enough use no cost is claimed', async () => {
    showSettings({ steps: [{ step: 'edition', model: 'claude-opus-5-5', costs: costs.map((c) => ({ ...c, perMonth: null })) }] });
    const select = within(await region(/Claude/)).getByLabelText('Grouping and ranking') as HTMLSelectElement;
    expect(select.options[0]!.textContent).toBe('Haiku 5.5');
  });
});

describe('story', () => {
  const why = { reason: 'Widely covered', weights: ['Blog: Boost, set for Ann'] };

  test('more and less like this can be given and taken back', async () => {
    const { server } = open('/story/a', { '/api/stories/a': story('a', { feedback: 0, why }) });
    await userEvent.click(await screen.findByRole('button', { name: 'More like this' }));
    expect(screen.getByRole('button', { name: 'More like this' }).getAttribute('aria-pressed')).toBe('true');
    await userEvent.click(screen.getByRole('button', { name: 'Less like this' }));
    await userEvent.click(screen.getByRole('button', { name: 'Less like this' }));
    expect(server.sentTo('/api/feedback/a').map((s) => s.body)).toEqual([{ value: 1 }, { value: -1 }, { value: 0 }]);
  });

  test('earlier feedback is shown', async () => {
    open('/story/a', { '/api/stories/a': story('a', { feedback: -1, why }) });
    expect((await screen.findByRole('button', { name: 'Less like this' })).getAttribute('aria-pressed')).toBe('true');
  });

  test('says why it is here', async () => {
    open('/story/a', { '/api/stories/a': story('a', { feedback: 0, why }) });
    const box = await screen.findByRole('region', { name: /Why it’s here/ });
    expect(box.textContent).toContain('Widely covered');
    expect(box.textContent).toContain('Blog: Boost, set for Ann');
  });

  test('says nothing when there is nothing to say', async () => {
    open('/story/a', { '/api/stories/a': story('a', { feedback: 0, why: { reason: '', weights: [] } }) });
    await screen.findByRole('heading', { level: 1 });
    expect(screen.queryByRole('region', { name: /Why it’s here/ })).toBeNull();
  });
});
