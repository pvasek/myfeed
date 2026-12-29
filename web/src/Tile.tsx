import { useEffect, useRef } from 'react';
import { useOpened } from './opened';
import { Link } from './router';
import { plural } from './text';
import type { TileData } from './types';

const key = 'lastOpened';

export const lastOpened = () => {
  try { return sessionStorage.getItem(key); } catch { return null; }
};
export const rememberOpened = (id: string) => {
  try { sessionStorage.setItem(key, id); } catch { /* a convenience only */ }
};

export function Tile({ tile, size = 'small', isLast = false, marksRead = true }: { tile: TileData; size?: 'lead' | 'side' | 'small'; isLast?: boolean; marksRead?: boolean }) {
  const opened = useOpened();
  const isRead = marksRead && (tile.isRead || opened.ids.has(tile.storyId));
  const element = useRef<HTMLElement>(null);
  useEffect(() => {
    if (isLast) element.current?.scrollIntoView?.({ block: 'center' });
  }, [isLast]);

  const Heading = size === 'lead' ? 'h2' : 'h3';
  return (
    <article ref={element} className={`tile ${size}${tile.image ? '' : ' txt'}${isRead ? ' read' : ''}${isLast ? ' last' : ''}`}>
      {tile.image && <img className="pic" src={`/images/${tile.image}.jpg`} alt="" loading={size === 'lead' ? 'eager' : 'lazy'} />}
      <div className="body">
        <div className="kicker">
          {tile.topic && <span>{tile.topic}</span>}
          {tile.posts > 1 && <span className="chip">{plural(tile.posts, 'post')}</span>}
          {tile.needsAction && <span className="chip warn">Needs action</span>}
          {tile.developing && <span className="chip quiet">Developing</span>}
          {tile.isUpdated && <span className="chip quiet">Updated</span>}
          {isRead && <span className="chip quiet">Read</span>}
          {isLast && <span className="chip solid">Last opened</span>}
        </div>
        <Heading><Link className="stretch" href={`/story/${tile.storyId}`}>{tile.title}</Link></Heading>
        {tile.subtitle && <p>{tile.subtitle}</p>}
        <span className="meta foot">
          {tile.link
            ? <a href={tile.link} target="_blank" rel="noreferrer" onClick={() => opened.open(tile.storyId)} onAuxClick={(e) => e.button === 1 && opened.open(tile.storyId)}>{tile.outlets.join(', ')} ↗</a>
            : tile.outlets.slice(0, 3).join(', ') + (tile.outlets.length > 3 ? ` and ${tile.outlets.length - 3} more` : '')}
        </span>
      </div>
    </article>
  );
}
