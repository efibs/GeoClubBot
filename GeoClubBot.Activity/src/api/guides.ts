import { apiBase } from '../config';
import { request } from './client';

/**
 * Opens a guide and returns the address of its page. The address holds the viewer's ticket: the
 * page's own requests cannot carry the bearer token.
 */
export async function openGuide(key: string): Promise<string> {
  const { path } = await request<{ path: string }>(`/guides/${encodeURIComponent(key)}/session`, {
    method: 'POST',
  });
  return `${apiBase}${path}`;
}
