/** Says that the server is being waited for. After a new version starts, its first answer can take a while. */
export const Loading = ({ children = 'Loading…' }: { children?: string }) => (
  <div role="status" className="notice busy"><span className="spinner" aria-hidden="true" /><b>{children}</b></div>
);
