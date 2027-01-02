# Making many recordings in the background

Agreed, 2 January 2027. [The trial](../adr/0026-runs-that-start-each-other.md) worked. The server can make a list by now and has the endpoints for the panel, but Check doesn't use them yet. It changes ["Many at once"](admin-build.md#from-a-bad-recording-to-a-good-one) in the admin panel.

## Why

"Make one for each" in Check makes a recording for every line on the list. Today the list is only in the browser: the page orders one, waits for it, and orders the next. So it stops when someone leaves Check, closes the tab or locks their phone. The list of those that sound wrong had 303 lines on 2 January 2027, which is a long time to keep a page open.

**This does:** after one press, the server makes the whole list. The page can be closed, and shows how far it is when it's opened again, on any device.

**This doesn't:** choose the new ones for the learners. Someone still listens to each. "Make a new one" for a single line stays as it is, because there someone waits to hear it.

## What people see

| When | Check shows |
| --- | --- |
| Before | The button with the price, as today. Above 500 credits it asks first: "They're made one after the other. You can close this page, and stop at any time" |
| While it works | "120 of 303 made", with a bar and "Stop". The new ones can be listened to already |
| It was started by someone else | The same, with their name. "Make one for each" is away until it's finished |
| It's finished | "303 recordings made", and how many couldn't be made, with those lines. It stays until someone closes it |
| It stopped by itself | How many were made, and why it stopped. "Make one for each" then offers the ones that are left |

The page asks how far it is every five seconds, only while a list is being made and the page is in view.

## How it works

The work stays in C#, where a recording is already ordered, paid and saved by `MakeRecording`. Vercel only wakes the server.

The container stops about [half a minute after its last request](../adr/0008-one-vercel-project.md), so it can't go on by itself after the answer. Instead, each **run** is a request that begins new lines for about a minute, and then starts the next run with a request to our own site.

```mermaid
sequenceDiagram
    participant P as Check
    participant A as API
    participant D as Postgres
    participant E as ElevenLabs
    participant V as Vercel Schedules
    P->>A: The whole list and its price
    A->>D: Save the list
    A->>A: Start a run
    A-->>P: Saved. The page can be closed
    loop About a minute
        A->>D: Stopped? If not, write down the next order
        A->>E: Read it aloud
        A->>D: Save the recording, or what went wrong
    end
    A->>A: Start the next run, until the list is done
    V->>A: Every hour: go on with a list that nobody works on
```

**Only one run at a time.** A run takes the list for three minutes, and again before each line. Another run that comes meanwhile does nothing. Three minutes is longer than one recording may take, so a list is only free when its run is finished or dead. Each run has an id of its own, and can only keep or give back the list while that id is on it. So one that was given up for dead can't disturb the run after it.

**Starting the next run.** A run first gives the list back, and then starts the next one. The next one takes the list, answers that it has begun, and keeps the request open while it works. The one before it waits only for that first answer. If it doesn't come, it tries twice more, and then leaves the list to the hourly schedule.

**The last line of a run can be a slow one.** ElevenLabs gets 45 seconds to answer, and the store three tries of 15 seconds each. So a run that begins no more lines after a minute can still need over two and a half. Vercel cuts a request off after [five minutes](../adr/0026-runs-that-start-each-other.md#what-the-trial-showed), and then the sound would be paid and lost. A minute and two and a half leave enough room, but a run may not begin lines for much longer than that.

**Stopping.** "Stop" is a wish on the list, not its end. The run reads it under the same lock with which it writes down the next order, so nothing is ordered after it. The list ends when the line in hand is finished, or counts as lost. Until then no other list can start. When no run has the list, as between two runs, it ends at once.

**Never paid twice.** Each line on the list has the id of its order from the beginning. `recording_orders` takes each id once, and the order is written down before anything is paid. If the server dies in the middle, that line counts as "no answer" after two minutes, as it does today, and the next run goes on with the next one. Nothing is ordered again by itself.

**The secret.** A run needs `CRON_SECRET`, which Vercel's schedule sends already. Without it, it's a 401. Our own request sends it too, so its address comes from the settings of the deployment (`VERCEL_PROJECT_PRODUCTION_URL` on the live site, `VERCEL_BRANCH_URL` on the test site) and **never from the request that came in**. Otherwise someone could have the secret sent to a site of their own. The test site is behind a Vercel sign-in, and [a token from Vercel](../adr/0026-runs-that-start-each-other.md#decision) gets the request past it.

## Not wasting credits

Nobody may be watching, so it has to stop by itself.

- **The price is checked for the whole list,** and nothing is saved if it isn't the one on the button.
- **It stops at once** when there are no credits left, or when a key is missing.
- **It stops after three problems in a row,** when ElevenLabs refuses or doesn't answer, or the store doesn't take the sound. Today one is enough, but then someone is there to press again.
- **A word that couldn't be cut out** is noted, and it goes on, as today.
- **At most 10,000 credits for one list.** The limit that the owner set for the key at ElevenLabs still counts as well.

## What happens when

| Case | Result |
| --- | --- |
| The page is closed, or the phone is locked | It goes on |
| The connection drops while the list is sent | The page sends it again with the same id. The list is saved once |
| Two people press at the same time | The first list counts. The second person sees it, and nothing of theirs is ordered |
| Someone presses "Stop" | The line that's being made is finished, because it's paid. Check says "Stopping" until then |
| The next run doesn't start | The hourly schedule goes on with the list. It can take over an hour, because the schedule can be late |
| The server dies in the middle of a line | That line counts as "no answer" and may have cost credits. The next run goes on after it |
| A new version is deployed meanwhile | The old server finishes its line if it has the time. The next run is on the new version |
| The person who started it may no longer make recordings, because their role is gone or is now Editor | It stops before the next line. The right `MakeRecordings` is checked each time, not only the role |
| A line is changed or taken out meanwhile | Its recording is still made, for the old words. Nobody hears it, and it costs about 20 credits |
| Someone makes one of the lines by hand meanwhile | There are two new ones to choose from |
| The keys for ElevenLabs or the store are missing | As today: a 503, and nothing is saved |
| A key goes missing while a list is being made | The list ends, and Check says why. Once the key is back, "Make one for each" offers the lines that are left |

## Tables

Both are new, in `course`. Nothing else changes.

| Table | Holds |
| --- | --- |
| `recording_lists` | Its id from the browser, who, when, the price, which run has it and until when, who wished to stop it and when, and when it ended and why: done, stopped, no credits, too many problems, no key, or no longer allowed. An index lets only one be without an end |
| `recording_list_lines` | The list, the number in it, the id of the order, the text, the voice, the way, what the voice reads, and what it means |

What became of a line isn't copied. It's in `recording_orders` under the same id, and a line without an order hasn't begun. An order with neither a recording nor a problem after two minutes counts as "no answer". `MakeRecording` only works that out when it's asked and doesn't save it, so the run and the progress in Check use the same rule, also when they count three problems in a row. The credits used this month are counted from there too, as today.

## Endpoints

The first four are under `/api/admin` and need `MakeRecordings`.

| Endpoint | Does |
| --- | --- |
| `POST /recordings/lists` | Saves a list and starts it. Each line is checked as for a single recording. The same id again answers with the list as it is. A 409 with the other list, if one is being made. A 400 for another price, or for more than 10,000 credits |
| `GET /recordings/lists/latest` | The newest list: its id, how many are made, who started it, and whether it ended and why. A 204 if there never was one. Check asks this when it opens |
| `GET /recordings/lists/{id}?after=` | The same for this list, and what became of its lines after that number. An earlier line comes again when its sound came after it counted as lost. Check stays with one list until it has seen its end, so it never mixes two |
| `POST /recordings/lists/{id}/stop` | Asks it to stop. Safe to repeat |
| `POST /api/recordings/run` | One run, outside `/api/admin`. Only with `CRON_SECRET`. Without a list it does nothing |

## What it costs

The project is on Vercel Pro. The server is awake for as long as the list takes, which is the same as today with the page open.

The hourly schedule wakes the database for about five minutes. The [reminders](reminders.md#how-it-works) do that already in the same hour. If the two start at different minutes, it's up to 15 more of the 100 free hours that the database has in a month.

## Considered instead

- **Keep the page open, but warn before closing it.** Little work, but a locked phone still stops it.
- **Go on in the same server after the answer.** That's how a C# server usually does it, but this one is stopped after half a minute.
- **A schedule every minute, without the chain.** The simplest of all, but it would keep the database awake all month for something that's rarely used. Its free hours would be gone in about four days.
- **[Vercel Queues](https://vercel.com/docs/queues).** They try again by themselves. But the documentation shows only JavaScript and Python for the side that does the work, so we'd have a second small service that does nothing but call this one. It's the next choice if the chain isn't reliable.
- **A [Vercel daemon](https://vercel.com/docs/daemons),** a container that's always on. It could be C#, but it would run all month for a few lists.
- **Several at a time.** Faster, but one mistake would cost more before it stops. It can come later.

## Steps, one pull request each

1. *Done:* **try out the chain on the test site,** with pretend work and no credits. It works, and [decision 26](../adr/0026-runs-that-start-each-other.md) says what it showed.
2. *Done:* the two tables, the run and the schedule. In the code it's an `OrderList`, and `WorkOnOrderList` is one run. Tests: two runs at once, a run that was given up for dead and comes back, a server that dies before and after paying, a stop while a line is being made, no credits, a key that goes missing, three problems in a row, also when one of them is a dead server, and an admin who becomes an editor.
3. *Done:* the four endpoints of the panel. Tests: the same list twice, two lists at once, another price, and someone without the right.
4. Check uses them, and `useMany` goes. The board "Recordings that sound wrong" shows the new states first. Tests: closing the page and coming back, a list from someone else, and a second list that starts right after the first.

Then a first real list of 20 lines on the live site, and someone listens to them.

## What the owner decided

- One list at a time. It keeps the spending easy to follow.
- At most 10,000 credits for one list.
- No email when it's finished, at least at first. Check shows it.
