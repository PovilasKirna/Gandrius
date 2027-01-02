import { Link, useParams } from '@tanstack/react-router';
import { useState } from 'react';
import type { RecordingOfText } from '@/api/admin';
import { useSound } from '@/app/services';
import { PageFooter } from '@/layout/Frame';
import { PlayButton } from '@/layout/Speaker';
import { useIsWide } from '@/layout/useMedia';
import { useTitle } from '@/layout/useTitle';
import { cn } from '@/lib/cn';
import { ErrorPage } from '@/pages/ErrorPage';
import { LoadingPage } from '@/pages/LoadingPage';
import { NotFoundPage } from '@/pages/NotFoundPage';
import { Button, Buttons } from '@/ui/Button';
import { Card, CardTitle } from '@/ui/Card';
import { Dialog, DialogContent, DialogTitle } from '@/ui/Dialog';
import { Icon } from '@/ui/Icon';
import { Problem } from '@/ui/Problem';
import { RadioCard } from '@/ui/RadioCard';
import { useCheck } from './CheckData';
import { useChoice } from './ChoiceFields';
import { SHOWN_NAMES } from './choice';
import type { Entry } from './entries';
import { HowFields } from './HowFields';
import { inCredits, nameOf, priceOf, problemWith, readsFor, usualWay, WAYS } from './order';
import { useAdmin } from './useAdmin';
import { useRecordings } from './useRecordings';
import { capital, kindOf, saidBy, voiceName, whenWas } from './words';

/** The recordings of one line: listen, make a new one, and choose the one that learners hear. */
export function SoundPage() {
  const { lineId } = useParams({ strict: false });
  const { entries } = useCheck();
  const { me } = useAdmin();
  const entry = entries.find(({ id, about }) => id === lineId && about !== 'text');
  if (!entry || !me.rights.includes('make-recordings')) return <NotFoundPage as="div" />;
  // Someone else can change what a line of a talk says, or who says it. Then it's about other recordings.
  const { id, lt, inTalksBy } = entry;
  return <Recordings key={`${id} ${inTalksBy} ${lt}`} entry={entry} />;
}

function Recordings({ entry }: { entry: Entry }) {
  const wide = useIsWide();
  const id = `${useParams({ strict: false }).lineId}-recording`;
  const { said } = useCheck();
  const choice = useChoice();
  const { loaded, busy, problem, news, isLost, make, lookAgain, choose } = useRecordings(entry);
  const [how, setHow] = useState(() => usualWay(entry));
  const [picked, setPicked] = useState<string | null>(null);
  const [isTold, setTold] = useState(false);
  const [isChanging, setChanging] = useState(false);
  useTitle('New recording');

  if (!loaded) return <LoadingPage as="div" />;
  if (loaded === 'failed') return <ErrorPage as="div" onRetry={() => location.reload()} />;

  const { recordings, canMake } = loaded;
  const wrongWithHow = problemWith(how, entry.lt);
  const price = inCredits(priceOf(how));
  const label = busy === 'making' ? 'Making it…' : isLost ? 'Look again' : `Make a new one, ${price}`;

  const pick = (hash: string | null) => hash && setPicked(hash);

  async function press() {
    if (isLost) return pick(await lookAgain());
    if (wrongWithHow) {
      setTold(true);
      setChanging(true);
      return;
    }
    setChanging(false);
    pick(await make(how));
  }
  const fields = (
    <HowFields
      text={entry.lt}
      inTalksBy={entry.inTalksBy}
      how={how}
      onChange={setHow}
      problem={isTold ? wrongWithHow : null}
    />
  );
  const messages = (
    <>
      {!canMake && (
        <p className="text-sm text-muted">
          New ones can’t be made here. This site doesn’t have the key for ElevenLabs.
        </p>
      )}
      {problem && <Problem>{problem}</Problem>}
      <p role="status" className="font-semibold text-right-ink empty:hidden">
        {news}
      </p>
    </>
  );

  if (wide)
    return (
      <div className="flex flex-1 flex-col gap-6 px-8 pt-7.5 pb-10">
        <header className="flex items-center justify-between gap-6">
          <div className="min-w-0">
            <BackLink />
            <h1 lang="lt" className="text-3xl leading-tight font-extrabold wrap-anywhere">
              {entry.lt}
            </h1>
            <Meaning entry={entry} />
          </div>
          <Button size="side" disabled={!canMake || !!busy} onClick={press}>
            {label}
          </Button>
        </header>
        <div className="hidden flex-col gap-2 has-[p:not(:empty)]:flex">{messages}</div>
        <div className="flex flex-wrap items-start gap-6">
          <Card className="min-w-0 flex-[1.6_1_420px]">
            <CardTitle>Recordings</CardTitle>
            <p className="text-muted">
              {recordings.length
                ? 'Learners hear the one that’s in the course. The others stay here.'
                : 'There are none yet.'}
            </p>
            <ul>
              {recordings.map((one) => (
                <li
                  key={one.recording.hash}
                  className="flex items-center gap-3.5 border-b-2 border-line py-3.5 last:border-0"
                >
                  <Play one={one} />
                  <div className="min-w-0 flex-1 leading-snug wrap-anywhere">
                    <b>
                      <Name one={one} />
                    </b>
                    <div className="text-sm text-muted">
                      <Details one={one} entry={entry} />
                    </div>
                  </div>
                  {one.isSpoken ? (
                    <InTheCourse />
                  ) : (
                    <Button
                      variant="secondary"
                      size="side"
                      disabled={!!busy}
                      onClick={() => choose(one.recording.hash)}
                    >
                      Use this one
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          </Card>
          <Card className="flex-[1_1_340px] gap-4.5">
            <CardTitle>How to make it</CardTitle>
            {fields}
          </Card>
        </div>
      </div>
    );

  const chosen =
    recordings.find(({ recording }) => recording.hash === picked) ??
    (recordings.some(({ isSpoken }) => isSpoken) ? recordings[0] : undefined);
  const canUse = !!chosen && !chosen.isSpoken;
  const isWrong = (one: RecordingOfText) => said.soundOf(one.recording.hash)?.isRight === false;
  // Someone who keeps pressing the lowest button shouldn't pay for more once a good one is in the course.
  const isDone = !canUse && recordings.some((one) => one.isSpoken && !isWrong(one));
  return (
    <div className="flex flex-1 flex-col gap-4.5 px-5 pt-4">
      <header className="flex min-h-11 items-center gap-1.5">
        <BackLink />
        <h1 className="flex-1 text-xl font-bold">New recording</h1>
      </header>
      <div>
        <h2 lang="lt" className="text-3xl leading-tight font-bold wrap-anywhere">
          {entry.lt}
        </h2>
        <Meaning entry={entry} />
      </div>
      <fieldset className="flex flex-1 flex-col gap-2.5">
        <legend className="sr-only">Which one</legend>
        {recordings.map((one) => (
          <RadioCard
            key={one.recording.hash}
            name={id}
            before={<Play one={one} />}
            title={<Name one={one} isPicked={one === chosen} />}
            detail={<Details one={one} entry={entry} isPicked={one === chosen} saysInTheCourse />}
            checked={one === chosen}
            onChange={() => setPicked(one.recording.hash)}
          />
        ))}
        {!recordings.length && <p className="text-muted">There are none yet.</p>}
      </fieldset>
      <PageFooter className="flex max-w-none flex-col gap-3 text-center">
        {messages}
        <Buttons>
          <Button variant="link" disabled={!canMake || !!busy || isLost} onClick={() => setChanging(true)}>
            Change how it’s made
          </Button>
          <Button
            variant={canUse || isDone ? 'secondary' : 'default'}
            disabled={!canMake || !!busy}
            onClick={press}
          >
            {!busy && !isLost && recordings.length > 1 ? `Try again, ${price}` : label}
          </Button>
          {canUse && (
            <Button disabled={!!busy} onClick={() => choose(chosen.recording.hash)}>
              <Icon name="check" size={20} weight={3} />
              Use this one
            </Button>
          )}
          {isDone && (
            <Button asChild>
              <Link to="/admin/check/list" search={choice}>
                Back to the list
              </Link>
            </Button>
          )}
        </Buttons>
      </PageFooter>
      <Dialog open={isChanging} onOpenChange={setChanging}>
        <DialogContent uninvited aria-describedby={undefined}>
          <DialogTitle>How to make it</DialogTitle>
          <div className="flex w-full flex-col gap-4.5 text-left">{fields}</div>
          <Button onClick={press}>{label}</Button>
        </DialogContent>
      </Dialog>
    </div>
  );
}

function BackLink() {
  const wide = useIsWide();
  const choice = useChoice();
  const name = SHOWN_NAMES[choice.show ?? 'left'];
  return (
    <div className="-ml-2.5 flex">
      <Button asChild variant={wide ? 'link' : 'ghost'} size={wide ? 'sm' : 'icon'}>
        <Link to="/admin/check/list" search={choice} aria-label={`Back to the list: ${name}`}>
          <Icon name="back" size={wide ? 18 : 24} />
          {wide && name}
        </Link>
      </Button>
    </div>
  );
}

/** What it means, and what someone found wrong with its sound. */
function Meaning({ entry }: { entry: Entry }) {
  const { said } = useCheck();
  const sound = entry.recording ? said.soundOf(entry.recording.hash) : undefined;
  const isWrong = sound?.isRight === false;
  return (
    <p className="text-lg leading-snug text-muted wrap-anywhere">
      {entry.en}
      {entry.inTalksBy && (
        <span className="block text-base">
          {kindOf(entry)}, by {voiceName(entry.inTalksBy)}
        </span>
      )}
      {isWrong && (
        <span className="block text-base">
          {saidBy({ sound, isWrong, isLeft: false }) ?? 'You'}:{' '}
          {sound.note ? `“${sound.note}”` : 'sounds wrong'}
        </span>
      )}
    </p>
  );
}

function Play({ one: { recording } }: { one: RecordingOfText }) {
  const sound = useSound();
  return <PlayButton text={nameOf(recording)} play={() => sound.playFile(recording.hash)} />;
}

type NameProps = {
  one: RecordingOfText;
  /** A picked card has its own colour for everything in it. */
  isPicked?: boolean;
};

type DetailsProps = NameProps & {
  entry: Entry;
  /** On a phone, where nothing else in the row says it. */
  saysInTheCourse?: boolean;
};

/** Whose voice it is, and when it was made. */
const Name = ({ one: { recording, addedAt }, isPicked }: NameProps) => (
  <>
    {nameOf(recording)}{' '}
    <span className={cn('text-sm font-normal', !isPicked && 'text-muted')}>{whenWas(addedAt)}</span>
  </>
);

/** Only what sets it apart from the others, because a line can have many. */
function Details({
  one: { recording, reads, madeFrom, isSpoken },
  entry,
  saysInTheCourse,
  isPicked,
}: DetailsProps) {
  const { said } = useCheck();
  const check = said.soundOf(recording.hash);
  const { way, says } = recording;
  // See Meaning. It only has what's wrong with the one in the course.
  const isUnderTitle = check?.isRight === false && recording.hash === entry.recording?.hash;
  const isUsual = way !== 'list' && reads === readsFor(way, entry.lt);
  return (
    <>
      {madeFrom ? (
        <span className="block">Made from: {madeFrom}</span>
      ) : (
        way !== usualWay(entry).way && <span className="block">{WAYS[way]}</span>
      )}
      {says && (
        <span lang="lt" className="block">
          {capital(says)}
        </span>
      )}
      {reads && !says && !isUsual && (
        <span className="block">
          Typed:{' '}
          <span lang="lt" className={cn(!isPicked && 'text-ink')}>
            {reads}
          </span>
        </span>
      )}
      {(check || (isSpoken && saysInTheCourse)) && (
        <span className="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1">
          {isSpoken && saysInTheCourse && <Tag look="right">In the course</Tag>}
          {check && (
            <Tag look={check.isRight ? 'right' : 'wrong'}>
              {check.isRight ? 'Sounds right' : 'Sounds wrong'}
            </Tag>
          )}
          {check?.note && !isUnderTitle && <span>{check.note}</span>}
        </span>
      )}
    </>
  );
}

const LOOKS = { right: 'bg-right text-right-ink', wrong: 'bg-wrong text-wrong-ink' };

const Tag = ({ look, children }: { look: keyof typeof LOOKS; children: string }) => (
  <span className={cn('rounded-md px-1.5 font-semibold', LOOKS[look])}>{children}</span>
);

const InTheCourse = () => (
  <span className="flex flex-none items-center gap-1.5 rounded-lg bg-right px-3 py-1.5 font-semibold text-right-ink">
    <Icon name="check" size={18} weight={3} />
    In the course
  </span>
);
