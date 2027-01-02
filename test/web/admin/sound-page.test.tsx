import { fakeAccount } from '@test/helpers/fakes';
import { renderAt } from '@test/helpers/renderAt';
import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, test, vi } from 'vitest';
import type { Recording, RecordingMade, RecordingOrder, Right } from '@/api/admin';
import type { Sound } from '@/app/services';
import { line, ONA, saved, topics } from './lines';

const CAKE = line('t', 'tortas', 'birthday cake');
const first: Recording = { text: 'tortas', hash: 'sound-t', voice: 'jessica', way: 'alone', number: 1 };
const fresh: Recording = { text: 'tortas', hash: 'sound-new', voice: 'rima', way: 'words-before' };

type Options = {
  rights?: Right[];
  canMake?: boolean;
  /** What making one gives. */
  made?: Partial<RecordingMade>;
  sound?: Partial<Sound>;
  wide?: boolean;
  /** Someone found it right, so the page isn't opened from the list of those that sound wrong. */
  rightNote?: string;
  /** It came as a file. */
  madeFrom?: string | null;
};

/** The page for "tortas", which has one recording that sounds wrong. */
async function open({
  rights,
  canMake = true,
  made,
  sound,
  wide = true,
  rightNote,
  madeFrom = null,
}: Options = {}) {
  const orders: RecordingOrder[] = [];
  const chosen: object[] = [];
  let spoken = first;
  vi.stubGlobal('fetch', async (request: Request) => {
    const { pathname } = new URL(request.url);
    if (request.method === 'POST') {
      orders.push(await request.json());
      return Response.json({ recording: fresh, problem: null, credits: 23, ...made });
    }
    if (request.method === 'PUT') {
      chosen.push(await request.json());
      spoken = fresh;
      return new Response(null, { status: 204 });
    }
    const answers: Record<string, unknown> = {
      '/api/admin/me': {
        learner: ONA,
        name: 'Ona',
        role: 'admin',
        rights: rights ?? ['check-lines', 'make-recordings'],
      },
      '/api/admin/lines': { topics, lines: [{ ...CAKE, recording: spoken }] },
      '/api/admin/checks': [
        saved('1', 't', 'sound', { isRight: !!rightNote, note: rightNote ?? 'like English' }),
      ],
      '/api/admin/recordings': [
        { recording: first, addedAt: '2026-12-12T10:00:00Z', isSpoken: true, reads: null, madeFrom },
      ],
      '/api/admin/recordings/credits': { canMake, used: [] },
    };
    return Response.json(answers[pathname]);
  });
  const page = await renderAt(rightNote ? '/admin/check/sound/t' : '/admin/check/list?show=sound', {
    wide,
    sound,
    account: fakeAccount(null).service,
  });
  if (!rights && !rightNote)
    await userEvent.click(
      await screen.findByRole('link', { name: `${wide ? 'Open' : 'Make one'} the recordings of tortas` }),
    );
  return { ...page, orders, chosen };
}

const press = async (name: string | RegExp) => userEvent.click(await screen.findByRole('button', { name }));

afterEach(() => {
  vi.unstubAllGlobals();
  localStorage.clear();
});

test('a new one is made for the price on the button, played, and only then chosen', async () => {
  const { orders, chosen, sound } = await open();
  expect(await screen.findByRole('heading', { name: 'tortas' })).toBeInTheDocument();
  expect(screen.getByText('Jonas: “like English”')).toBeInTheDocument();
  expect(screen.getByRole('listitem')).toHaveTextContent('Jessica, the first one');
  expect(screen.getByRole('listitem')).toHaveTextContent('In the course');

  await press('Make a new one, 23 credits');
  expect(orders).toMatchObject([
    { text: 'tortas', voice: 'rima', way: 'words-before', reads: 'Čia yra tortas. Tortas.', credits: 23 },
  ]);
  const [newest, before] = await waitFor(() => {
    const items = screen.getAllByRole('listitem');
    expect(items).toHaveLength(2);
    return items as [HTMLElement, HTMLElement];
  });
  expect(sound.playFile).toHaveBeenCalledWith('sound-new');
  // The usual way and the usual words say nothing new.
  expect(newest).toHaveTextContent(/Rima just now\s*Use this one$/);
  expect(before).toHaveTextContent(
    /Jessica, the first one 12 December 2026\s*Alone\s*Sounds wrong\s*In the course$/,
  );
  expect(chosen).toEqual([]);

  await userEvent.click(within(newest).getByRole('button', { name: 'Use this one' }));
  expect(await within(newest).findByText('In the course')).toBeInTheDocument();
  expect(within(before).queryByText('In the course')).not.toBeInTheDocument();
  expect(chosen).toEqual([{ lineId: 't', text: 'tortas', hash: 'sound-new', inTalksBy: null }]);
  expect(screen.getByText('Learners hear this one now.')).toBeInTheDocument();

  await userEvent.click(screen.getByRole('link', { name: 'Back to the list: Sounds wrong' }));
  expect(await screen.findByText('0 lines')).toBeInTheDocument();
});

test('a note that’s under the title isn’t in the row as well', async () => {
  await open();
  expect(await screen.findByText('Jonas: “like English”')).toBeInTheDocument();
  expect(screen.getByRole('listitem')).not.toHaveTextContent('like English');
});

test('a note that isn’t under the title is in the row, also for the one in the course', async () => {
  await open({ rightNote: 'a bit fast' });
  expect(await screen.findByRole('listitem')).toHaveTextContent(/Sounds right\s*a bit fast/);
});

test('one that came as a file says what it was made from, and not how it was read', async () => {
  await open({ madeFrom: '"Tor" from one recording, the rest from another' });
  const row = await screen.findByRole('listitem');
  expect(row).toHaveTextContent('Made from: "Tor" from one recording, the rest from another');
  expect(row).not.toHaveTextContent('Alone');
});

test('another way, voice and sentence change the price, and a mistake costs nothing', async () => {
  const { orders } = await open();
  await userEvent.click(await screen.findByRole('radio', { name: /^In a sentence/ }));
  await press('Žilvinas');
  const reads = screen.getByLabelText('The voice reads');
  await userEvent.clear(reads);
  await userEvent.type(reads, 'Tortas skanus.');
  await press('Make a new one, 14 credits');
  expect(screen.getByRole('alert')).toHaveTextContent('Say what the sentence means in English.');
  expect(orders).toEqual([]);

  await userEvent.type(screen.getByLabelText('What it means in English'), 'The cake is tasty.');
  await press('Make a new one, 14 credits');
  await waitFor(() =>
    expect(orders).toMatchObject([
      { voice: 'zilvinas', way: 'sentence', reads: 'Tortas skanus.', meaning: 'The cake is tasty.' },
    ]),
  );
});

test('when it can’t be made, the page says why and what it cost', async () => {
  await open({ made: { recording: null, problem: 'no-credits' } });
  await press(/^Make a new one/);
  expect(await screen.findByRole('alert')).toHaveTextContent('There are no credits left for this month');
  expect(screen.getAllByRole('listitem')).toHaveLength(1);
});

test('when the connection was gone for too long, it asks for the same one instead of paying again', async () => {
  const { orders } = await open({ made: { recording: null } });
  const button = await screen.findByRole('button', { name: /^Make a new one/ });
  vi.useFakeTimers({ shouldAdvanceTime: true });
  fireEvent.click(button);
  await act(() => vi.advanceTimersByTimeAsync(200_000));
  vi.useRealTimers();
  expect(screen.getByRole('alert')).toHaveTextContent('may be there already');
  const before = orders.length;
  await press('Look again');
  await waitFor(() => expect(orders.length).toBeGreaterThan(before));
  expect(new Set(orders.map(({ id }) => id)).size).toBe(1);
});

test('a new one that doesn’t play says so, and offers its speaker', async () => {
  await open({ sound: { playFile: async () => false } });
  await press(/^Make a new one/);
  expect(await screen.findByRole('alert')).toHaveTextContent('The sound didn’t load.');
  expect(screen.getAllByRole('listitem')).toHaveLength(2);
});

test('without the key nothing can be made, and the page says so', async () => {
  await open({ canMake: false });
  expect(await screen.findByRole('button', { name: /^Make a new one/ })).toBeDisabled();
  expect(screen.getByText(/This site doesn’t have the key/)).toBeInTheDocument();
});

test('someone who may only check doesn’t get there', async () => {
  const { go } = await open({ rights: ['check-lines'] });
  expect(await screen.findByRole('row', { name: /tortas/ })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: /the recordings of/ })).not.toBeInTheDocument();
  await go('/admin/check/sound/t');
  expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
});

test('on a phone, the lowest button is always the next step, and never pays by accident', async () => {
  const { orders } = await open({ wide: false });
  const lowest = () => screen.getByRole('contentinfo').querySelector('[data-slot=buttons] > :last-child');
  await press('Change how it’s made');
  const dialog = await screen.findByRole('dialog', { name: 'How to make it' });
  await userEvent.click(within(dialog).getByRole('radio', { name: /^Alone/ }));
  await userEvent.click(within(dialog).getByRole('button', { name: 'Make a new one, 7 credits' }));

  expect(await screen.findByRole('radio', { name: /^Rima/ })).toBeChecked();
  expect(screen.getByRole('radio', { name: /^Jessica, the first one .*In the course/ })).not.toBeChecked();
  expect(lowest()).toHaveTextContent('Use this one');
  await press('Use this one');
  await waitFor(() => expect(lowest()).toHaveTextContent('Back to the list'));
  expect(orders).toHaveLength(1);
});

test('a recording says what was typed for it, also once it’s in the course on a phone', async () => {
  await open({ wide: false });
  await press('Change how it’s made');
  const dialog = await screen.findByRole('dialog', { name: 'How to make it' });
  const reads = within(dialog).getByLabelText('The voice reads');
  await userEvent.clear(reads);
  await userEvent.type(reads, 'Čia yra tortas. TorTAS.');
  await userEvent.click(within(dialog).getByRole('button', { name: /^Make a new one/ }));
  expect(
    await screen.findByRole('radio', { name: /^Rima just now\s*Typed: Čia yra tortas\. TorTAS\.$/ }),
  ).toBeChecked();
  await press('Use this one');
  expect(
    await screen.findByRole('radio', { name: /Typed: Čia yra tortas\. TorTAS\.\s*In the course$/ }),
  ).toBeChecked();
});

test('closing the panel goes back to the button that opened it', async () => {
  await open({ wide: false });
  await press('Change how it’s made');
  await userEvent.keyboard('{Escape}');
  await waitFor(() => expect(screen.getByRole('button', { name: 'Change how it’s made' })).toHaveFocus());
});
