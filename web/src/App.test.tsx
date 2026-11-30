import { screen } from '@testing-library/react';
import { front, open, tile } from './testing';

test('the app opens on the front page', async () => {
  open('/', { '/api/front': front([tile('a')]) });
  expect(await screen.findByRole('link', { name: 'Story a' })).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Your feed' }).getAttribute('href')).toBe('/');
});
