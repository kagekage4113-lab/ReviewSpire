# ReviewSpire

**A Slay the Spire 2 mod that shows, after each run, why you lost and what you could have played instead.**

> Mod id: **Sts2CoachReview** / For Slay the Spire 2 **v0.115.0**, solo, **English and Japanese** (follows the language of the game)
>
> **This is the public beta branch.** It does not work on the main branch (v0.111.1). To switch: right-click the game in your Steam library → Properties → Game Versions & Betas → `public-beta`
>
> [日本語の説明](README.md)

![Overview: why the run was lost, the turning points and what the AI would have done](docs/easy_en.png)

**Overview**: the reason for the loss and up to three turning points. At point 3, the AI replayed the turn from the same hand and won 10 of 40; after the line actually played it won 0.

![Details: every move with its rating, and the line the AI found](docs/detail_en.png)

**Details**: every move with its rating, and the line the AI found for that turn.

The screenshots also have [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire) installed. ReviewSpire works without it.

## What it does

Just play. After a run, open **Run Review** at the top right of the main menu.

- **Overview**: a one-line verdict, up to three turning points, what the AI would have done, and what to try next run
- **Details**: win rate by floor, a rating for every move, your hand and piles, and the map (your path and the AI's pick)
- **AI's replay**: the AI replays every turn from the same hand, 40 times each. **Only moves that really cost you something are marked red.** If the AI could not win the fight either, the review says the path was the problem, or that it was mostly out of your control
- **Past Runs**: rate runs you played before installing this mod, or on your non-modded save ([more](#past-runs))
- **Watch the AI**: with [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire) installed, you can watch the AI play a fight in the practice window ([more](#watch-the-ai-watch-replay))
- **Compare with the AI**: see how a fight would have gone if the AI had played it from turn 1, by HP and turn by turn ([more](#compare-with-the-ai))
- While you play it only records. **It never clicks, and it never shows advice.** The AI plays only in a practice window you opened, and in the background game that makes the comparison

The text is made by filling fixed sentences with the recorded numbers. No language model is used, there is nothing to pay for and no API key.

## Install

**Run `install.bat` once.** The AI that rates the run ([AI Coach](https://github.com/jkomiyama/sts2_coaching) by jkomiyama) is installed with it.

1. Download one of these from [Releases](../../releases) and extract all of it

   | File | Contents |
   |---|---|
   | `ReviewSpire-x.x.x.zip` | ReviewSpire + the AI |
   | `ReviewSpire-AllInOne-x.x.x.zip` | ReviewSpire + the AI + [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire) |

2. Close the game and double-click `install.bat`. **The first time it downloads about 5 GB, which can take from a few minutes to tens of minutes.** If it stops halfway, run it again: it skips what is already done
3. Start the game as usual (if it asks whether to load mods, allow it)

You need Windows 10 / 11 (64-bit), the game at v0.115.0 and 7 GB free on the drive of the game. It uses an NVIDIA GPU if you have one, otherwise the CPU. If AI Coach is already installed, it is used as it is, with no download.

To remove it, run `uninstall.bat`. Your records are kept, and it asks whether to remove the AI as well.

**If you have ReplaySpire from the Steam Workshop, do not use the `AllInOne` zip**, or you will have it twice. The two mods work alone, installed separately, or together.

With both installed, the main menu has one button (**Review / Replays**), and **▶ Practice from turn N** lets you replay the fight you are looking at with the same draws.

**Keep both up to date.** The comparison needs ReplaySpire 1.2.0 or later ("Watch replay" and the turn buttons need 1.1.0).

## Compare with the AI

Pick a fight in Details, and "If the AI had played it from turn 1" appears to the right of the board. Press **Make the tables**, then Yes, to make them for every fight of the run.

- Each one appears when it is done. On our PC (with an NVIDIA GPU) 12 fights took about 2 minutes. It goes on if you close the review and stops when you start a run; press it again to make the rest
- It shows the AI's result (win or loss, turns, HP left) and the HP over time. **Green means you kept more HP than the AI, red means the AI kept more**
- **Details** there lists each turn side by side: HP, enemy HP, potions, powers and the cards played, in order
- For a run you have just finished they are made automatically once you are back in the main menu. To turn that off, set `auto_compare` to `false` (see below)
- Only for fights that ReplaySpire recorded, and only on the version of the game they were recorded on
- It is one try by the AI with the same draws and enemy moves. **The AI does not know the draw order**, and a single try includes luck

## Watch the AI, Watch replay

A small bar appears in the practice window of ReplaySpire (under the AI Coach panel; drag it anywhere).

| Row | What it does |
|---|---|
| **Watch the AI** | Plays the AI's top move |
| **Watch replay** | Plays back the moves you made in the run |

- On either row, choose "1 move" or "To the start of turn N", then press `▶`. If that turn has already passed, it starts over from turn 1. Press `■` to stop and play on yourself
- `＋` opens the speed (×1, ×2, Instant) and the turn buttons (◀◀ First, ◀ Back, Turn start, Next ▶)
- Tick "AI plays" in Details before you start practice, and the AI begins right away
- In shuffled practice only "Watch the AI" is available
- If something else has been played (by you or the AI), "Watch replay" goes back to the start of the current turn and plays your original moves. "Turn N ▼" lets you go to a turn of the recording or of the AI
- Once both have reached turn 2, a panel compares them side by side (close it with ×)
- The speed is remembered
- **The AI does not know the draw order.** It sees only what you can see, so it does not always win
- Practice runs on a temporary save. Your real save is not changed

## Past Runs

**Past Runs** at the top right of the review lists the runs in the game's run history, including your non-modded save. Pick one and press **Rate this run**; it takes a few seconds to about a minute.

- Drag over the list, or Shift / Ctrl + click, to rate several runs in a row. If you stop, finished runs are kept
- You get **the win rate by floor, what the win rate would have been with each other card in a card reward, and the AI's pick for paths and for the relic at the start of each act**
- Run history has no record of each move, so it **cannot rate your plays in a fight, and there is no practice**
- For runs on game v0.113 or later the numbers are almost the same as when recorded live (0.3 points off on average over 7 runs). Older versions built their maps differently, so those are rough (3-4 points off on average, sometimes more than 20)
- Co-op and Blitz runs are not listed
- Your saves are only read, never changed

## Good to know

- **The win rate is the chance that the AI would win the run if it played on from there.** It is the AI's estimate and is not always right
- The AI takes one or two minutes to load. Moves made before that are not rated
- The replays are calculated in the background after the run (a few minutes, up to half of the CPU). You can read the review before they are done
- In long boss fights the engine that replays turns is weaker than the AI that rates them
- In other languages the text is in English, with card and enemy names in the language of the game
- An update of the game or of AI Coach can break the mod

## What it does on your PC

- **Your play data is never sent anywhere.** The only downloads happen when you run `install.bat`: the official installer of AI Coach gets its parts (Python, PyTorch) and the model from where they are published. They go to `Sts2Coach_AI` in the game folder
- While you play it writes only to `%LOCALAPPDATA%\Sts2CoachReview` (AI Coach: `%LOCALAPPDATA%\Sts2Coach`). **It only reads your saves**
- **To make the comparison with the AI, it runs a second copy of the game with no window and no sound.** That copy uses its own save and settings inside `%LOCALAPPDATA%\Sts2CoachReview\compare` and does not connect to Steam. **Your real save is not touched.** It closes by itself when it is done or when you close the game. On a PC with little memory, set `auto_compare` to `false`
- After a run it starts `review/finish.py` with the Python of AI Coach, then `review/coach_engine.exe` for the replays
- It uses `127.0.0.1:47781` only as a mark so that two calculations never run at once. Nothing can connect from outside
- `coach_engine.exe` is not signed. You can delete it and the mod still works, without the AI's replays. How to build it: [engine/BUILD.md](engine/BUILD.md)

To see the advice of AI Coach while you play, set `hide_advice` to `false` in `%LOCALAPPDATA%\Sts2CoachReview\review.config.json`. Add `"auto_compare": false` there to stop the comparison from being made after each run.

## Build

You need the .NET SDK 8 or later, the game and AI Coach.

```powershell
dotnet build src\Sts2CoachReview.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2"
```

Put `Sts2CoachReview.dll`, `src/Sts2CoachReview.json`, `review` (with `coach_engine.exe`) and `licenses` in `mods\Sts2CoachReview`.

## Credits

- The AI that rates the run, the code that reads the screen and the word lists in `review/words.txt`: [jkomiyama/sts2_coaching](https://github.com/jkomiyama/sts2_coaching) (MIT). The `AI_Coach` folder in the zip is its official release, unmodified
- The turn replays and the detailed board export: [tfriedel/spire-mentor](https://github.com/tfriedel/spire-mentor) (MIT)
- Playing the cards in Watch the AI (`src/Hands.cs`): [YuuLuo/spire-advisor](https://github.com/YuuLuo/spire-advisor) (MIT)
- The look of the screen, and practice: [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire) (MIT)

Art, icons and card text are read from your own copy of the game and are not in this repository.

MIT license ([LICENSE](LICENSE), [licenses](licenses)). Slay the Spire 2 is a game by Mega Crit. This mod is unofficial and not affiliated with Mega Crit.
