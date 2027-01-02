import { useEffect, useEffectEvent, useState } from 'react';
import {
  chooseRecording,
  orderRecording,
  PanelClosed,
  type RecordingOfText,
  type RecordingOrder,
  readCredits,
  readRecordingsOf,
} from '@/api/admin';
import { useSound } from '@/app/services';
import { useCheck } from './CheckData';
import type { Entry } from './entries';
import { makeRecording } from './making';
import { type HowMade, LOST, orderOf, PROBLEMS } from './order';
import { useAdmin } from './useAdmin';

type Loaded = {
  /** The newest first. */
  recordings: RecordingOfText[];
  /** Not without the key of ElevenLabs, which only the live site has. */
  canMake: boolean;
};

/** All recordings that it can play: hearing them, making another one, and choosing the one for the course. */
export function useRecordings(entry: Entry) {
  const { reload, noteNew } = useCheck();
  const { close } = useAdmin();
  const sound = useSound();
  const [loaded, setLoaded] = useState<Loaded | 'failed' | null>(null);
  const [busy, setBusy] = useState<'making' | 'choosing' | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [news, setNews] = useState<string | null>(null);
  /** Nobody knows what became of it, because the connection was gone. */
  const [lost, setLost] = useState<RecordingOrder | null>(null);

  /** @returns Whether it went well. */
  async function attempt(what: () => Promise<unknown>, onFailed: () => void) {
    try {
      await what();
      return true;
    } catch (error) {
      if (error instanceof PanelClosed) close(error.why);
      else onFailed();
      return false;
    }
  }

  const start = useEffectEvent(() =>
    attempt(
      async () => {
        const [recordings, { canMake }] = await Promise.all([
          readRecordingsOf(entry.lt, entry.inTalksBy),
          readCredits(),
        ]);
        setLoaded({ recordings, canMake });
      },
      () => setLoaded('failed'),
    ),
  );
  useEffect(() => void start(), []);

  function begin(what: 'making' | 'choosing') {
    setBusy(what);
    setProblem(null);
    setNews(null);
  }

  /** @returns The hash of the new one, if there is one. */
  const make = (how: HowMade) => finish(orderOf(how, entry.lt));
  /** Asks what became of the one that was lost, which costs nothing if it was made. */
  const lookAgain = () => (lost ? finish(lost) : Promise.resolve(null));

  async function finish(order: RecordingOrder): Promise<string | null> {
    begin('making');
    let hash: string | null = null;
    await attempt(
      async () => {
        const made = await makeRecording(order, { send: orderRecording });
        setLost(made ? null : order);
        if (!made) return setProblem(LOST);
        if (made.problem) setProblem(PROBLEMS[made.problem]);
        const { recording } = made;
        if (!recording) return;
        hash = recording.hash;
        const one = {
          recording,
          addedAt: new Date().toISOString(),
          isSpoken: false,
          reads: order.reads,
          madeFrom: null,
        };
        setLoaded((now) =>
          now && now !== 'failed' ? { ...now, recordings: [one, ...now.recordings] } : now,
        );
        noteNew(entry, recording);
        setNews('The new one is there.');
        void sound.playFile(recording.hash).then((isPlayed) => {
          if (!isPlayed) setProblem('The sound didn’t load. Press its speaker to try again.');
        });
      },
      () => setProblem('That didn’t work. Nothing was made, and it cost nothing.'),
    );
    setBusy(null);
    return hash;
  }

  async function choose(hash: string) {
    begin('choosing');
    const isChosen = await attempt(
      () => chooseRecording({ lineId: entry.lineId, text: entry.lt, hash, inTalksBy: entry.inTalksBy }),
      () => setProblem('That wasn’t saved. Check your connection and try again.'),
    );
    if (isChosen) {
      setNews('Learners hear this one now.');
      setLoaded((now) =>
        now && now !== 'failed'
          ? {
              ...now,
              recordings: now.recordings.map((one) => ({ ...one, isSpoken: one.recording.hash === hash })),
            }
          : now,
      );
      // It's saved already. If only this fails, the list is a little old.
      await attempt(reload, () => {});
    }
    setBusy(null);
  }

  return { loaded, busy, problem, news, isLost: !!lost, make, lookAgain, choose };
}
