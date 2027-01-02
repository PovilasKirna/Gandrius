import { useNavigate, useSearch } from '@tanstack/react-router';
import type { ReactNode } from 'react';
import type { HistoryEntry, HistoryPart, Recording } from '@/api/admin';
import { useIsWide } from '@/layout/useMedia';
import { useTitle } from '@/layout/useTitle';
import { ErrorPage } from '@/pages/ErrorPage';
import { LoadingPage } from '@/pages/LoadingPage';
import { Button } from '@/ui/Button';
import { Input } from '@/ui/Input';
import { Problem } from '@/ui/Problem';
import { Toggle } from '@/ui/Toggle';
import { AdminHeader } from './AdminFrame';
import { ChangedLine } from './ChangedLine';
import { type HistorySearch, PARTS, readHistorySearch } from './historySearch';
import { inWords, LEFT } from './historyWords';
import { WAYS } from './order';
import { useHistory } from './useHistory';
import { dayOf, voiceName } from './words';

/** Who changed what, in every part of the panel. */
export function HistoryPage() {
  const search = readHistorySearch(useSearch({ strict: false }));
  const navigate = useNavigate();
  const { page, isFailed, isReading, again, more } = useHistory(search);
  useTitle('History');
  if (!page) return isFailed ? <ErrorPage as="div" onRetry={again} /> : <LoadingPage as="div" />;

  const change = (changed: HistorySearch) =>
    void navigate({
      to: '/admin/history',
      search: readHistorySearch({ ...search, ...changed }),
      replace: true,
    });
  return (
    <div className="flex flex-1 flex-col gap-5 px-5 pt-4 pb-10 lg:gap-6 lg:px-8 lg:pt-7.5">
      <AdminHeader title="History" detail="Who changed what. Nobody can change this list." />
      <div className="flex gap-3 max-lg:flex-col lg:items-center">
        <div className="lg:flex-1">
          <Input
            type="search"
            aria-label="Find a line or a person"
            placeholder="Find a line or a person"
            value={search.words ?? ''}
            onChange={({ target }) => change({ words: target.value })}
          />
        </div>
        <fieldset className="flex flex-wrap gap-2">
          <legend className="sr-only">What to show</legend>
          <Toggle pressed={!search.part} onClick={() => change({ part: undefined })}>
            Everything
          </Toggle>
          {(Object.keys(PARTS) as HistoryPart[]).map((part) => (
            <Toggle key={part} pressed={search.part === part} onClick={() => change({ part })}>
              {PARTS[part]}
            </Toggle>
          ))}
        </fieldset>
      </div>
      {[...byDay(page.entries)].map(([day, entries]) => (
        <Day key={day} entries={entries} />
      ))}
      {!page.entries.length && !isReading && (
        <p role="status">
          {search.words || search.part ? 'Nothing here fits that.' : 'Nothing has happened yet.'}
        </p>
      )}
      {isFailed && <Problem>That didn’t load. Try again.</Problem>}
      {(isFailed || page.before) && (
        <Button
          variant="secondary"
          size="fit"
          className="mx-auto"
          disabled={isReading}
          onClick={isFailed ? again : more}
        >
          {isFailed ? 'Try again' : 'Show earlier days'}
        </Button>
      )}
    </div>
  );
}

/** The day of whoever looks, not of the server. */
function byDay(entries: HistoryEntry[]): Map<string, HistoryEntry[]> {
  const days = new Map<string, HistoryEntry[]>();
  for (const entry of entries) {
    const day = new Date(entry.at).toDateString();
    days.set(day, [...(days.get(day) ?? []), entry]);
  }
  return days;
}

function Day({ entries }: { entries: HistoryEntry[] }) {
  const wide = useIsWide();
  const [first] = entries;
  if (!first) return null;
  const isToday = new Date(first.at).toDateString() === new Date().toDateString();
  const day = isToday ? 'Today' : dayOf(first.at);
  return (
    <section aria-label={day} className="flex flex-col gap-1">
      <h2 className="text-lg font-bold">{day}</h2>
      <table className="w-full border-collapse text-left">
        <thead className="border-b-2 border-line text-sm text-muted max-lg:sr-only">
          <tr>
            <th className="w-[12%] py-2 pr-4 font-semibold">When</th>
            {wide && <th className="w-[16%] py-2 pr-4 font-semibold">Who</th>}
            <th className="w-[30%] py-2 pr-4 font-semibold">What</th>
            {wide && <th className="py-2 font-semibold">Before and after</th>}
          </tr>
        </thead>
        <tbody>
          {entries.map((entry, place) => {
            const { by, what } = inWords(entry);
            const time = new Date(entry.at).toLocaleTimeString('en-GB', {
              hour: '2-digit',
              minute: '2-digit',
            });
            return (
              // Two people can do the same at the same time, and rows only come in at the end.
              // biome-ignore lint/suspicious/noArrayIndexKey: see above
              <tr key={place} className="border-b-2 border-line align-top last:border-0">
                <th scope="row" className="w-16 py-3 pr-4 font-semibold tabular-nums">
                  {time}
                </th>
                {wide && <td className="py-3 pr-4 wrap-anywhere">{by}</td>}
                {wide && <td className="py-3 pr-4">{what}</td>}
                <td className="py-3 leading-snug wrap-anywhere">
                  {!wide && (
                    <span className="block text-muted">
                      {by}: {what.toLowerCase()}
                    </span>
                  )}
                  <Changed entry={entry} />
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </section>
  );
}

function Changed({ entry }: { entry: HistoryEntry }): ReactNode {
  const { kind, about, lineId, topicId, changes, note, recordingBefore, recordingAfter } = entry;
  if (kind === 'release-made-live' || kind === 'went-back-to-release') return note;
  if (kind === 'lines-checked') return <span lang="lt">{about ?? 'Lines that are gone'}</span>;
  const subject = lineId ?? topicId;
  if (subject) return <ChangedLine text={about ?? subject} changes={changes ?? []} />;
  if (kind === 'word-allowed') return <span lang="lt">{about}</span>;
  if (kind !== 'recording-chosen' && kind !== 'recording-added') return about ?? LEFT;
  return (
    <>
      <span lang="lt" className="block">
        {about}
      </span>
      {recordingBefore && (
        <s className="block text-sm text-muted">
          <span className="sr-only">Before: </span>
          {madeHow(recordingBefore)}
        </s>
      )}
      {recordingAfter && <span className="block text-sm">{madeHow(recordingAfter)}</span>}
    </>
  );
}

const madeHow = ({ voice, way }: Recording) => `${voiceName(voice)}, ${WAYS[way].toLowerCase()}`;
