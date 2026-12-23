import { useEffect, useState, type AnchorHTMLAttributes, type MouseEvent } from 'react';

export function go(path: string) {
  window.history.pushState({ from: window.location.pathname }, '', path);
  window.dispatchEvent(new PopStateEvent('popstate'));
}

/** The page of the app that led to this one. The browser keeps it with the page, also when it is loaded again. */
export const cameFrom = () => (window.history.state as { from?: string } | null)?.from ?? '/';

export function usePath() {
  const [path, setPath] = useState(window.location.pathname);
  useEffect(() => {
    const update = () => setPath(window.location.pathname);
    window.addEventListener('popstate', update);
    return () => window.removeEventListener('popstate', update);
  }, []);
  return path;
}

/** A link within the app. Opening it in a new tab works as everywhere. */
export function Link({ href, onClick, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { href: string }) {
  const click = (e: MouseEvent<HTMLAnchorElement>) => {
    onClick?.(e);
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    go(href);
    window.scrollTo?.(0, 0);
  };
  return <a href={href} onClick={click} {...rest} />;
}
