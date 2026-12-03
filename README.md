# CoinChain — headless rules simulator

Rules engine, bots and an experiment runner for a coin-chaining puzzle (draw a path of adjacent coins summing to exactly
5 / 10 / 25 / 100, merge or bank, gravity, seeded refill).

```
Core/   pure C# 9 rules (no UnityEngine, no packages, no System.Random) — drop the folder into a Unity project
  GameConfig.cs      all rule switches (variant A/B/C, size, 4/8-neighbour, placement, weights, half-dollar,
                     MaxChain, BarRule, StreakPayout)
  Rng.cs             xorshift64* on a ulong owned by the game state (splitmix64 seeding)
  Topology.cs        cell indexing (row 0 = top), neighbour lists
  GameState.cs       full cloneable state (cells, RNG state, hot coin, streak, vault tiles, counters)
  MoveEnumerator.cs  distinct-move enumeration (exact; exact-short + sampled-long for unlimited AnySum chains)
                     + AnyMove / AnyDollar existence checks (always exact)
  Rules.cs           NewGame, ValidatePath, Apply (remove, place/bank, gravity, refill, dead-board reshuffle /
                     composition-dead redraw), CompositionAllowsMove, EnsureMove
  MoveTrace.cs       optional ordered event list filled by Rules.Apply (for animation / logs)
  Level.cs           level layer: LevelDefinition (plain data + JSON), LevelGoal, LevelSet, LevelRules, LevelGame
  MiniJson.cs        dependency-free JSON reader/writer (no System.Text.Json; works in Unity)
Sim/    console runner: bots, experiment grid (Experiments.cs), rule-tuning sweep + tune2 (Sweep.cs), bench2, self-tests,
        level bots (LevelBots.cs: goal-aware planner, noisy planner), level generator / calibrator (LevelGen.cs)
Levels/ campaign.json (60 levels, 4 places) + campaign-report.md (calibration table, difficulty curve)
        rooms.json (places + wish lists, prices in cents) + economy-report.md (savings per level, purchase rhythm)
results/  first run (old rules): tables.md, results.csv, run_stdout.txt, run_log.txt
          rule tuning: tuning.md (tables + reading), tuning.csv, planner_tuned.txt, sweep_stage{1,2}_stdout.txt; selftest.txt
build.sh  build script (Git Bash)
```

## Unity prototype (grey box, WebGL)

`Unity/` (Unity 6000.3.28f1, built-in pipeline, uGUI) plays the rules from `Core/` with no copies: `Core/` is a local UPM
package (`Core/package.json` + `CoinChain.Core.asmdef`, `noEngineReferences`), referenced from
`Unity/Packages/manifest.json` as `"com.coinchain.core": "file:../../Core"`. Unity writes `.meta` files next to the
sources; `build.sh` only compiles `Core/*.cs`, so the console build is unaffected. The scene holds one object
(`CoinChain`, with the `GameApp` component); camera, canvas, board, HUD, layouts (`Layout.cs`), art (`Theme.cs`) and sounds (`Sfx.cs`) are all made at runtime.
`Rules.Apply(..., trace)` fills a `MoveTrace` (ordered events: streak, removes, place/bank, falls, spawns, dead-board
revive) that drives the commit animation.

### The look: screens2 layouts, imported raster art, Nunito

The look is data, never hand-placed in code:
- **Layouts.** Every screen is a `design/screens2/layout/*.json` file (the designer's declarative layout: element type, sprite
  or text, rect in pt on a 390 x 844 canvas, anchors, insets, `nx/ny` on a background's art, `center_between`, 9-slice use,
  type token, draw order, `compact` / `tall` overrides). `Assets/Scripts/Layout.cs` is a C# port of
  `design/screens2/tools/render.py`'s geometry: it builds uGUI objects per element (image, text, button, iconbutton, toggle,
  progress, badge, rect, board slot) and re-lays them out when the screen changes. Game code only binds content by id
  (`Text`, `SetSprite`, `SetValue`, `Show`, `Patch`). A layout change is a data change. Four screens the designer did not draw
  (info, run over, playtest log, Lab) are layouts in the same format in `Assets/Resources/CoinChainScreens`.
- **Units and profiles.** 1 pt = 1 CSS px (`devicePixelRatio` device px), so a 390 x 844 phone is the "tall" profile and
  360 x 640 the "compact" one (compact when height / width < 1.9). The safe area comes from CSS `env(safe-area-inset-*)`;
  `?safe=47,34` / `?safe=24,0` reproduce the design's reference insets. Wide windows show a phone column.
- **Tokens.** `design/screens2/tokens.json`: colours, type styles (size, line, weight, outline), elevation, button sizes,
  component sizes, motion. Shadows are drawn by the engine from the four elevation tokens (a blurred copy of the sprite's
  alpha, made by the importer, tinted navy and offset).
- **Fonts.** Nunito only (SIL OFL, `Assets/Art/Fonts/OFL-Nunito.txt`): Black 900 for display and numbers, ExtraBold 800 and
  Bold 700 elsewhere. `Assets/Editor/FontBuilder.cs` bakes static TMP SDF assets (72 pt sampling, 12 px padding so the
  outlines fit) with ASCII plus ¢ × · – — ‘ ’ “ ” … ∞ − ✓ (→ ← are not in Nunito). Changing numbers use tabular figures
  (`<mspace>` at the widest digit). Text is centred like the renders: the optical box (baseline to cap height, x-height
  aware) vertically and the ink box horizontally; outlines grow outward. Build with `-rebuildFonts` after changing fonts.

**Owner review changes on top of screens2** (2026-12-01, in code, marked "owner review"): white labels on enamel get a soft
1.5 pt drop shadow in the token's ink instead of the outline (`TextKit.StrokeAsShadow`); the board checker is a little
deeper and the coin contact shadow larger; the nickel is graded grey (`art-sources.json` "grade"); IOU slips are drawn as
the gen13 slip (tinted toward manila so a selection on it stays distinct), a paid slip shows PAID briefly, then the tile; the board is
centred between the HUD and the jar's top; popups over play hide the board (frame, tiles and coins); titles widen their tab
("Level 12 complete"); the win card drops the static scraps and fires the gen13 burst from the jar mouth (10 pieces, 0.8 s);
the lose card drops the
quarter; Pause has a neutral Restart and 16 pt row gaps; the segmented control is a white track with a sliding sky thumb;
the home room is the gen13 room, bought ones stand on a contact shadow, "My Place" sits on a paper tab, locked launcher
entries keep their name dimmed with the padlock top-right; map nodes are evenly spaced along the road centre line (gen13
path files), one number style, a "You are here" side tag; goal notes fit their rows; home popups dim 62%.

**Round 2 review** (2026-12-01, marked "round 2"): home shows the full art width, top aligned (only the floor is cropped);
unbought wishes are not drawn except the next one, its own sprite desaturated at 40-55% opacity (2 s pulse); the wish tag
is the compact paper bubble (gen11 kitA-paper/09 as `tag_bubble`, 150 pt wide or the name's width, one-line name, "$x of
$y", 6 pt bar) with its pointer on the wish, clamped clear of the top bar, the Level button and the screen edges; the
savings jar sits whole 16 pt inside the left edge and the "My Place" tab lines up under the pill. Permanent board holes are
the frame's blue with a darker recessed well; the IOU goal icon is the gen13 slip in the board's tint. The goal card is
drawn by the engine (paper colour, the card's soft float shadow, the kit tape centred on the top edge), sized to its rows,
turned 1.5 deg as one piece, over a 35% scrim. Map: green tick badges with a white ring, the current node at 45% of the
height, nodes fade out over the last 40 pt before the title tab and the Level button. The secondary (white) button has no
lip: white face, 2 pt sky rim, one engine shadow (`Tools/make-flat-button.py` writes `Tools/art-generated/btn_flat*.png`).
The win jar has no number on its band. The HUD note turns 1 deg and is 96 pt tall (tall profile) so it lines up with the
Moves badge. The Free Play tab opens the Free Play popup, which offers "Resume run" when a run was left via Home (kept for
the session). Runtime layout patches can target one profile (`Patch(id, "tall", {...})`).

**Round 3 review** (2026-12-01, marked "round 3"): no in-room preview of the next wish; its spot gets a soft white ring
(`Art.SoftRing`, 70%, pulsing 0.95-1.05 in scale over 2 s, still with Reduce motion): a 56 x 20 pt floor ellipse under big
pieces, a 36 x 13 pt one on furniture, a round 28 pt one on walls (no ring when the spot is behind the Level button on the
compact profile). The wish tag carries a 40 pt full-colour thumbnail of the wish (up to 190 pt wide, long names wrap) and is
placed among candidates around the ring (above-left / above-right, raised up to 80 pt with a dotted leader, or under it) by
the least covered art: the importer writes a 24 x 52 "busy" map per place background (edge energy + local contrast) into
`ui.json`, and the bought wishes count too. Tapping the tag or the ring opens the buy card when affordable, else the Wish
List; an affordable wish's tag shows a green "Buy" chip and hops every 4 s. The goal card is the HUD's Goals sticky note
scaled uniformly to 300 pt (title 24, 36 pt rows, 12 pt gap), no tape. Board holes are the frame's face blue with a soft inner
shadow on the top and left edges. The IOU goal icon has "IOU" lettered across it in the engine (object "IconArt", part of the
icon, left out of the text-size audit). Map nodes hide while the level start popup is open. Tall popups (pause, win, lose)
hide the board; a small one (restart confirm) leaves it visible under the scrim. The out-of-moves jar is as tall as the win
card's.

**Round 4** (2026-12-01, marked "round 4"): gen14 art. The Workshop is `place-studio2` with the gen14 wishes
(speakers on the shelving, camera between them, clamp lamp, guitar, side-on piano) and zooms 1.10 from the top centre
(`places[].zoom` in `art-sources.json`; the wishes follow the art rect); the Getaway is `place-getaway2`, with the canoe as a
fixed scene layer at its own scene position and a separate Wish List / tag thumbnail (`thumb` on a place part, shipped as
`wish_<id>__thumb`); the Balcony keeps its scene with gen14 placements. The IOU slip is gen14 `iou2` (cream manila, no
engine tint), drawn at 0.98 of the cell, with its own PAID state and goal icon. The goal card uses gen14 `note-150`. The
selection is per coin: a 3 pt golden ring hugging each selected coin (green on a valid target; `sel_ring` /
`sel_ring_valid` from the sprites2 ring), the coin lifts 2 pt and scales 1.06, and each tile gets a soft 45% fill with
rounded corners; no outline round the group. The sum tag is 85% size, 6 pt beside the last coin on the freest side
(up / left / right: a selected or off-board neighbour preferred, never the cell in the drag direction). The wish-spot ring
is white 90% with a soft navy edge (64 x 24 pt on the floor; under the piece for wall / overhead wishes); the tag sits
directly above (or for wall pieces below) its ring, 8 pt away, at most 24 pt off, never over the top bar, the Level button
or the launcher.

**Round 5** (2026-12-01, marked "round 5"): the sum tag is a 30 pt text-only pill (white, navy text, a 2 pt border in the
ring colour) centred on a cell boundary of the last coin on the side the chain was heading (top edge for a single coin or
an upward step, bottom edge for a downward step, the top corner on the step's side for a sideways step), clamped inside the
board frame; one rule for the live and the tutorial tag. `webgl-check.mjs` (design phase) checks that it covers no coin
centre for a straight chain, an L-shaped chain, chains ending at each board edge and a single coin, on both profiles
(board state `tagCovers`). Board holes are notches: no tile, the desk shows through, and the neighbouring tiles cast a soft
shadow into them. Wall / overhead wishes (the string lights) get no ring; the tag alone points at the piece. Owner request:
the HUD Moves badge is centred on the screen; the Goals note is a narrow portrait note at the left (gen14 note-130 as a
9-slice, `note_tall`, the curled corner kept whole), 108 pt wide (100 compact), its top on the badge's top, goals stacked
one per row (icon 30 / 28 pt, count in Nunito Black 22), "Goals" on top (two lines when long); the board keeps 12 pt clear
of the tallest (two-goal) note.

**Round 6** (tutorial, marked "round 6"): the coach hand touches the coin with its fingertip only (on the last reached
coin's rim, 30% of the radius inside, to the lower right), turned 40 deg so the hand runs right, away from the path; the
sum tag draws above the hand. The coach bubble leaves the board: centred under the board frame (16 pt, 10 pt on a short
screen with an 86 pt bubble), pointer up, at most 300 pt wide; when the jar or Undo leaves no room below it goes between the
top bar and the board, pointer down. The suggested path cells are a soft white fill at 60% with rounded corners (no outline,
no padded cut-out); the coach dim is 40% so dimmed denominations stay readable. `Layout` supports `flipy` (the shadow flips
too).

**Art pipeline (restyle without code changes).** `python Tools/import-art.py` reads `Tools/art-sources.json` and writes
`Unity/Assets/Art/Resources/CoinChainUI/`:
- every sprite id the layouts and the game use: the screens2 kit (`design/screens2/sprites/registry.json`) plus the
  overrides in `art-sources.json` (gen12 popup card, bottom sheet, nav bar, moves pills, savings pill with the jar, goal
  card, "left to go" strip, "You are here" tab, street sign, PAID stamp, jar fill levels and hero, object icons; gen11
  pieces; the sprites2 board, coins and icons). Kit sprites get their baked grey shadow stripped and are trimmed with
  `prep_sprites.py`'s own functions; body, 9-slice border, label face (`frame` / `rim` measured, or given) and a fixed
  slice scale (`face_pt`) are measured; each is downscaled to what a 3x phone shows; 9-slice middles are collapsed;
  everything is packed into three 2048 px atlas pages (`atlas_N.png`, ASTC 6x6 on WebGL, no mipmaps);
- one shadow sprite per (sprite, elevation) the screens use, stored at quarter size;
- the hybrid coin flip (12 frames) and absorb spin (6 frames) strips, cut into frames;
- the full-screen backgrounds as JPEG bytes decoded on first use (gameplay, home with its ceiling cropped, the three later
  places, the three looping map tiles with their road centre line from gen13's path files, or measured when none is given);
- the room placements (wish sprite, `nx / ny / nw / nh` on the place's art) from gen13's `spots*.json`;
- `ui.json` (the manifest), `tokens.json` and `layout/*.json` (copies), and Nunito into `Assets/Art/Fonts`.

To restyle: point an id at a new file in `Tools/art-sources.json` (or regenerate the file in place), run
`python Tools/import-art.py`, rebuild. A `null` entry ships no art for that id (the two gen12 wishes flagged for redo, the
studio piano and the getaway canoe, use that placeholder hook: the wish works, it is not drawn in the room).

```powershell
python Tools/import-art.py                                  # art + layouts + tokens + fonts into Unity/Assets/Art
$U = "C:\Program Files\Unity\Hub\Editor\6000.3.28f1\Editor\Unity.exe"
& $U -batchmode -quit -projectPath Unity -buildTarget WebGL -executeMethod CoinChain.EditorTools.Builder.BuildWebGL -logFile build.log   # add -rebuildFonts after font changes
powershell -ExecutionPolicy Bypass -File serve.ps1          # python http.server on 0.0.0.0:8080, prints the phone URL
node Tools/webgl-check.mjs http://127.0.0.1:8080/ verify  # core + cashcow + campaign + savingup + design phases; screenshots in
                                                            # verify/ and verify/{cashcow,campaign,savingup,newlook}/; report.json
                                                            # (CC_ONLY=core|cashcow|campaign|savingup|design runs a subset;
                                                            # CC_SCENES=home,win limits the design phase)
bash Tools/check-unity-scripts.sh                           # fast compile check of the Unity scripts with csc (no Unity launch)
node Tools/shots.mjs http://127.0.0.1:8080/ verify/look "home=?scene=home&safe=47,34@390x844@3500"   # quick screenshots
```

**Design comparison.** `?scene=<screen>` (one of the 19 screens2 screens) drives the real game into that screen's state
(a level built from the layout's board cells and goals, a real selection, the real coach, the real popups) and applies the
layout's own texts and values on top, holding animations still. The `design` phase of `webgl-check.mjs` shoots each scene at
390 x 844 and 360 x 640 (3x) and `Tools/design-compare.py` compares it with `design/screens2/render`: SSIM, mean colour
difference, and the largest position error of every element against `render/resolved` (rects reported by the game with
`RequestRects`). Results: `verify/newlook/design-compare.md` / `.json`, side-by-sides `verify/newlook/compare-<screen>.png`.

The WebGL build is gzip-compressed with the JS decompression fallback, so any plain static server works (no headers).
URL options: `?autostart=endless|run40|daily`, `?seed=123`, `?demo=1` (`&demohold=4`), `?mute=1`, `?reducemotion=1`,
`?moves=N`, `?relaxed=1` (Free Play with no move limit, same as Settings > Free Play moves > No limit), `?level=N`,
`?screen=map|wishlist`, `?autoplay=1[&from&to&speed]`, `?resetprogress=1`, `?unlockall=1`, `?savings=CENTS`,
`?v1save=<json>` (writes an old star save and migrates it), `?scene=<screen>` (design comparison), `?safe=top,bottom`, and debug boards `?debug=frame` (mid-drag state), `framehome`,
`streak` (builds a x4 dollar), `dead` (forces a reshuffle). The page exposes `window.__coinchain` (board, grid + frame
rects, run state, savings, every visible button's rect in frame pt) for automation; `unityInstance.SendMessage("CoinChain",
"RequestAudit", "")` publishes `audit` (smallest rendered text and smallest touch target on screen, measured from the scene).

### Saving-up theme (design/uiux-audit.md sections C-G, aged up for an adult audience)

You save up for things you want: one currency, **savings** (dollars and cents). No stars, no child protagonist, no piggy
bank: the savings symbol is a coin jar.
- **Economy** (`Core/Economy.cs`, shared with the simulator): a first win pays level pay (by place: $1 / $1.50 / $3.50 / $4)
  + the bills banked in the level ($1 each, x streak) + 10¢ per move left; a replay pays level pay only; a loss nothing.
  Wish prices live in `Levels/rooms.json`, tuned by `Sim levels economy --tune` (`Levels/economy-report.md`: first wish $2
  after level 2, then one every 2-4 levels, each place done around its last level).
- **Places and wishes**: My Place (houseplant ... bicycle), Market Street (herb planter ... egg chair), The Workshop (desk lamp ... digital piano), The Getaway (suitcase ... canoe); 5 wishes each, bought in any
  order once a place opens. Internal ids are the old room/item ids, so saves keep what they bought.
- **Save v2** (`cc_progress_v2`): wins per level, savings, bought wishes, first-session flags, hint counters. A v1 star save is
  converted on load (each beaten level credits its pay, each unspent star $1, bought items kept), never wiped.
- **First session**: launch goes straight into level 1 (no home); a ghost finger drags across the exact coins with the rest
  of the board dimmed and input limited to that path; L1 -> L2 directly; after L2 the win card's one button is "Buy
  houseplant" and home opens with a coach note on the wish tag. Coached steps: L1-L5 (forced), L16 / L31 / L46 (blocker ring +
  finger, free input), L49 / L53 (a line). Reactive hints (tap without drag, invalid sum, over six coins, diagonal; 3 times
  each) and an idle finger (8 s, levels 1-15). Settings > How to play replays level 1 as practice (pays nothing).
- **Level loop**: an auto goal card (1.6 s, any tap skips) instead of a start popup; the start popup appears only from the map
  and the Daily Deal. HUD: goal note with remaining counts (PAID stamp when done), moves pill (coral at 3 or fewer), pause;
  bottom bar Undo (from L3), change meter "65¢ toward $1" and the jar (from L4). Win: board dims, "Well saved." note, leftover
  moves fly into the jar as dimes (skippable), one card with one button (Continue, or "Buy <wish>" + "Next level"). Lose:
  "Out of moves" strip, then "So close." with what was left and Try Again (one tap).
- **Home**: the place with bought wishes placed and the next one as a faint preview, savings pill, wish tag, Level button,
  launcher (Map from L3, Wish List, Daily Deal and Free Play from L5; locked ones padlocked with "Level N"). Map: Market Street (looping street tiles),
  64 pt nodes (current 80 pt, green ticks on beaten levels). Pause and Settings use labelled switches; Restart and Home ask
  first; the developer Lab opens with 5 taps on the version line in Settings.
- **Daily Deal**: today's seeded board as a level (save $12 in 40 moves), pays $1 + $2 bonus once a day. **Free Play** (old
  Endless) pays no savings.
- Everything is built from existing sprites and plain shapes with clear object names (GoalNote, MovesPill, Jar, ChangeMeter,
  WishTag, LevelButton, Launcher, PlaceScene, Wish_<id>, JarHero, GhostFinger, CoachDim, CoachNote, TitleTab, PaidStamp ...);
  optional art-pass sprites are used when present: `bill`, `jar`, `jar_hero`, `icon_jar`, `iou`, `box`, `ghost_finger`,
  `wish_<id>`, `icon_wishlist`, `icon_daily`, `icon_freeplay`.

### Play feel taken from the Cash Cow study (`design/benchmark-coin-games.md`)

Presentation only; no rule in `Core/` changed, every level and stored solution is untouched.
- **Selection without links.** Nothing is drawn between coins. Selected coins lift (x1.06, the finger coin x1.10) and their
  cells get one warm translucent region (rounded cell squares + bridges between touching selected cells, one outline round
  the union, one stencil value so overlaps keep one opacity). It tints coral over a dollar. Unselected coins are not dimmed.
- **Sum tag** beside the last coin: running sum while building; on a valid sum it shows the coin it will make (or the gold
  bar, with the streak multiplier) in place of the number.
- **Backtrack and cancel.** Dragging back onto the previous coin removes the last coin (repeatable to the first). Letting go
  on a sum that makes nothing, or off the board (the tag says "Let go to cancel"), cancels with a soft falling tone and a
  fading region. No move is spent by a cancel.
- **Every merge shows progress.** "+25¢" floats up from the new coin and the change meter in the bottom bar fills
  ("65¢ toward $1"): cents of coins made by merges since the last bar; a bar consumes 100 (the rest carries) and the meter fills
  to full first. It never touches the bank or any goal.
- **Merge and bank motion.** Merging coins flip edge-on and slide into the last cell (180 ms); the new coin pops there. A
  dollar flies into the jar as a bill (the gold-bar sprite until the art pass), lands with a squash and a small bounce, and
  the jar label counts up. Refills below a crate slide out from under it with normal fall timing (they used to pop in place).
- **Free Play, no limit** (Settings > Free Play moves, or `?relaxed=1`): no move is spent, no run-over; bests are kept apart.
- **Chain cap** stays at 6 in every level and in the default Endless rules: the Cash Cow developer found that uncapped sums let
  players wander until any path reaches $1, which removes the search; keep caps at 6-10 when making levels.

## Build (no .NET SDK needed)

The machine only has the .NET 8 runtime, so `build.sh` runs Unity's bundled Roslyn compiler on that runtime and
references the runtime's own managed assemblies (native DLLs are skipped):

```bash
./build.sh                      # -> build/CoinChain.Core.dll (compiled with -langversion:9), build/Sim.dll, build/Sim.runtimeconfig.json
```

It looks for `csc.dll` under `C:\Program Files\Unity\Hub\Editor\{6000.3.28f1,6000.6.8f1,6000.4.6f1}\Editor\Data\DotNetSdkRoslyn\`
and the newest `C:\Program Files\dotnet\shared\Microsoft.NETCore.App\8.*`. Override with `CSC=...`, `NETCORE_DIR=...`, `DOTNET=...`.

## Run

```bash
DOTNET="/c/Program Files/dotnet/dotnet.exe"
"$DOTNET" build/Sim.dll selftest            # rule tests + the two worked boards; exit code 0 = pass
"$DOTNET" build/Sim.dll run                 # full experiment grid (~10-12 min on 16 threads) -> results/
"$DOTNET" build/Sim.dll run --only "C 4n" --games 100 --out /tmp/x   # subset
"$DOTNET" build/Sim.dll tune --games 96     # leaf-heuristic weight sweep on held-out seeds
"$DOTNET" build/Sim.dll bench               # enumeration cost, 4n vs 8n
"$DOTNET" build/Sim.dll bench2 [--games 48] [--only unl]   # move-space size / cost per MaxChain x BarRule x weights,
                                            #   and sampler coverage vs exhaustive for unlimited chains
"$DOTNET" build/Sim.dll tune2 --configs C-tri:6:any,A:unl:4Q --weights mid,small --tuned results/planner_tuned.txt
                                            # per-config planner leaf-weight grid on held-out seeds; appends best to file
"$DOTNET" build/Sim.dll sweep --tag stage1 --tuned results/planner_tuned.txt          # rule sweep, 48 configs (~2 min)
"$DOTNET" build/Sim.dll sweep --tag stage2 --configs A:6:any,C-tri:8:4Q --weights small,penny --tuned results/planner_tuned.txt
```

```bash
"$DOTNET" build/Sim.dll levels gen [--only 31-45] [--out Levels]   # build + calibrate the campaign (~2 min, deterministic);
                                            #   --only regenerates a range and keeps the other levels from the existing file
"$DOTNET" build/Sim.dll levels economy [--runs 100] [--tune]   # savings per level (planner + noisy bots), purchase rhythm,
                                            #   Daily Deal target -> Levels/economy-report.md; --tune rewrites the wish prices
"$DOTNET" build/Sim.dll levels verify [--file Levels/campaign.json]  # reload JSON, replay each stored planner line, re-run the
                                            #   planner: every level must be won within its move limit with no dead board
```

### Levels (campaign)

Additive rules in Core, all off by default (Endless is unchanged, bit for bit):
- **Board shape**: `GameConfig.HoleMask` (bit per cell). Use `Topology.For(cfg)`. Holes never hold coins (value 0), have no
  neighbours, and coins fall straight past them (`Topology.ColumnCells`).
- **Per-column refill**: `GameState.ColumnRng` (null = the single stream). `Rules.UseColumnRefill(state, seed)` gives each
  column its own seeded sequence, so the k-th coin entering a column is the same on every attempt. Reshuffles still use
  `RngState` (deterministic).
- **Crates**: `GameState.CrateMask`. A crated coin is never part of a path and does not fall (coins above rest on it; empty
  cells below it are refilled). It opens when the path includes an orthogonally adjacent cell (`MoveEventKind.CrateOpen`).
- **Deposit tiles**: `GameState.TileMask` (not variant-B vaults). Cleared when a merge (sum < 100) places its coin on the tile
  (`MoveEventKind.TileClear`); tiles never move.
- **Counters** for goals: `CoinsMade(value)`, `BarsAtLeast(streak)`, `TilesCleared`, `CratesOpened`, `Banked`.
- `GameConfig.CustomWeights` (1/5/10/25; null or empty = the weight set).

`LevelGame.Start(def)` plays one attempt: `TryPlayPath(path, trace, out result, out reason)`, `Progress(i)` (current /
target / done / label per goal), `Status` (Playing / Won / Lost), `Stars`, `MovesLeft`; `GoalComplete` events are appended to
the trace. Goals: `BankCents(X)`, `MakeCoins(value, count)`, `StreakBars(minStreak, count)`, `ClearAllTiles`, `OpenAllCrates`.
Board JSON rows use tokens `#` (hole), `25` (coin), `25c` (crated), `10t` (on a tile).

`sweep` / `tune2` config specs are `VARIANT:CHAIN:BAR` with VARIANT in `A`, `C-lin`, `C-tri`, `C-dbl`, CHAIN in
`4..58` or `unl`, BAR in `any` / `4Q`; `--weights` takes `mid,small,penny,rich`. `sweep` runs 200 games per bot by default
(`--games`), bots Planner, Greedy, GreedyBig, Random, GreedyHot, and writes `{out}/tuning_{tag}.csv` and
`{out}/tuning_{tag}_tables.md`. Planner depth/beam come from `--depth` / `--beam`; leaf weights from the `--tuned` file
(exact config-key match), else `--alpha/--wq/--whot/--wquad/--hotnext`.

`run` options: `--games N` (4-neighbour, default 400), `--games8 N` (default 200), `--fuel-games N` (default 200),
`--depth D` / `--beam B1,B2` (planner, default depth 2, beam 8), `--fuel-depth`, `--fuel-beam` (default 2 / 4),
`--alpha`, `--wq`, `--whot` (leaf weights, default 0.75 / 3 / 2), `--budget8 N` / `--budget8-look N` (8-neighbour
node caps, default 60 000 / 15 000), `--bots Planner,Greedy,GreedyBig,Random`, `--only <substring>`, `--out <dir>`.

## Rule details and interpretations

Everything below is deterministic given (config, seed).

- Coordinates are (col, row), row 0 is the top row; gravity pulls toward higher rows.
- A move is a path of 2..MaxChain (default 10; `0` = unlimited) distinct, pairwise-consecutive-adjacent cells summing to
  5, 10, 25, 100 (+50 with the half-dollar switch). Under `BarRule.FourQuarters` a 100 is valid only as exactly four 25c
  coins; every other path summing to 100 is invalid (`ValidatePath` says "a bar must be exactly four 25s"). Moves are deduplicated on (cell set, placement cell); a 100 has no placement, so it is keyed on the
  cell set only.
- Resolve: remove the path; sum < 100 → coin of that value on the last (or first) path cell; sum = 100 → bank. Then
  gravity, then refill. Refill draws go column by column, left to right, lowest empty cell first, from the state's
  xorshift stream with the selected weights. The initial board uses the same weights.
- Half-dollar switch: 50 becomes a target, so 50c coins can be created by merges. Refills never spawn 50s (only 1/5/10/25
  weights are defined).
- Dead board: after a move with no valid move left, `Rules.EnsureMove` first asks `CompositionAllowsMove`: does some
  sub-multiset of 2..MaxChain coins on the board total a target (a bar only as four 25s under FourQuarters)? Any coin
  sequence fits along the board's snake path, so this is exactly "can a reshuffle ever help".
  - Yes, **ordinary dead** (`DeadBoards`): the coins are reshuffled (Fisher–Yates, seeded) until a move exists; the hot
    coin moves with its coin and vault tiles stay on their cells (200 failed shuffles -> redraw, a safety net only).
  - No, **composition-dead** (`CompositionDeads`, e.g. dimes with no nickels under FourQuarters, or pennies under a cap of
    4): every cell is redrawn from the weights using the game's RNG stream, the hot coin is cleared and `Redraws` counts it.
  One dead board = one count. A dead initial board gets the same treatment (`InitialShuffles`, `InitialCompositionDeads`).
- Variant C: streak is updated on every move (`includes hot coin ? streak + 1 : 1`), the hot coin is the coin the
  previous move created, tracked through gravity and shuffles; a 100 banks 100 × multiplier(streak) and leaves no hot coin.
  `StreakPayout`: Linear 1,2,3,4 (original), Triangular 1,3,6,10 (N(N+1)/2), Doubling 1,2,4,8 (2^(N-1)). A hot coin can only
  grow (5 -> 10 -> 25 -> 100), so streak 4 is the maximum without the half-dollar.
- Weight sets for 1/5/10/25: small-heavy 45/30/20/5, mid 35/30/25/10, rich 25/30/30/15, penny-heavy 55/30/12/3.
- Variant B: 3 vault cells chosen at random at start. When a merge (sum < 100) places its coin on a vault cell, the coin's
  value is banked as a bonus (at placement, before gravity) and that tile moves to a random cell that is not currently a
  vault and not the cell it left.
- Fuel format: start with 20 moves; a move that banks `b` cents returns `R × floor(b/100)` moves (so in C a ×2 dollar
  returns 2R); stop at 0 moves left or 300 moves played. Bots are fuel-blind (they plan to the 300-move cap), so a single
  300-move run per seed gives the exact R=1/2/3 games as prefixes (game ends the first time the counter reaches 0).
  R=1 is an extra not asked for; it is free to compute.

## Bots

All bots see the real state but never draw from its RNG (the runner asserts the RNG state is unchanged after every
decision). Their own tie-break randomness comes from a separate per-(seed, bot) xorshift stream. Every bot plays the same
seeds, so initial boards are identical and gaps are computed as paired per-seed differences.

- **Random** — uniform over the distinct valid moves.
- **Greedy** — max cents banked this move (dollar × streak, vault bonus), tie-break highest coin created, then random.
- **GreedyHot** — Greedy, but among equal immediate payoffs prefers moves that use the hot coin (a streak-aware human);
  same policy as Greedy without a hot coin. Used by `sweep` as an honesty check on variant-C gaps.
- **GreedyBig** — max chain total (dollars first, then 50/25/10/5), random among equals; ignores hot coin and vaults.
  In variant A it is the same policy as Greedy (identical distribution, different random tie-breaks).
- **Planner** — beam look-ahead with *unknown* refills. Ply 1 applies every legal move to a look-ahead copy in which
  refilled cells become `Unknown` (they fall with gravity but can never be part of a path), vault tiles that would move
  vanish, there is no reshuffle and no RNG use. Each child is scored `cents banked + H(child)`; the best `B1` (8) are
  expanded. Ply 2 enumerates the moves visible on known cells and scores `r2 + H + ΔH(move)`; the value of a ply-1 move
  is `r1 + max` over that (deterministic max — the planner controls its own moves). Depth 3 (ablation only) keeps `B2`
  (3) ply-2 moves per candidate and adds one more ply. Near the end of a fixed game, depth is cut to the moves left and the
  heuristic is turned off on the final move.
  `H(s) = α·(cents of known coins + E[refill]·unknown cells) + wQ·(adjacent pairs of coins ≥ 25) + [C] wHot·streak·value(hot coin)`,
  `ΔH(m)` = the same quantity's change computed from the move alone (α·(E[refill]·cells freed − 100·[dollar]) + hot-term
  change; the quarter-pair term is skipped at the last ply). Weights α=0.75, wQ=3, wHot=2 came from a 27-point grid
  (`tune`) on a disjoint seed range. In variant C the hot term uses the payout multiplier:
  `wHot·multiplier(streak)·value(hot coin)`, or `multiplier(streak+1)` with `HotNext`. Optional `wQuad` adds a bonus per
  connected group of >= 4 coins of 25c (a staged four-quarter bar). The rule-tuning sweep re-tunes α/wQ/wHot/wQuad/HotNext
  per config with `tune2` (results/planner_tuned.txt); short-cap Compound rules want much higher α (2-5).

## Enumeration and caps

DFS over simple paths from every start cell with exact pruning: running sum > 100, path length (MaxChain), the bar rule, and "no target is still
reachable with the remaining length × largest coin". On 8-neighbour boards it also memoises (cell set, path end) states
(the continuation depends only on that pair); on 4-neighbour boards the memo saves only ~15% of nodes and is off.
A 6x7 4-neighbour board takes ~40k nodes / ~1.6 ms and yields ~1000 moves — enumerated exactly, never capped.
A 6x7 8-neighbour board has ~75k distinct moves and needs ~2M nodes / ~270 ms, so on 8-neighbour boards the move list is
capped at 60 000 DFS nodes (≈2–3k moves, budget split evenly across start cells, deterministic per board so every bot gets
the same subset for the same board), and the planner's look-ahead enumerations at 15 000 nodes. Fresh-board "has a 100"
checks use an exact early-exit search (50M-node safety cap, never hit).

FourQuarters is pruned exactly: once a path holds a non-25 coin it can never become a valid 100, so its running sum is
capped at 25 (or 50 with the half-dollar). Shorter caps shrink the move space (mid weights, fresh board: cap 4 ~54 moves,
5 ~70, 6 ~112, 8 ~620, 10 ~1000).

**Unlimited chains** (`MaxChain = 0`, effective cap = cell count):
- `AnyMove` / `AnyDollar` stay exact. They search paths of <= 10 coins first, then run an exhaustive memoised search over
  all lengths (4M-node safety cap; if it is hit without a move, the board is treated as dead and reshuffled, so it stays
  deterministic).
- Under FourQuarters, `Enumerate` is exhaustive and memoised. It is cheap because non-quarter paths stop at 25c: 0.4 ms
  per board at mid weights, 22 ms at penny-heavy (where a fresh board has ~35k moves).
- Under AnySum the exhaustive list is ~30-40k moves and often exceeds 5M nodes, so `Enumerate` is **exact for paths of
  <= `ExactLen` (10) coins** plus a sampler for longer ones. The sampler runs `WalksPerCell` (24) uniformly random
  self-avoiding walks per start cell and records every valid target hit beyond 10 coins.
  - Walks are seeded by a hash of the board, so a board always gives the same list, whichever bot asks.
  - If the list would be empty, an exhaustive fallback runs.
  - It recovers only ~0.3% of the distinct long moves (`bench2`). Those rows are degenerate anyway (a bar on 100% of
    fresh boards); see results/tuning.md.
