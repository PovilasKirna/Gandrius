import type { HistoryEntry } from '@/api/admin';

export const LEFT = 'Someone who left';

/** Who did it, and what it was. */
export function inWords({
  kind,
  by,
  isByServer,
  isWithClaude,
  roleAfter,
  lines,
  release,
  isInTalks,
}: HistoryEntry) {
  const who = by ?? (isByServer ? (kind === 'release-made-live' ? 'A deployment' : 'A command') : LEFT);
  const words: Record<HistoryEntry['kind'], string> = {
    'role-given': `Made someone an ${roleAfter}`,
    'role-taken': 'Took a role away',
    'signed-out': 'Signed someone out everywhere',
    'recording-chosen': isInTalks ? 'Chose a recording for talks' : 'Chose a recording',
    'recording-added': 'Added a recording',
    'line-added': 'Added a line',
    'line-changed': 'Changed a line',
    'line-taken-out': 'Took a line out',
    'line-brought-back': 'Brought a line back',
    'topic-added': 'Made a topic',
    'topic-changed': 'Changed a topic',
    'word-allowed': 'Said that a word is right',
    'lines-checked': lines === 1 ? 'Checked a line' : `Checked ${lines} lines`,
    'release-made-live': `Released version ${release}`,
    'went-back-to-release': `Went back to version ${release}`,
  };
  return { by: isWithClaude ? `${who}, with Claude` : who, what: words[kind] };
}
