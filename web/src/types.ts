export type TileData = {
  storyId: string; title: string; subtitle: string; topic: string; posts: number; developing: boolean; needsAction: boolean;
  outlets: string[]; image: string | null; link: string | null; newest: string; isUpdated: boolean; isRead: boolean;
};
export type LeftOutItem = { itemId: string; title: string; link: string | null; outlet: string; reason: string; category: string; isKept: boolean };
export type DayInMenu = { date: string; stories: number };
export type FrontData = { tiles: TileData[]; leftOut: LeftOutItem[]; newest: string | null; canUndo: boolean; saved: number; days: DayInMenu[] };
export type DayData = {
  date: string; tiles: TileData[];
  items: { id: string; title: string; link: string | null; outlet: string; published: string; storyId: string | null }[];
};
export type Source = { outlet: string; title: string; link: string | null; excerpt: string; published: string; isPost: boolean; isNew: boolean };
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
export type SavedData = { stories: { id: string; title: string; subtitle: string; topic: string; image: string | null; updated: string; isRead: boolean; posts: number; outlets: string[] }[] };
export type Spending = { total: number; limit: number; limitReached: boolean; steps: { step: string; calls: number; cost: number }[] };
/** Who is reading. Nobody signs in on the laptop. */
export type Me = { email: string | null; isAdministrator: boolean; isSignedIn: boolean };
