# Claude in the admin panel

Built. Agreed with the owner, 1 January 2027. Learners don't have the 25 topics yet.

**This does:** let Claude work on the course in the [admin panel](admin.md): make topics, add lines, correct them, and say what's wrong. The owner asks for it in a chat. It works through an MCP server, which is the way Claude uses other programs.

**It doesn't** let Claude say that a line is right, release anything, spend credits, or see people.

## Why

25 new topics are written, with about 660 lines and a second part with tables, pairs, prices and times. Today someone has to copy each of them into "New topic" and "Add many" by hand, and nine drills field by field. [A few hundred words](front-and-practice.md#more-to-learn) come after that. Claude wrote the lists, so it can also put them in.

## From an idea to a lesson

1. The owner asks Claude, for example: "Add the 25 topics from the page."
2. Claude looks at the course as it is now, and makes the topics. They're empty, and learners don't get them.
3. Claude tries each list, which says what's wrong, and then adds the lines. **Everything waits as "Not ready yet".**
4. A person goes through the lines in Check, as today.
5. Claude can mark the checked lines as ready, and says what the next release would change.
6. A person presses "Release".

## What Claude can do

| Tool | What it does | Changes something |
| --- | --- | --- |
| `get_course` | Every topic: its id, level, place, lessons, whether learners have it, and how many lines wait | |
| `get_topic` | The lines of one topic, with their versions, problems, and what a person said about the text and the sound | |
| `get_sounds` | Every recording of a text, what was typed for the voice to read, whether it sounds right or wrong, and the note. By topic or level, and only the wrong ones, those that were ever wrong, the right ones, those nobody has checked, or the texts that are silent | |
| `get_rules` | What an ending drill can teach | |
| `get_next_release` | What the next release changes, and what stops it | |
| `try_lines` | What the grammar rules and the dictionary make of a list for a topic that's there | |
| `add_topic` | Makes a topic | yes |
| `change_topic` | Changes one that learners have never had | yes |
| `add_lines` | Adds up to 200 lines, also drills with their own choices | yes |
| `change_line` | Corrects a line. It waits, and learners keep the old text until then | yes |
| `take_out_line` | Takes out a line that learners have never had | yes |
| `mark_ready` | Marks lines as ready, but only those that a person marked as right | yes |
| `add_sound` | Adds a recording that Claude has as a file, such as one joined from the good parts of two others. Learners don't hear it until a person chooses it | yes |

They use the same code as the panel, so the same rules count, and nothing is checked in two places.

### A recording from a file

A voice often gets one word wrong, and another one the next time. Then the good parts of two recordings make a right one, for no credits. Claude can cut and join them on its own computer. This is how the result gets into the panel:

1. Claude calls `add_sound` with the text, the voice, the SHA-256 of the file, and what it was made from.
2. The answer has an address, and Claude sends the file there with `PUT`.
3. The server checks the file and keeps it. It's now the newest recording of that text, and the panel shows what it was made from.
4. A person listens to it and presses "Use this one", as with any other new one.

The file doesn't go through the tool itself, because a tool only takes text. Claude would have to write out about 20,000 letters without a mistake.

**The address is the permission.** It's signed with the keys that protect the cookies, and says for which text, voice and file it is, in whose name, and until when. So it takes that one file and nothing else, for ten minutes, and only while the key works. Nothing about it is in the database. Sending the same file twice changes nothing.

### What it can't do, and why

| | Why |
| --- | --- |
| Say that a text or a sound is right | Claude writes the lines. Someone who knows Lithuanian has to read them, or the check means nothing |
| Release, or go back to an earlier version | It reaches every learner at once |
| Save something as ready straight away | The panel can do that for a single line. Here it would go around the check |
| Say that a word is right which the dictionary doesn't have | The same. Claude says which word it is, and a person allows it |
| Have a voice read something | It costs credits |
| Choose the recording that learners hear | It says that it sounds right, and Claude can't hear it |
| People, roles, history | Names and addresses, and not needed for the course |
| Wrong answers and reports | Learners write those. A text from a stranger could try to give Claude orders. It needs more thought first |

So the worst that a mistake, or someone with the key, can do is make a mess of what learners don't see yet. The history shows all of it.

## How Claude gets in

**With a key that an admin makes in the panel.** Claude can't use a passkey, and the panel asks for a new sign-in after 12 hours.

- **Make one:** on a new page, "Claude", with a name such as "Claude on my laptop". It takes a strong sign-in from the last ten minutes, as giving a role does. The key is shown once.
- **Only admins** can make one, with a right of its own.
- **We keep only its SHA-256.** It's 32 random bytes, so nobody can guess it.
- **It ends after 90 days,** or at once when someone ends it, when its owner gets another role, or when they're signed out everywhere. That also happens when they remove a passkey, or change their two-step sign-in. It stays ended, also when they get the role back.
- **It opens only `/api/mcp`.** The panel and the account don't take it, and `/api/mcp` takes no cookie.
- **The page shows each key:** its name, when it was made, when it was last used, and when it ends.
- **The history says "Ona, with Claude".** Everything is done in the name of whoever made the key.

The owner puts the key into Claude once, as a custom connector with the address `https://gandrius.lt/api/mcp` and the header `Authorization: Bearer <key>`. Then it's there on the web, on the phone and in Claude Code. It never goes into a chat, this repository or an environment variable. Everyone who shares a connector uses the same key, so it belongs in the owner's own account and not in one of a team.

## How it's built

- **One more address of the API,** `POST /api/mcp`, with the official C# package `ModelContextProtocol.AspNetCore`. There's nothing else to host.
- **Without sessions.** The container stops half a minute after its last request, so nothing may depend on what it remembers. Each request brings the key and everything else it needs.
- **The lines are sent in fields,** as the website sends them, not as the text for "Add many". Only the website reads that text, and a second reader could understand it differently.
- **Answers stay small.** Claude reads one topic at a time, not the whole course.
- **What's wrong with a sound comes without a name.** The notes help Claude to find out which words the voices get wrong again and again. So `get_sounds` also has the recordings that were replaced since, and what was said about one before it was found right. Who said it isn't in the answer.
- **"Sounds wrong" means the same as in the panel.** What's played and what's new comes from the panel's own code. Only which of the two someone listens to is decided in the browser, so that one rule is there twice: `heardIn` in `web/src/admin/checkbook.ts`, and `IsShown` in `SoundTools.cs`.
- **Each tool says whether it only reads,** so Claude can ask before the others.

### Tables

| | |
| --- | --- |
| `admin.keys` | New: whose, its name, the hash, the owner's stamp, which changes when they're signed out everywhere, since when they had their role, when it was made, last used and when it ends, and when someone ended it |
| `admin.changes` | One more column: which key was used. Empty when a person did it |
| `course.recordings` | One more column: what a file was made from. Empty for all others |

### Endpoints

| | |
| --- | --- |
| `POST /api/mcp` | For Claude. Needs a key |
| `PUT /api/uploads/{ticket}` | Takes the one file that `add_sound` gave this address for |
| `GET /api/admin/keys` | The keys, without the keys themselves |
| `POST /api/admin/keys` | Makes one. The only answer that has the key in it |
| `DELETE /api/admin/keys/{id}` | Ends one |

## What happens when

| Case | Result |
| --- | --- |
| The key is missing, wrong, over or ended | A 401 that doesn't say which |
| The owner of the key is no longer an admin | The same, from the next request on |
| The answer gets lost and Claude tries again | Nothing is there twice: the same topic comes back, and a lesson doesn't get a line it has. "Add many" looks for that already, and "Add a line" doesn't. So `add_lines` puts drills with their own choices through "Add many" too |
| It stops after 12 of 25 topics | Those 12 are complete. Claude looks at the course and goes on with the next |
| Someone has pasted some of the topics by hand | The same. What's there isn't added again |
| One line of a list can't be read | None of that list is saved, and the answer says which line it is |
| A file isn't an mp3 like the others, is another one than announced, or didn't arrive whole | It's refused, and the answer says why. The address still works |
| A file is sent too late, or after the key has ended | A 404. Claude asks for a new address |
| One file is announced for two texts | The first one that arrives counts. The other gets a 409 |
| The store doesn't take the file | A 503, and nothing is added. Claude can send it again |
| A file says something else than its text | The server can't hear that. The person who chooses it does |
| A line has a problem | It's saved and waits, as in the panel. The answer has the problem |
| Someone changed a line in the meantime | It stays as it is. Claude gets the new text and can look again |
| Claude corrects a line that was checked | It has to be checked again, whatever changed. Today a check only belongs to the Lithuanian and the English, so it would still count after another tip or alternative. So each line has a number that goes up when Claude changes it, and a check belongs to that number too. One of what was there before doesn't count, in the panel either, also when it's sent later |
| A release takes a line along just as Claude takes it out | Both wait for the same lock, and Claude can't take out a line or change a topic that any release has had |
| The course still comes from git, as on the test site | On the live site that's over. The test site says that its next deployment replaces everything |
| Someone gets hold of the key | They can write drafts and add recordings until an admin ends it. Learners see and hear none of it, and lines can be taken out again. A recording stays in the list, like all others |

## Order of work, one pull request each

1. **Keys:** the table, the right, the three endpoints, and the page where an admin makes and ends them. Tests: each way a key ends, an old sign-in, an editor who tries, and that the panel doesn't take a key.
2. **Reading:** `/api/mcp` with the five tools that change nothing. We then connect Claude to the test site, because only that shows whether Vercel lets it through.
3. **Writing:** the other six, and the key in the history. Tests: each case above, and one that goes the whole way from a new topic to a release, with a person's check in between.

Then a release, a key on the live site, and the 25 topics.

Step 1 also adds a [decision record](../adr/README.md) for the key, and a line in [Who may do what](admin.md#who-may-do-what).

## Considered instead

- **Signing in with OAuth,** as large services do it. Each person would use their own account, without a key to copy. But we'd have to run a sign-in server for other programs, which is a lot to get right for one person. If more people should use it, it can take the place of the key, and the tools stay the same.
- **A program on the owner's computer.** It needs the same key, and doesn't work on the phone or in the cloud.
- **Claude in the owner's browser,** clicking through the panel. It needs no code, but it's slow for 660 lines, and it could press everything that the owner can.
- **Writing to the database directly.** It goes around every check and the history.
- **Only a script for these 25 topics.** It needs the same way in, and is of no use for the next ones.

## Settled

- **Claude doesn't release, also when the owner asks for it.** A person presses the button. It can be added later, as a right that a key has or doesn't have.
- **A key ends after 90 days.**

## Later

- Having a voice read something, with the price first and a limit for each key.
- What learners get wrong, once it's clear how to treat text from strangers.
