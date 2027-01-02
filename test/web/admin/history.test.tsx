import { fakeAccount } from '@test/helpers/fakes';
import { renderAt } from '@test/helpers/renderAt';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, test, vi } from 'vitest';
import type { HistoryEntry, HistoryPage } from '@/api/admin';
import { ONA } from './lines';

const entry = (kind: HistoryEntry['kind'], more: Partial<HistoryEntry> = {}): HistoryEntry => ({
  kind,
  at: '2025-12-28T18:42:00Z',
  by: 'Ona',
  isByServer: false,
  ...more,
});

/** Opens the page with a server that has an answer for each query. */
async function open(
  answers: Record<string, HistoryPage | 503>,
  { path = '/admin/history', wide = true } = {},
) {
  const asked: string[] = [];
  vi.stubGlobal('fetch', async (request: Request) => {
    const { pathname, search } = new URL(request.url);
    if (pathname === '/api/admin/me')
      return Response.json({ learner: ONA, name: 'Ona', role: 'admin', rights: ['see-history'] });
    const query = decodeURIComponent(search).replace(/[?&]zone=[^&]+/, '');
    asked.push(query);
    const answer = answers[query] ?? 503;
    return answer === 503 ? new Response(null, { status: 503 }) : Response.json(answer);
  });
  await renderAt(path, { wide, account: fakeAccount(null).service });
  await screen.findByRole('heading', { name: 'History' });
  return { asked, answers };
}

const cells = () => screen.getAllByRole('row').map((row) => row.textContent);

afterEach(() => {
  vi.unstubAllGlobals();
  localStorage.clear();
  sessionStorage.clear();
});

test('it says who did what, in words', async () => {
  const recording = { text: 'dovana', hash: 'a', voice: 'alice', way: 'list' } as const;
  const entries = [
    entry('recording-chosen', {
      about: 'dovana',
      recordingBefore: recording,
      recordingAfter: { ...recording, voice: 'zilvinas', way: 'alone' },
    }),
    entry('recording-chosen', { about: 'Labas!', recordingAfter: recording, isInTalks: true }),
    entry('recording-added', { isWithClaude: true, about: 'Koks oras?', recordingAfter: recording }),
    entry('lines-checked', { by: 'Jonas', about: 'Mano šeima', lines: 24 }),
    entry('topic-added', { isWithClaude: true, about: 'Mano oda', topicId: 'mano-oda', changes: [] }),
    entry('role-given', { by: null, isByServer: true, about: 'Rūta', roleAfter: 'admin' }),
    entry('role-taken', { by: null, about: null, roleBefore: 'editor' }),
    entry('release-made-live', { by: null, isByServer: true, release: 14, at: '2025-12-27T12:00:00Z' }),
  ];
  await open({ '': { entries, before: null } });

  const day = screen.getByRole('region', { name: '28 December 2025' });
  const [, ...rows] = within(day).getAllByRole('row');
  const words = rows.map((row) =>
    within(row)
      .getAllByRole('cell')
      .map((cell) => cell.textContent),
  );
  expect(words).toEqual([
    ['Ona', 'Chose a recording', 'dovanaBefore: Alice, from a list of wordsŽilvinas, alone'],
    ['Ona', 'Chose a recording for talks', 'Labas!Alice, from a list of words'],
    ['Ona, with Claude', 'Added a recording', 'Koks oras?Alice, from a list of words'],
    ['Jonas', 'Checked 24 lines', 'Mano šeima'],
    ['Ona, with Claude', 'Made a topic', 'Mano oda'],
    ['A command', 'Made someone an admin', 'Rūta'],
    ['Someone who left', 'Took a role away', 'Someone who left'],
  ]);
  expect(screen.getByRole('region', { name: '27 December 2025' })).toHaveTextContent(
    'A deploymentReleased version 14',
  );
  expect(screen.queryByRole('button', { name: 'Show earlier days' })).not.toBeInTheDocument();
});

test('earlier days come below, also when the first try fails', async () => {
  const { answers } = await open({
    '': { entries: [entry('signed-out', { about: 'Lina' })], before: '2025-12-14T00:00:00Z' },
  });
  await userEvent.click(screen.getByRole('button', { name: 'Show earlier days' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('That didn’t load.');
  expect(cells()).toHaveLength(2);

  answers['?before=2025-12-14T00:00:00Z'] = {
    entries: [entry('role-taken', { about: 'Jonas' })],
    before: null,
  };
  await userEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText('Took a role away')).toBeInTheDocument();
  expect(screen.getByText('Signed someone out everywhere')).toBeInTheDocument();
});

test('on a phone, each column still has its heading', async () => {
  await open({ '': { entries: [entry('signed-out', { about: 'Lina' })], before: null } }, { wide: false });
  expect(screen.getAllByRole('columnheader').map(({ textContent }) => textContent)).toEqual(['When', 'What']);
  expect(screen.getByRole('cell')).toHaveTextContent('Ona: signed someone out everywhereLina');
});

test('a release says who made it and what is new, and going back says so', async () => {
  const entries = [
    entry('went-back-to-release', { by: null, isByServer: true, release: 14 }),
    entry('release-made-live', { release: 15, note: 'Better English' }),
  ];
  await open({ '': { entries, before: null } });
  expect(screen.getByRole('row', { name: /A command Went back to version 14/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /Ona Released version 15 Better English/ })).toBeInTheDocument();
});

test('a changed line shows what was changed in it', async () => {
  const about = 'Nemėgstu {pienas:gen}.';
  const entries = [
    entry('line-changed', {
      about: 'žąsis',
      lineId: 'w-zasis',
      changes: [{ field: 'lithuanian', before: 'zasis', after: 'žąsis' }],
    }),
    entry('line-changed', {
      about,
      lineId: 'd-pienas',
      changes: [{ field: 'avoid', before: 'dat', after: null }],
    }),
    entry('line-taken-out', { about: 'katė', lineId: 'w-kate', changes: [] }),
    entry('word-allowed', { about: 'Gandriukas' }),
  ];
  await open({ '': { entries, before: null } });

  expect(cells().slice(1)).toEqual([
    expect.stringMatching(/Changed a line.*LithuanianBefore: zasisžąsis$/),
    expect.stringMatching(
      /Changed a line.*Nemėgstu {pienas:gen}\.Endings to leave outBefore: datNothing now$/,
    ),
    expect.stringMatching(/Took a line out.*katė$/),
    expect.stringMatching(/Said that a word is right.*Gandriukas$/),
  ]);
});

test('a topic shows its name and what was changed in it', async () => {
  const entries = [
    entry('topic-changed', {
      ...{ about: 'Skaičiai', topicId: 'skaiciai' },
      changes: [{ field: 'place', before: 'Level 1, the first one', after: 'Level 1, after Maistas' }],
    }),
    entry('topic-added', { about: 'Skaičiai', topicId: 'skaiciai', changes: [] }),
  ];
  await open({ '': { entries, before: null } });
  expect(cells().slice(1)).toEqual([
    expect.stringMatching(
      /Changed a topic.*SkaičiaiPlaceBefore: Level 1, the first oneLevel 1, after Maistas$/,
    ),
    expect.stringMatching(/Made a topic.*Skaičiai$/),
  ]);
});

test('the part and the words are in the address and ask the server', async () => {
  const nothing = { entries: [], before: null };
  const { asked } = await open(
    { '?part=course': nothing, '?part=people': nothing, '?part=people&words=lina': nothing },
    { path: '/admin/history?part=course' },
  );
  expect(screen.getByRole('button', { name: 'Course' })).toHaveAttribute('aria-pressed', 'true');
  await userEvent.click(screen.getByRole('button', { name: 'People' }));
  await userEvent.type(screen.getByRole('searchbox', { name: 'Find a line or a person' }), 'lina');
  await waitFor(() => expect(asked.at(-1)).toBe('?part=people&words=lina'));
  expect(asked.length).toBeLessThanOrEqual(3);
  expect(await screen.findByText('Nothing here fits that.')).toBeInTheDocument();
});
