import { render } from '@testing-library/react';
import { App } from './App';

type Answer = unknown | ((init?: RequestInit) => unknown);

/** A stand-in for the server. Answers can be changed while a test runs, and every change sent is recorded. */
export class FakeServer {
  sent: { method: string; url: string; body: unknown }[] = [];

  constructor(public answers: Record<string, Answer>) {
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      const method = init?.method ?? 'GET';
      if (method !== 'GET') this.sent.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : undefined });
      const key = method === 'GET' ? url : `${method} ${url}`;
      const answer = this.answers[key];
      if (answer === undefined) return method === 'GET' ? new Response('', { status: 404 }) : new Response(null, { status: 204 });
      const value = await (typeof answer === 'function' ? answer(init) : answer);
      return value instanceof Response ? value : Response.json(value);
    });
  }

  sentTo(url: string) {
    return this.sent.filter((s) => s.url === url);
  }
}

export const tile = (id: string, more: object = {}) => ({
  storyId: id, title: `Story ${id}`, subtitle: `Subtitle of ${id}`, topic: 'AI', posts: 1, developing: false, needsAction: false,
  outlets: ['Example'], image: null, link: `https://example.com/${id}`, newest: '2026-11-28T05:00:00Z', isUpdated: false, isRead: false, ...more,
});

export const days = Array.from({ length: 7 }, (_, i) => ({ date: `2026-11-${28 - i}`, stories: 7 - i }));

export const front = (tiles: object[], more: object = {}) => ({
  tiles, leftOut: [], newest: '2026-11-28T05:00:00Z', canUndo: false, saved: 0, days, ...more,
});

export const story = (id: string, more: object = {}) => ({
  id, title: `Story ${id}`, subtitle: `Subtitle of ${id}`, topic: 'AI', developing: false, needsAction: false, image: null, updated: '2026-11-28T05:00:00Z',
  summary: 'The summary in a few sentences.', fromExcerpts: false, isSaved: false,
  sources: [{ itemId: 'i1', outlet: 'Example', title: 'The original', link: 'https://example.com/1', excerpt: 'An excerpt.', published: '2026-11-28T04:00:00Z', isPost: false, isNew: false, isRead: false }],
  feedback: 0, why: { reason: '', weights: [] }, explainer: null, explainerIsDue: false,
  ...more,
});

export const explainer = (more: object = {}) => ({
  of: 'x', sections: [{ title: 'What happened', paragraphs: ['It got faster.'], points: [], code: '' }], diagram: null, numbers: [], forYou: '', uncertain: '', inShort: 'It is faster.', ...more,
});

export const tuningBase = { topics: [], editionHour: 6, howMuch: 'Normal', perPerson: 5, learned: [], limit: 20, steps: [] };

export const xBase = { people: 0, monthlyLimit: 20, perDay: 10, spent: 0, isLimitReached: false, hasToken: true, nitter: false };

export const base = {
  '/api/sources/x': xBase,
  '/api/tuning': tuningBase,
  '/api/edition/build': { state: 'None' },
  '/api/status': { lastRun: { finished: '2026-11-28T05:00:00Z', newItems: 12, channels: 40, failed: 2 }, failing: [] },
  '/api/spending': { month: '2026-11', total: 1.5, limit: 20, limitReached: false, steps: [{ step: 'screen', calls: 30, cost: 1.5 }] },
  '/api/items': { days: [], leftOut: [] },
  '/api/saved': { stories: [] },
  '/api/read-stories': { stories: [], next: null },
};

export function open(path: string, answers: Record<string, Answer>) {
  window.history.replaceState(null, '', path);
  const server = new FakeServer({ ...base, ...answers });
  return { server, ...render(<App />) };
}
