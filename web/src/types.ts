export type TileData = {
  storyId: string; title: string; subtitle: string; topic: string; posts: number; developing: boolean; needsAction: boolean;
  outlets: string[]; image: string | null; link: string | null; newest: string; isUpdated: boolean; isRead: boolean;
};
export type LeftOutItem = { itemId: string; title: string; link: string | null; outlet: string; reason: string; category: string; isKept: boolean; isRead: boolean };
export type DayInMenu = { date: string; stories: number };
export type FrontData = { tiles: TileData[]; leftOut: LeftOutItem[]; newest: string | null; canUndo: boolean; saved: number; days: DayInMenu[] };
/** What was read already when the page was loaded is only among the read items. What is read after that stays until the next time. */
export const unread = (front: FrontData) => front.tiles.filter((t) => !t.isRead);
export type DayData = {
  date: string; tiles: TileData[];
  items: { id: string; title: string; link: string | null; outlet: string; published: string; storyId: string | null; isRead: boolean }[];
};
/** `isRead` says that the original was opened. */
export type Source = { itemId: string; outlet: string; title: string; link: string | null; excerpt: string; published: string; isPost: boolean; isNew: boolean; isRead: boolean };
export type StoryData = {
  id: string; title: string; subtitle: string; topic: string; developing: boolean; needsAction: boolean; image: string | null; updated: string;
  summary: string | null; fromExcerpts: boolean; isSaved: boolean; sources: Source[];
  feedback: number; why: { reason: string; weights: string[] };
  explainer: ExplainerData | null; explainerIsDue: boolean;
};
export type ExplainerData = {
  inShort: string;
  sections: { title: string; paragraphs: string[]; points: string[]; code: string }[];
  diagram: { title: string; inOrder: boolean; boxes: { name: string; text: string }[]; caption: string } | null;
  numbers: { value: string; label: string }[]; forYou: string; uncertain: string;
};
/** One part of what was read. `next` is where the following one starts. */
export type ReadData = ListData & { next: string | null };
/** The saved or the read stories. */
export type ListData = { stories: { id: string; title: string; subtitle: string; topic: string; image: string | null; updated: string; isRead: boolean; posts: number; outlets: string[] }[] };
export type Spending = { total: number; limit: number; limitReached: boolean; steps: { step: string; calls: number; cost: number }[] };
/** Who is reading. Nobody signs in on the laptop. */
export type Me = { isSetUp: boolean; email: string; isAdministrator: boolean; isSignedIn: boolean };
/** The reader's own keys, of which only the ends are known here. */
export type Keys = { claude: { ending: string } | null; x: { ending: string } | null };
