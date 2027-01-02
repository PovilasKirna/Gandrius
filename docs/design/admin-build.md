# Building the admin panel

Agreed, 30 December 2026. All of the [order of work](#order-of-work-one-pull-request-each) is built. The course of the live site has been [edited in the panel](../development.md#from-git-to-the-panel) since 31 December 2026.

What the panel does is in [the admin panel](admin.md) and [the course editor](course-editor.md). This is how we build it: the tables, the endpoints, what happens when things go wrong, and the pull requests in order.

**Listening comes first.** Many recordings are pronounced badly, and nobody has heard 615 of the 1,040. So the first six pull requests only build what's needed to listen, and the rest of the panel comes after the bad recordings.

**Listening happens on the live site.** The panel itself needs one release to get there. After that, a new recording reaches learners without a release: releases are for features.

## Listening

The page is the board "Admin: check lines", with one line at a time. A few things come on top, because this is about a thousand recordings and not twenty:

- **The next one plays by itself** after each answer. Space plays it again.
- **A note never holds anyone up.** "Sound is wrong" saves at once and goes on. A strip above the next line then says "Dovana: sound is wrong", with "Add a note" and "Undo".
- **Which lines:** a level and a topic, each with how many are left. Without a choice, it goes on after the last line that this person marked, also on another device.
- **A list** of all lines, for reading and searching. It can show those not heard yet, those that sound wrong with their notes, or every line with a word such as *čia*. "Listen to these" plays what the list shows.
- **The buttons are in the usual order,** with "Both are right" as the lowest, on a computer too. The board for the computer has it at the top.

Keys: Space hears it, Enter is both right, T is the text, S is the sound, K skips, and the left arrow goes back one.

### A mark belongs to one recording

A **mark** is what someone said about one recording or one text: right, or wrong with a note. It's saved, so that the page knows what they've heard, and we know what to fix. It keeps the text and a hash of the sound, not the id of the line. So:

- A new recording counts as not heard yet, without anyone resetting anything.
- Two lines with the same text share a recording, and one mark is enough for both.
- Putting an old recording back brings its marks back.

A mark on the text works the same way. It keeps the line and a hash of what was on the screen: the finished Lithuanian and the English. Changing either means checking again.

### From a bad recording to a good one

The owner makes new ones in the panel, whenever they want, without anyone's help:

1. On a line that sounds wrong, press "Make a new one". The button says what it costs: "Make a new one, 21 credits". Pressing it is the yes.
2. It plays after a few seconds. Learners don't have it yet.
3. "Use this one", or "Try again". The same words come out a little different each time. All tries stay in a list, to compare them.
4. The chosen one is in the course at once. Learners hear it the next time they open the app. It counts as right, so nobody has to listen to it again.

The earlier recording stays, and can be chosen again. Each row only says what sets it apart: the way, if it isn't the usual one for that line, what was typed, if it isn't the usual spelling, and what someone said about it. One that [came as a file](claude-in-the-panel.md#a-recording-from-a-file) says what it was made from. A line can have many tries, and they have to be easy to compare.

A line without a recording, or with one that sounds wrong, plays its newest one in Check. "Both are right" there chooses it as well, so nobody has to open each line after making many at once. Until then learners don't hear it, and "Sound is wrong" leaves it out. Only someone who may make recordings gets the new ones.

**When trying again doesn't help,** change how it's made:

| Way | The voice reads | The learner hears |
| --- | --- | --- |
| Alone | *Mano gimimo diena.* | All of it. Good for phrases |
| With words before it | *Čia yra kava. Kava.* | Only the second *Kava*. Single words sound wrong alone, so this is the usual way for them. The words before it can be changed |
| In a sentence | *Čia yra kava.* | The whole sentence, and the screen shows it |

The voice can be changed too: Rima, Žilvinas, Alice, George, Jessica or Will. **Rima and Žilvinas are native speakers,** and the other four aren't. That's why they come first in the list. The owner tried one of them with "Su gimtadieniu. Kada tavo gimtadienis?", and it sounded much better than what we have.

**Many at once:** the list of those that sound wrong has "Make one for each", with the price of all of them. They're made one after the other, and it can be stopped. Lines without a sound work the same way.

### Not wasting credits

ElevenLabs takes one credit for each letter that's read, spaces included. So a try costs about 20: a phrase has 21 on average, and a single word with a few words before it about the same. With 25,000 credits that's more than 1,000 tries.

- **One at a time.** Nothing is made ahead, so nobody pays for a second one when the first is good.
- **The price is on the button,** and the server refuses if it comes to another one. More than 500 credits at once asks again.
- **Pressing twice pays once.** Each order has an id from the browser. After a dropped connection the page asks for the result, and never orders again by itself.
- **A limit that no mistake can get past:** the key for the server is a new one, only for making speech, and with a limit of credits that the owner sets at ElevenLabs.
- **Only admins,** and the page shows how many credits were used this month and by whom.

The owner puts that key into the settings at Vercel themselves. It never goes into the code, the database or a chat.

## Where the recordings live

Today they're files in git, and each deployment packs them into one file for each topic. So a new sound needs a commit, a merge and a deployment. They move to **Vercel Blob**, Vercel's storage for files, where one can be added at any time.

- **One file for each recording,** named after its hash: `recordings/<hash>.mp3`. It's never changed or deleted. A better recording is another file.
- **The address stays ours.** `/recordings/...` on our site is passed on to the store by a rule in `vercel.json`. So the browser needs no new permissions, both Vercel and the browser keep each file for as long as they can, and moving to another store later is easy: copy the files, change that line, and rewrite the one class that uploads. Nothing else knows about Vercel, and the database has only hashes.
- **The database says which recording a text has.** The app asks for that list when it opens, `GET /api/recordings`, instead of having it built in. If the list doesn't load, the lessons work without sound.
- **One store for both sites.** A file alone changes nothing, because each site's database decides what is played.
- **Moving the 1,040:** a deployment uploads them and then fills the tables, as it already does for the course. It skips what's there, so it can run again. Each file has to fit the hash on the list before it goes up. It takes about two minutes, once, because the store only takes so many in a minute. Files in the old place stay for one more release, for pages that are still open. Then `voice/` leaves the repository, apart from what the tools need.
- **A new computer, the test site and the tests** get the list from `course/recordings.yaml`: for each text the hash of its recording, the voice, how it was made, and what it says if that's more than the text. The file name alone can't tell any of that, and the exercises depend on it. Importing it only adds texts that have no recording yet, so a deployment never takes back a choice. The tests use short made-up sounds and don't need the store.

### What it costs

The project is on Vercel Pro now (checked on 2 January 2027). This was counted for the free plan, where Vercel doesn't charge over a limit, but **switches the store off, for up to 30 days.** The limits and prices of Pro still have to be looked up.

| Free in a month | What we need |
| --- | --- |
| 1 GB of files | 14.5 MB for all 1,040. Three tries for every line would add about 45 MB |
| 2,000 uploads | 1,040 once, for the move. After that, one for each try. So about 900 tries in the month of the move |
| 10,000 reads that Vercel's cache doesn't have | One for each recording, whenever a cache doesn't have it yet or has dropped it. Listening to everything once is about 1,000 |
| 10 GB sent from the store | Again only what the cache doesn't have. Ten times the whole course is 0.15 GB |

That's enough for now. The reads are the first limit we'd reach, with many learners in many countries. Vercel sends an email before that. Then we either pay for Vercel Pro, or move the files to Cloudflare R2, which has 10 million reads a month for free.

To try out first, because Vercel's documentation doesn't say it clearly enough: uploading from C#, since there are packages only for JavaScript and Python, and that the rule in `vercel.json` really keeps files in the cache. That only works on the test site, so after the first release. The API signs in to the store with the key that Vercel put into the settings of both sites.

**Cutting a single word out** needs no other program in the container. The API decodes the mp3 only to find the pauses, and then leaves out the frames before the word, so the sound itself doesn't change. In a trial with 28 words, each began and ended in the right place. Those were earlier recordings with a pause put between them, so a fresh one still has to show it.

This changes [decision 12](../adr/0012-course-in-postgres.md), which says that the clips stay static files. [Decision 21](../adr/0021-recordings-in-a-store.md) says what counts now.

## Getting in

The cookie says since when someone is signed in, but not how. It gets one more claim, `strong`, after a passkey or a second step. Cookies from before don't have it, so everyone with a role signs in once more.

| Who asks for something under `/api/admin` | Gets |
| --- | --- |
| Nobody signed in, or someone without a role | 404 |
| Someone with a role, but only with Google or a code, or more than 12 hours ago | 403, and the page asks for the passkey or the second step |
| Someone with a role that doesn't have this right | 403 |
| Giving and taking roles, with a sign-in from more than 10 minutes ago | 403, as when changing an account |

Rights are a list in the code: `CheckLines`, `MakeRecordings`, `EditCourse`, `DecideAnswers`, `SeeInsights`, `Release`, `ManagePeople`, `SeeHistory`, `UseClaude`. A role is a list of them, and each endpoint names the one it needs. A test goes through all endpoints under `/api/admin` and fails if one names none.

The page's code is loaded only at `/admin`, and only after `GET /api/admin/me` has answered. Everyone else gets the page for an unknown address.

**The keys of someone with a role.** To change anything about their account, they need a strong sign-in from the last 10 minutes. Otherwise whoever reads their emails could add a passkey, and get in with that. The last key can't be removed while they have a role.

**The first admin:** nobody can give the first role in the panel, because nobody can get in yet. So the owner runs a command once, on their own computer, with the connection string of the live database only for that command: `Gandrius.Api make-admin <learner id> <name>`. It needs the .NET 10 SDK or Docker. `find` already gives the id for an address. It refuses an account without a passkey or two steps. It also works when there is an admin already, for the case that the only one has lost every key.

## Tables

In a new schema `admin`:

| Table | Holds |
| --- | --- |
| `members` | Account, role, the name for the others, since when, by whom, last here. The role is empty once it's taken away or the account is deleted, so that the history still has the name. Erasing the account removes the row |
| `changes` | The history: when, which account (empty for a command), what was done, to what, before and after as JSON. Rows can only be added, and the database refuses anything else, as for releases. It never holds a name or an address |

In `course`, which has the draft and the releases:

| Table | Holds |
| --- | --- |
| `checks` | New: an id from the browser, whether it's about the text or the sound, the line, the hash, right or wrong, the note (200 letters at most), which account, and when it was said, which can be before it was sent. Rows are only added, so it's its own history. The newest mark for a hash that wasn't taken back counts |
| `checks_taken_back` | New: which mark, by whom, when. It only counts for someone's own marks, so nobody's undo takes away what someone else said |
| `recordings` | New, one row for each file: the hash, the text, the voice, how it was made (alone, from a list, with a lead-in or in a sentence), its number from before, what it says if that's more than the text, and when. Tries that weren't chosen are here too |
| `spoken` | New: which recording a text has now. Choosing another one changes this row, and is in the history |
| `recording_orders` | New, one row for each press of the button: its id, the text, the voice, the way, what the voice reads, who, when, the credits, and the recording or what went wrong. It's written down before anything is paid. One without either after two minutes counts as lost |
| `lines` | `is_held` for "not ready yet", and `removed_at` for a line that was taken out |
| `release_sources` | New: for each release, the draft it was made from, with the dictionary, and the note. `releases` stays as it is |
| `release_activations` | Gets who did it: whoever released a version, or went back to one |
| `line_changes` | New: line and release, for each line that isn't the same as in the version numbered before it. The insights count from there |
| `source` | New, one row: whether the course comes from git or from the panel |
| `answer_decisions` | New: line, the answer, accepted or wrong, who and when. Not the exercise, because another right answer counts in all of them |

`progress.answers` and `placement_answers` get `course_version`, empty for everything before it. It says which text an answer was given to.

**Two people on one line.** Each line that the page loads comes with its version (Postgres has one for each row, `xmin`). Saving sends it back. If it's another one by then, the answer is a 409 with the line as it is now, and the page shows both.

## Endpoints

All under `/api/admin`, never cached, and only from this site.

| Endpoint | Does | Right |
| --- | --- | --- |
| `GET /me` | The name, the role and its rights | any |
| `GET /lines` | Every line with its topic, finished text and the hash of it, the recording it plays now, and how many newer ones there are. From the live version at first, and from the draft once there's an editor | `CheckLines` |
| `GET /checks` | For each text and sound, the newest mark of each person. The newest comes first, and counts. Each says which line it was made on, so whoever asks goes on after their last one, on any device | `CheckLines` |
| `POST /checks` | Up to 50 marks, and marks to take back. Sending one again changes nothing | `CheckLines` |
| `POST /recordings` | Makes one: its id, the text, the voice, the way and the price on the button. Sending the same id again says what became of the first one, and costs nothing. Without the keys it's a 503, and nothing is ordered | `MakeRecordings` |
| `GET /recordings?text=`, `PUT /spoken` | All recordings of a text, and choosing one | `MakeRecordings` |
| `GET /recordings/credits` | Whether the keys are there, and the credits used this month and by whom | `MakeRecordings` |
| `GET /lines/{id}` | One line as it's written, how it's live, its version and its history | `EditCourse` |
| `POST /lines/preview` | What the grammar rules make of a line, and its problems. Saves nothing | `EditCourse` |
| `POST /lines`, `PUT /lines/{id}` | Adds a line, or changes one. The API makes the id | `EditCourse` |
| `DELETE /lines/{id}`, `POST /lines/{id}/restore` | Takes it out, and brings it back | `EditCourse` |
| `POST /words` | "This word is right" | `EditCourse` |
| `GET /changes` | What the next release changes, and what stops it | `EditCourse` |
| `GET /releases`, `POST /releases`, `POST /releases/{number}/live` | The versions, a new one, and going back. A new one names the draft that was on the screen, so nothing goes out that nobody saw | `EditCourse` to read, `Release` for the others |
| `GET /insights/weeks` | The last eight weeks and the one that isn't over yet. With fewer than ten first tries there's no percentage | `SeeInsights` |
| `GET /insights/lines?weeks=` | How often the first try is right for each line and kind of exercise as they are now, the hardest first. Only from ten first tries on, and a mistake only when three people made it | `SeeInsights` |
| `GET /insights/first-tries` | The same for each line, in all kinds of exercise together. For the list of the course | `SeeInsights` |
| `GET /answers` | Wrong answers that at least three people gave to a sentence as it is now, by typing it or with tiles. Also what was decided about earlier ones | `SeeInsights` |
| `POST /answers/decisions` | Accept it, which adds it to the line in the draft, or it's wrong. The draft says whether an answer is right: one that was accepted and later taken out of the line comes back, and one that the line has can't be wrong. Deciding on a line that has changed since the list was read is a 409 | `DecideAnswers` |
| `GET /people`, `PUT /people/{account}`, `DELETE /people/{account}` | Who has a role, giving one and taking it | `ManagePeople` |
| `POST /people/find` | An account by its whole address. The address is in the body, so it doesn't end up in a log | `ManagePeople` |
| `POST /people/{account}/sign-out` | Gives the learner a new stamp, which ends every cookie | `ManagePeople` |
| `GET /history` | The changes and the marks, with pages. Many marks by one person in one topic are one row | `SeeHistory` |

Three are outside `/api/admin`, for everyone, and only for reading:

| Endpoint | Does |
| --- | --- |
| `GET /api/recordings` | For each text the recording it has now, with everything in `course/recordings.yaml`. Learners and the backup use it |
| `GET /api/course/releases` | The numbers of the releases that have a source, in order, which one is live, and which one was the last from git. For the backup |
| `GET /api/course/releases/{number}/source` | What a release was made from: the lines as they're written, and the dictionary. Without lines that were held back, notes or names. For the backup |

## What happens when

The rest is in [the course editor](course-editor.md#when-things-go-wrong).

| Case | Result |
| --- | --- |
| The connection drops while listening | The marks wait in the browser, and the page says how many. They're sent later, with the same ids, so none counts twice |
| The 12 hours are over in the middle | The same: the marks wait, the page asks to sign in, and goes on at the same line |
| Someone else signs in on that browser | Waiting marks keep the account that made them, and are only sent for that one |
| Another recording is chosen while the page is open | The mark goes to the hash that was played, so to the old one. The new one is on the list as not heard |
| A sound doesn't load | It says so and offers to try again. It can't be marked as right without having played |
| The connection drops while one is being made | The server finishes it. The page asks for it by its id, and it isn't paid twice |
| ElevenLabs made it, but it couldn't be cut or saved | The credits are gone, and the page says so. It never tries again by itself |
| The owner of a voice takes it out of the library | ElevenLabs gives two years' notice for these two. The recordings made with it stay |
| The limit of the key is reached, or ElevenLabs is off | The page says which, and nothing is spent. Listening and marking go on |
| A chosen one was a mistake | Choose the earlier recording again. It was never deleted |
| The store is off or can't be reached | What the browser and Vercel still have goes on playing. The rest is silent, and the lessons work |
| The store is lost | The first 1,040 are in the history of git. Newer ones have to be made again, for credits |
| Two people mark the same recording differently | The newest counts. Both are in the history |
| Two admins take each other's role at the same time | One waits for the other, and then the last admin can't be removed |
| Someone with a role deletes their account | The role goes with it. The last admin gets told why it doesn't work |
| A role is taken away while the page is open | The next request gets a 404 |

## From git to the database

Decided in [record 22](../adr/0022-the-panel-is-the-source.md):

- **`source` decides, not a setting at Vercel.** As long as it says git, each deployment imports the course as today. On the live site, a command changes it to the panel, once, and only when the live version is the same as the files in git. From then on, `import` refuses. A setting could get lost, and the next deployment would then wipe out every correction.
- **A deployment releases again** from the `release_sources` of the live version, never from the draft. So new grammar rules reach the drills, and nothing half done goes out. A version from before sources were kept stays as it was made.
- **Editing on the live site is off** until then. The API answers with a 409 and the page says why. On the test site it's on, and says that the next deployment replaces everything.
- **Back to git:** a job at GitHub asks once a day which releases git doesn't have yet. It writes `course/` and `rules/lexicon.yaml` for each of them, in order, one commit for each, and opens a pull request. So a release that was live for an hour is there too. After going back to an earlier version, one more commit makes the files the same as what is live. It compares the list of recordings every time, also without a new release, because choosing a recording doesn't make one. The course is public anyway, so this needs no key. As long as the course comes from git, the job only tries out whether the live version can be written and read again.
- **The backup comes before the change.** The live site only changes to the panel once the job has written its version and read the same course from the files.

## Order of work, one pull request each

**Listening**

1. The cookie says how someone signed in. *No tables.*
2. `members` and `changes`, the rights, `make-admin` and `GET /me`. Deleting or erasing an account takes the role along. In a second pull request, the rules for the keys of someone with a role, and for the last admin.
3. The store: uploading a file from C#, and the rule in `vercel.json`. *No tables.*
4. The recordings: the tables, moving the 1,040, `GET /api/recordings`, and the app playing from there. With the decision record.
5. `checks`, with its endpoints and `GET /lines`.
6. The panel's frame and menu, and Check with its list. A menu entry only shows up once its page is there.

Then a release, and listening starts.

**The bad recordings**

7. Making new ones in the panel. Its screens are drawn on the canvas first. First the endpoints with `recording_orders`, then the page for one line, then many at once.

**The rest of version 1**

8. People, the emails about roles, and `/privacy`, which has to say that an admin can see addresses.
9. History.
10. Course: finding lines, one line with everything about it, and trying it out. Saves nothing yet.
11. Saving: changing, adding and taking out lines, "not ready yet", two people on one line, and "this word is right".
12. Releases: what changes, what stops it, releasing and going back.
13. The decision record, then back to git, tried out with the releases that deployments make.
14. The database as the source: `source`, and the command that changes the live site to the panel.
15. `course_version` on answers, then the insights and the wrong answers.
16. The start page, once there's something to put on it.

**Until the first release is out,** everything stays an open draft. Numbers 2, 4 and 5 have a migration, so they also wait for the tables of [the steps](steps.md). Number 1 changes the cookie, which is in a folder that the steps are changing too, so it waits as well. Number 3 can be written now.

**Tests,** besides those for each case above: someone without a role gets a 404 everywhere, a Google sign-in isn't enough, each right on its own, the history refuses changes, and one browser test that listens to three recordings, marks them, reloads and goes on with the fourth. Every page goes into the accessibility tests.

## What the owner decided

- New recordings are made in the panel by the owner, and reach learners without a release.
- Listening happens on the live site, not on the test site.
- The recordings live in Vercel Blob. The store is `gandrius-recordings`, in Frankfurt and connected to both sites.
- The first admin is made with a command, not with a setting.
- Someone with a role signs in again after 12 hours.
- Rima and Žilvinas are among the voices. Both are from the ElevenLabs library and in the owner's account, and cost the same as the others.

## Considered instead

- **A private page outside the app for listening.** It would have been quicker, but the owner prefers the panel.
- **Marks on the line instead of on the recording.** Then a new recording would look as if someone had heard it.
- **Marks as files in git.** Then each session of listening would need a commit.
- **Making recordings only with the tool,** and sending them to the panel. Then each round needs someone who runs it.
- **Making three at once to choose from.** Quicker to compare, but it pays for two that nobody needs.
- **Recordings in git, as today.** Each round of new ones would need a merge, and a release before learners hear them.
- **Recordings in Postgres.** No second place to look after, but each sound would go through the API and the small free database.
- **Cloudflare R2 from the start.** Far more reads for free, but one more account and one more key. We can still move there.
- **One file for each topic in the store, as today.** Fewer reads, but one new recording would mean packing and loading a whole topic again.
- **A setting at Vercel for the first admin.** Nothing to install, but it can stay behind.
- **Roles of ASP.NET Core Identity.** It has tables for roles, but not for a name, who gave it and when. So we'd need our own table all the same.
