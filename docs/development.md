# Working on Gandrius

The app sits on top of the content, and the content sits on top of the grammar rules:

| Folder | What it holds |
| --- | --- |
| `rules/` | Lithuanian grammar: noun, adjective and verb forms (`lt.js`), and the verbs and exceptions it needs (`lexicon.yaml`) |
| `course/` | The levels. One YAML file per topic, plus where each topic comes from (`sources.yaml`) |
| `voice/` | The first recordings, one folder per speaker. The app plays them from a store, and `course/recordings.yaml` says which text has which |
| `api/` | The C# API |
| `web/` | The website |
| `emails/` | The emails that the API sends, made with React Email |
| `app/` | The first version of the app, kept for its Studio. `course.js`, `voice.js` and `voice/` are generated and not in git |
| `tools/` | Scripts that build everything |
| `test/` | The tests of the website and the grammar rules. The API has its own in `api/tests/` |
| `docs/` | The [plan](plan.md), [how Gandrius teaches](learning.md), the [decision records](adr/README.md) (what we chose, and why), and designs in `design/`, written before the code of anything that takes several pull requests |

## Develop

Needs Node 22 or later.

```
npm ci
npm run dev          # builds the content, then starts the app with live reload
npm run content      # checks every line against the rules and dictionary, and packs the voices
npm run api          # the API with this folder's course; needs the .NET 10 SDK and DATABASE_URL
npm run build        # content, then the website in dist/
npm test             # compares the grammar rules with UniMorph, tests the tools, then builds the content
npm run typecheck
npm run lint         # Biome: formatting and lint rules
npm run format       # fixes what Biome can
npm run test:unit
npm run test:e2e     # plays the built site in a browser, a lesson of every step too; run `npm run build` first
```

The website finds the API at `/api/`, which `npm run dev` passes on to `npm run api`, or to the address in `API_URL`: `API_URL=https://gandrius.lt npm run dev` needs no .NET or Postgres. `test:e2e` starts the API by itself, so it needs `DATABASE_URL`. The course comes from the API. Tests know it from `web/src/content/course.json`, which `npm run content` writes and the site leaves out; one of them checks that both are the same.

`npm ci` also sets up two git hooks. A commit formats and lints the files in it: Biome for TypeScript, CSS and JSON, `dotnet format` for C#. A push runs the type check and the unit tests. Lint rules are in `biome.json`, editor settings in `.editorconfig`, C# style in `api/.editorconfig`. `--no-verify` skips a hook; a pull request checks the same things.

After changing `course/` or `voice/`, run `npm run content`, and restart `npm run api` to see changed lines. Add `-- --project phone --project course --project account` to `test:e2e` to leave out the run through every step, which takes about five minutes. `--project account` reads an emailed code from the log of the API, so stop your own `npm run api` first. `--project accessibility-phone --project accessibility-desktop` checks every page with axe. GitHub Actions runs all of this on every pull request.

## How the website is put together

`web/` is a React app in strict TypeScript, built with Vite:

| Folder in `web/src/` | What it holds |
| --- | --- |
| `app/` | The routes, and the services that pages share |
| `api/` | The typed client for the API, and loading the course with it. `schema.ts` is generated |
| `account/` | Signing in, and the account |
| `admin/` | The admin panel. It's only loaded for people who may use it |
| `engine/` | Which exercises a lesson has, what counts as right, hearts, streaks and reviews. No React |
| `exercises/`, `player/`, `results/` | Playing a lesson |
| `moments/` | What fills the screen for a second or two, such as a step that turns to gold |
| `onboarding/`, `pages/`, `layout/` | Everything around lessons |
| `ui/`, `theme.css` | Our own component set: buttons, fields, dialogs, icons, the stork, colours and sizes |

The tests are apart from the code, in `test/`:

| Folder in `test/` | What it holds |
| --- | --- |
| `web/` | Unit tests, in the same folders as in `web/src/`: `test/web/account/TwoSteps.test.tsx` is for `web/src/account/`. Import the code from `@/`, and what tests share from `@test/helpers/` |
| `e2e/` | Tests in a browser |
| `app/` | The first version of the app |
| `tools/` | Tests of the scripts in `tools/` |

A lesson is loaded whole before it starts, so a dropped connection doesn't end it. Progress is saved in the browser first, and sent to the API from there. `vercel.json` holds the hosting settings and security headers.

### Components

`ui/` works like shadcn/ui, with our own look. The files are ours to change, and every page uses them instead of styling its own button:

```tsx
<Button variant="secondary">Leave</Button>
<Button asChild><Link to="/words">My words</Link></Button>
```

- **Variants and sizes** are lists in the component, made with `cva`. A look that is needed twice becomes a variant.
- **`cn`** joins class names. When two set the same thing the last one wins, so `className` can place a component. A button's size, padding and letters are its own (see the [guidelines](design/guidelines.md)).
- **`theme.css`** has the colours in light and dark, the text sizes and `--radius`, which every corner follows. Use its names, such as `text-lg` and `rounded-xl`, rather than a size of your own.

`registry.json` makes the set a shadcn registry, so another project can install from this repository:

```
npx shadcn add PovilasKirna/Gandrius/button
```

A new component goes in `registry.json` too, with what it imports; a unit test fails until it does. The stork and the word drawings are left out, because they have [other licences](../README.md#licences-and-credits).

`app/` is the first version, which still runs as a claude.ai artifact with Studio. Corrections, recordings and progress made there live in the artifact, **not in this repository**.

## The API

`api/` is an ASP.NET Core solution. It needs the .NET 10 SDK and Postgres. From that folder:

```
export DATABASE_URL=postgresql://postgres@localhost:5432/gandrius
export TEST_DATABASE_URL=postgresql://postgres@localhost:5432/postgres

dotnet run --project src/Gandrius.Api                # http://localhost:5104/api/health
dotnet run --project src/Gandrius.Api -- migrate     # brings the tables up to date
dotnet run --project src/Gandrius.Api -- import ../../..   # makes the draft equal to course/ and rules/
dotnet run --project src/Gandrius.Api -- import-recordings ../../..   # gives each text without a recording the one in course/recordings.yaml, and the lines of talks those in recordings-by-voice.yaml
dotnet run --project src/Gandrius.Api -- release     # checks the draft and makes it the live version
dotnet run --project src/Gandrius.Api -- deploy ../../..   # those four together, while other deployments wait
dotnet run --project src/Gandrius.Api -- compare ../../.. ../../source.json # whether course/ and rules/ are the same as a version
dotnet run --project src/Gandrius.Api -- make-live 3 # goes back to an earlier version
dotnet run --project src/Gandrius.Api -- edit-in-panel ../../..   # from now on the course is edited in the admin panel, for good
dotnet run --project src/Gandrius.Api -- find ona@example.com  # the learners with this address
dotnet run --project src/Gandrius.Api -- erase <learner id>    # removes one for good, only when they ask for it
dotnet run --project src/Gandrius.Api -- make-admin <learner id> <name>  # lets them into the admin panel
dotnet test
dotnet format --verify-no-changes                    # code style, also checked on every pull request
docker build -t gandrius-api .                       # the image Vercel runs
```

`dotnet run` starts in the folder of the project, `src/Gandrius.Api`, so `../../..` is the folder that holds `course/` and `rules/`. Where Windows says "Access is denied" and doesn't start the built program, let `dotnet` load it. That starts in the folder you're in:

```
dotnet build src/Gandrius.Api
dotnet src/Gandrius.Api/bin/Debug/net10.0/Gandrius.Api.dll edit-in-panel ..
```

The rules for hearts, XP, streaks and reviews are in two languages: `web/src/engine/progress.ts` and `api/src/Gandrius.Domain/Progress/`. The tests of both run the cases in `test/progress-cases.json`, so a change to a rule starts there.

Tests that need Postgres each make a database of their own on the server in `TEST_DATABASE_URL`, and are skipped without it.

`GET /api/health` shows the version and commit that are running, `/api/course` the live course, and `/api/openapi/v1.json` describes every endpoint.

Signing in with Google needs `Authentication__Google__ClientId` and `Authentication__Google__ClientSecret`, and `https://<address>/api/account/google/callback` in the list of allowed addresses at Google. Online it also needs `Authentication__KeyCertificate`, which encrypts the keys that protect the cookies: `sh tools/make-key-certificate.sh` prints one. Emails go out with Resend and need `RESEND_API_KEY`, a key that can only send. Without it, an API in development writes them to its log. Online, Vercel calls `POST /api/emails/send` and `POST /api/recordings/run` every hour and proves that it's Vercel with `CRON_SECRET`, a random text of at least 16 characters. The second one goes on with a [list of recordings](design/making-many-recordings.md) that nobody works on. Recordings are kept in Vercel Blob, with the key that Vercel puts into `BLOB_READ_WRITE_TOKEN`. Browsers get them at `/recordings/`, which `vercel.json` passes on to the store. A developer's website gets them there too, and without a connection the lessons are silent. The browser tests play a beep instead. Making new ones needs `ELEVENLABS_API_KEY`, a key that can only make speech and has a limit of credits. Without these settings everything else works. The tests use a stand-in for Google.

The website's typed client is generated. After changing an endpoint, `dotnet build` writes `api/openapi.json`, and `npm run api-client` makes `web/src/api/schema.ts` from it. Commit both: a pull request fails when either is out of date, or when the website no longer fits the API.

`POST /api/mcp` is for Claude, which [works on the course](design/claude-in-the-panel.md) with the tools in `api/src/Gandrius.Api/Claude/`. It isn't in `openapi.json`, because Claude asks the server itself which tools there are. It needs a key, which an admin makes in the panel under "Claude". To try the tools with Claude Code:

```
claude mcp add --transport http gandrius-local http://localhost:5104/api/mcp --header "Authorization: Bearer <key>"
```

The emails are generated too. After changing one in `emails/`, `npm run emails` writes its subject, HTML and text to `api/src/Gandrius.Infrastructure/Email/Templates/`. Commit both. The API puts the values in the place of names such as `{{code}}`; in HTML they have to be escaped first. The comments in `emails/templates/` say what each value looks like. Open `body.html` in a browser to see one.

Mail apps load the pictures and the font from `web/public/email/`. The storks are `web/src/ui/Stork.tsx` as PNGs, because many mail apps don't show SVG. All pictures are three times their size. Emails that were sent long ago still use these files, so don't move or remove them.

Work goes to `dev` through pull requests. Merging `dev` into `main` with a merge commit is a release. Vercel deploys only these two branches, each with a database of its own: `main` is the live site and `dev` the test site.

Vercel deploys the site and the API together: `vercel.json` lists both as services and sends `/api/` to the container. While it builds a deployment, `tools/set-up-database.sh` updates the tables, then imports and releases the course. Once the course is [edited in the panel](#from-git-to-the-panel), it isn't imported any more: the live version is released again, so that new grammar rules reach it. The script also uploads the recordings that the store doesn't have, and gives each new text its recording. If that fails, nothing is deployed. `DATABASE_URL_UNPOOLED`, when set, is used for that instead of `DATABASE_URL`.

Every night a job at GitHub, `back-to-git.yml`, asks the live site for its course and for the recording of each text. What git doesn't have goes into `course/` and `rules/`, in a pull request. It can be started by hand on the Actions page. GitHub has to allow it: Settings, Actions, General, "Allow GitHub Actions to create and approve pull requests".

### From git to the panel

At first, the course came from git, and nothing could be corrected on the live site. On 31 December 2026 that changed, once and for good. Another site, with a database of its own, starts with git again. This is how to change it there:

1. Try out whether its course can be copied back: `node tools/back-to-git.js <Gandrius.Api.dll> https://<the site>`, from the main folder and on a branch of its own, because it can commit recordings. It has to say "That was only to try it out" and end without an error. The job at GitHub can't do this, because it always asks gandrius.lt.
2. Check out the commit that is live there, and run [`edit-in-panel`](#the-api) with the `DATABASE_URL` of the same site. Neon shows that address, Vercel doesn't. Make sure that it isn't another site's: `select max(number) from course.releases` gives the last of the `versions` that `/api/course/releases` of the site lists. When another site lists the same last one, go by the names in Neon. The command refuses when the live version isn't the same as the files, so no correction in git gets lost.

So don't edit `course/` in git for the live site: the next copy writes over it. Lines that aren't ready are only in the database then, because the copy has what learners get.

To add a migration: `dotnet ef migrations add <Name> --project src/Gandrius.Infrastructure -o Database/Migrations`.

## Adding lines

Edit a topic in `course/level-N/skills/`, then run the build. **Never change an `Id`**, because corrections, recordings and progress are stored under it. In a drill, name the word and form and let the rules work out the endings:

```yaml
- Id: 1d-suo-prie-lovos
  Frame: 'Šuo yra prie {lova:gen}.'
  Translation: 'The dog is next to the bed.'
  Rule: prie
```

A table is a verb and a time. The rules fill in its five forms, and find two more for the wrong tiles. The times are `prs`, `pst`, `fut`, `frq` (used to) and `cnd` (would):

```yaml
Tables:
- Id: 1t-gerti-prs
  Word: gerti
  Translation: to drink
  Form: prs
```

It can only come after its verb and a drill of its time, or in the same New step.

A pair says who does something to whom, for two pictures. The one it's done to stands in brackets, and so does the English verb. `Who` and `Whom` are words that have a picture. It has to be one of each, because the picture shows one, and the wrong answer uses the same English verb. The wrong answer and the tip are made from these:

```yaml
Pairs:
- Id: 4r-suni-mato-kate
  Phrase: '[Šunį] mato katė.'
  Translation: The cat [sees] the dog.
  Who: w-kate
  Whom: w-suo
```

It can only come after its words and a drill of the accusative. Choose a sentence that could be the other way round as well, or people don't have to look at the ending.

A number is a price, a time or just a number that someone says. `Shows` has it in digits, up to 100, or a time on the quarter hour. The three wrong answers and the tip are made from that:

```yaml
Numbers:
- Id: 4n-puse-keturiu
  Phrase: Pusė keturių.
  Translation: Half past three.
  Shows: '3:30'
```

A [talk](design/short-talks.md) is two to four lines between two people, and two or three questions about it. Each has one right answer and two wrong ones. At least one question asks for a reply, and its right answer is the line after the one in `Reply to`. Learners don't get talks yet, so don't add one to the course:

```yaml
Talks:
- Id: 3s-kavineje
  Translation: At the café
  People:
  - { Name: The waiter, Voice: zilvinas }
  - { Name: Ona, Voice: rima }
  Turns:
  - { Who: The waiter, Phrase: 'Ko norėtumėte?', Translation: 'What would you like?' }
  - { Who: Ona, Phrase: Norėčiau arbatos., Translation: I’d like some tea. }
  Questions:
  - { Question: 'What does Ona want?', Answer: Some tea, Wrong: [Some coffee, The bill] }
  - { Reply to: 1, Wrong: ['Štai jūsų sąskaita.', 'Su pienu ar be pieno?'] }
```

`Lessons` says what each New step teaches. `Practice` has the sentences and talks that are only in the step after it, one list for each New step and `[]` for none:

```yaml
Lessons:
- [1w-suo, 1w-lova]
- [1d-suo-prie-lovos]
Practice:
- []
- [1p-suo-ant-lovos]
```

They can only use words that a New step has taught by then, in any form. A deployment stops at one that hasn't been taught, and so does `dotnet test`.

A line that still has to be checked gets `Not ready: true`. It's in the admin panel, as part of the next version, but learners don't get it until that is gone. A line that they have already stays as it was:

```yaml
- Id: 1p-suo-ant-lovos
  Phrase: Šuo yra ant lovos.
  Translation: The dog is on the bed.
  Not ready: true
```

Recording the lines is in [voices.md](voices.md).

A word can also say how it's cut into syllables, with the louder one in capitals. Only write that once a Lithuanian speaker has said it:

```yaml
New words:
- Id: w-kava
  Word: kava
  Syllables: ka-VA
  Translation: coffee
```

An ending drill can have them too, for the word with the gap. That's for a form that's written like another one, but said differently: *ka-VOS* is "of coffee", and *KA-vos* are "coffees". The notes of the topic show those lines together.

```yaml
- Id: 5d-negeriu-kava
  Frame: Negeriu {kava:gen}.
  Translation: I don’t drink coffee.
  Rule: negerti
  Syllables: ka-VOS
```

## The film and images

The pictures in `docs/media/` are drawn from the boards on the "Marketing" page of the [design canvas](design/canvas/README.md). The icons come from two drawings that are changed by hand: `web/public/icon.svg` for the browser tab, with only the head, and `docs/media/icon.svg` for a phone's home screen. If the logo changes, change these too. To make the pictures and PNGs again (needs ffmpeg):

```bash
node tools/pictures.js           # all of them
node tools/pictures.js banner    # only the ones with that in their name
```

The film is drawn by code in `tools/film/`: `film.js` draws the picture for any moment, and `mix.py` mixes the sound. To make it again (needs ffmpeg, and Python with numpy):

```
npm run content
node tools/film/render.js 4.5,12.9   # single pictures, to check a change
node tools/film/render.js            # the whole film, into docs/media/promo.mp4
```
