# CoinChain rule tuning: MaxChain x BarRule x StreakPayout x weights

All numbers come from `dotnet build/Sim.dll sweep` (stage 1 and stage 2) and `tune2`. Raw rows, one per config and bot, are in
`results/tuning.csv`. The full generated tables are at the end of this file.

## Setup

- Board 6x7, orthogonal adjacency, merged coin on the last path cell. Fixed games of 40 moves, **200 games per bot per config**.
  Every bot plays the same 200 seeds, so gaps are paired per-seed differences (mean difference / baseline mean, ± 95% CI).
- Bots: **Planner** (depth-2 beam look-ahead, beam 8, refills unknown, so it never sees real refills; the runner asserts the
  game RNG is untouched after every decision), **Greedy** (max cents this move, then biggest coin), **GreedyBig** (biggest
  chain total), **Random** (uniform over distinct moves). A fifth bot, **GreedyHot**, was added as an honesty check for variant C.
  It is Greedy, but among equal immediate payoffs it prefers moves that use the hot coin, like a human who knows the streak
  rule. In variant A it is the same policy as Greedy.
- Stage 1 (mid weights 35/30/25/10): MaxChain {4,5,6,8,10,unl} x BarRule {any, 4Q} x {A, C-lin, C-tri, C-dbl} = 48 configs.
  Stage 2: 8 configs (the chain-6 rows, C-tri 6 4Q, C-tri 8 4Q, and A/C-tri at unl 4Q) at small-heavy 45/30/20/5 and
  penny-heavy 55/30/12/3 = 16 configs.
- Wall time: sweep stage 1 101 s, stage 2 26 s, planner tuning about 10 min (`tune2`, 49 config tunes in the final pass plus superseded earlier passes; an earlier
  tuning pass over the AnySum cap 8/10 rows was aborted after about 10 min because those rows are degenerate).

### Target checks (column "targets")

| target | check used |
|---|---|
| skill gap | Planner vs Greedy paired gap >= +30% |
| bar not trivially available | fresh board has a valid bar in one move < 35% (exact search) |
| few dead boards | (ordinary dead + composition-dead) per 1000 moves < 5, for the **worse of Planner and Greedy** (Random is shown but not used) |
| pacing | Planner banks one bar every 3-6 moves (moves / bars) |
| C only: streaks | >= 20% of the Planner's bars at streak >= 3 **and** <= 10% of Greedy's |

The dead-board counts are rare events: 8,000 moves per bot means one event = 0.125 per 1000, so a rate of 4-5 per 1000 is
about ±30% (Poisson). Rows near 5 per 1000 are marginal either way.

## New rule switches (Core)

- `MaxChain` (renamed from `MaxPath`): 4/5/6/8/10, or `0` = unlimited.
- `BarRule`: `AnySum`, or `FourQuarters`, where a 100 is valid only as four 25s and any other path summing to 100 is invalid.
- `StreakPayout`: Linear 1,2,3,4 / Triangular 1,3,6,10 / Doubling 1,2,4,8 (x100 per bar at streak 1..4). The longest
  possible streak is 4 (5 -> 10 -> 25 -> 100), because a hot coin can only grow.
- `WeightSet.PennyHeavy` 55/30/12/3.
- **Composition-dead boards.** After a move with no valid move, the engine runs an exact multiset test
  (`Rules.CompositionAllowsMove`): is there a sub-multiset of 2..MaxChain coins that totals a target, with a bar only as four
  25s under FourQuarters? Any sequence of coins can lie along the board's snake path, so this decides whether a reshuffle can
  ever help.
  - If yes, the board is **ordinary dead**: counted in `DeadBoards` and reshuffled (Fisher-Yates, seeded), as before.
  - If no, it is **composition-dead**: counted in `CompositionDeads`, and every cell is redrawn from the weights from the
    game's RNG stream (hot coin cleared, counted in `Redraws`).

  Both are deterministic. The old "200 failed shuffles, then redraw" rule remains only as a safety net. Initial boards are
  handled the same way (`InitialCompositionDeads`).

## Headline results (mid weights unless noted; cents/move ± 95% CI)

| rule set | Planner | Greedy | P vs G | fresh bar | dead+comp /1000 P / G / R | moves/bar P / G | streak>=3 share P / G | targets |
|---|---|---|---|---|---|---|---|---|
| **C-tri, chain 6, AnySum** | 144.3 ± 2.4 | 58.4 ± 1.4 | **+147% ± 4** | 29.0% | 3.1 / 2.6 / 6.4 | 3.6 / 4.0 | 77% / 2% | **5/5** |
| C-lin, chain 6, AnySum | 73.8 ± 1.3 | 41.5 ± 0.8 | +78% ± 3 | 29.0% | 3.6 / 2.6 / 6.4 | 3.5 / 4.0 | 63% / 2% | **5/5** |
| C-dbl, chain 6, AnySum | 92.6 ± 1.7 | 42.1 ± 0.9 | +120% ± 4 | 29.0% | 4.8 / 2.6 / 6.4 | 4.0 / 4.0 | 85% / 2% | **5/5** |
| C-tri, chain 6, AnySum, small-heavy | 110.0 ± 2.2 | 44.0 ± 1.3 | +150% ± 5 | 3.0% | 1.6 / 3.8 / 6.8 | 5.1 / 5.7 | 88% / 5% | **5/5** |
| C-lin, chain 6, AnySum, small-heavy | 55.3 ± 1.0 | 30.3 ± 0.8 | +83% ± 3 | 3.0% | 3.0 / 3.8 / 6.8 | 5.2 / 5.7 | 88% / 5% | **5/5** |
| C-tri, chain 6, AnySum, penny-heavy | 87.1 ± 2.0 | 32.3 ± 1.3 | +170% ± 6 | 0.5% | 0.2 / 2.1 / 2.1 | 6.8 / 7.8 | 97% / 5% | 4/5 (pace) |
| C-tri, chain 8, 4Q | 88.1 ± 0.9 | 63.8 ± 1.2 | +38% ± 2 | 1.0% | 0.0 / 2.2 / 5.5 | 3.4 / 4.1 | 0% / 0% | 4/5 (streak) |
| C-tri, chain unl, 4Q | 87.6 ± 1.0 | 62.8 ± 1.3 | +40% ± 2 | 1.0% | 0.5 / 5.1 / 9.4 | 3.4 / 4.1 | 0% / 0% | 3/5 (streak, dead 5.1) |
| C-tri, chain unl, 4Q, small-heavy | 74.7 ± 0.8 | 54.1 ± 1.0 | +38% ± 2 | 0.0% | 0.0 / 1.6 / 4.0 | 4.0 / 4.9 | 0% / 0% | 4/5 (streak) |
| C-tri, chain 6, 4Q | 94.0 ± 2.0 | 42.8 ± 1.6 | +120% ± 6 | 1.0% | 7.1 / 28.0 / 35.0 | 5.1 / 5.6 | 66% / 9% | 4/5 (dead) |
| A, chain 6, AnySum | 28.1 ± 0.4 | 25.4 ± 0.5 | +11% ± 1 | 29.0% | 3.2 / 3.0 / 6.4 | 3.6 / 3.9 | - | 3/4 (gap) |
| A, chain unl, 4Q | 28.4 ± 0.3 | 24.6 ± 0.4 | +15% ± 1 | 1.0% | 0.6 / 4.4 / 9.4 | 3.5 / 4.1 | - | 3/4 (gap) |
| A, chain 5 (any = 4Q) | 20.5 ± 0.4 | 15.4 ± 0.4 | +33% ± 2 | 1.0% | 3.9 / 31.4 / 39.4 | 4.9 / 6.5 | - | 3/4 (dead) |
| A / C-tri, chain 10, AnySum (old baseline family) | 65.6 / 147.6 | 59.9 / 117.1 | +9% / +26% | 89.0% | 0 | 1.5 / 1.9 (Planner, A / C) | 0% | 1/4, 1/5 |
| C-tri, chain unl, AnySum | 128.5 ± 0.9 | 100.0 ± 0.0 | +28% | 100% | 0 | 1.4 / 1.0 | 0% | 1/5 |

How MaxChain plays out (mid, AnySum, fresh-board bar availability / valid moves per fresh board): cap 4 1% / 54,
cap 5 1% / 70, cap 6 **29%** / 112, cap 8 66% / 620, cap 10 89% / 1003, unlimited 100% / ~1200 (+ sampled long moves).
With cap <= 5, AnySum and FourQuarters are the same game, because the only 100 that fits in 5 coins is four 25s.

## What the data says

1. **Chain cap 6 + AnySum is the sweet spot, and it makes Compound worth building.** A bar is available on 29% of fresh
   boards (mid) or 3% (small-heavy), against 89% at the old cap of 10. Because a bar is not always one move away, the
   moves that set up a bar can also carry the streak. Even the *linear* payout then rewards streaks: the Planner earns 73.8
   vs Greedy's 41.5, and 63% of its bars come at streak 3. The original diagnosis, "linear N bars over N moves equals a plain
   bar every move", only held because a plain bar *was* available every move at cap 10.
2. **Payout schedule.** All three pass at chain 6. Triangular gives the biggest skill gap (+147%) and the largest reward
   for streak 3 (x6). Linear gives the most moderate gap (+78%). Doubling falls in between. No bot banks at streak 4 with chain 6
   (x4+ share 0%); streak 4 appears only at chain 5 (C-tri 9% of Planner bars).
3. **"Unlimited chains + FourQuarters" partly works.** In C it meets the gap (+32% lin, +40% tri), fresh-bar (1%) and pacing
   (3.4 moves/bar) targets. Dead boards sit at 5.1/1000 for Greedy at mid weights (marginal) and 0.5-1.6 at small-heavy and
   penny-heavy. Its weaknesses:
   - It **fails the streak target**: 100% of Planner bars are streak-2, because "make a 25 next to three 25s, then bar" is one
     fixed loop.
   - In **variant A the gap is only +15%** under every 4Q cap and weight.
   - Unlimited chains add **nothing measurable over cap 8/10** under 4Q: rows for 8, 10 and unlimited agree within the CIs
     (88.1 / 88.3 / 87.6), because a non-quarter path is capped at 25c anyway, so the extra length only lets long penny strings
     clear junk.
   - With 4Q, linear and doubling are the same game (the payouts differ only from streak 3).
4. **Variant A never reaches a +30% skill gap** at an acceptable dead rate. The best is chain 5 (+33%), but Greedy then hits
   31 dead boards per 1000 moves. A needs some other source of planning depth.
5. **Short caps clog.** Cap 4 is broken: 330-370 dead boards per 1000 moves, 23 of them composition-dead, because four pennies
   cannot make 5, so pennies become permanent junk. Caps 5 and 6+4Q sit at 26-31/1000 for Greedy, because quarters and pennies
   pile up. Composition-dead boards occurred **only at cap 4** (about 23/1000). There were none on any initial board and none
   at caps >= 5 in any weight set tested.
6. **Weights.** Small-heavy keeps the chain-6 AnySum family at 5/5 and slows pacing to about 5 moves/bar. Penny-heavy slows it
   to 6.8 moves/bar, which misses the pace target. Under 4Q, penny/small-heavy *lower* dead rates (fewer quarters to clog)
   and widen the gap at cap 8 (+47% penny), but still give no streak-3 play.

## Degenerate or dominant strategies seen

- **AnySum, cap >= 8 or unlimited**: a bar is almost always available, and Greedy banks one every 1.0-2.1 moves. With
  unlimited AnySum, Greedy banks every single move, and Planner = Greedy = 100.0 in A, C-lin and C-dbl. Only C-tri gives a gap
  (+28%), from building streak 2.
- **C + 4Q, cap >= 8**: a fixed "fresh quarter completes the quad" loop (streak-2 bar every ~3.4 moves). The multiplier
  becomes a flat x2 or x3 bonus and the payout schedule hardly matters.
- **C + chain 6**: the Planner settles into a 3-move script (build a coin, grow it to a 25 with the hot coin, bar). That is
  77-97% of its bars at streak 3 and none at streak 4. It is skilful but repetitive, and worth checking in play-tests.
- **GreedyHot vs Greedy**: knowing the streak rule alone barely helps (chain 6 mid: 59.3 vs 58.4). The Planner beats
  GreedyHot by +77% (lin) to +143% (tri), so the C gap comes from planning, not from rule knowledge.

## Planner tuning (honest gap in both directions)

The leaf heuristic was re-tuned per config with `tune2` on held-out seeds (offset 1,000,000; 48 games per setting).
The grid was alpha {0.5,0.75,1,2,3,5} x wQ {3,10} x wQuad {0,30}, plus, for C, wHot {1,2,4} x hot term {current
multiplier, next multiplier}. That is 192 settings for C configs and 24 for A. Two terms are new:
- `wQuad`: a bonus per connected group of 4 or more 25s, i.e. a staged four-quarter bar.
- `HotNext`: values the hot coin at the multiplier the *next* bar would earn.

Chosen weights are in `results/planner_tuned.txt` and recorded per row in the CSV `planner` column. Findings:
- **Short caps in C were badly under-tuned by the old weights**: +15% to +35% Planner cents/move, e.g. C-tri chain 6 mid
  111 -> 144, C-tri chain 6 small 82 -> 111. All tuned rows prefer much higher alpha (2-5 vs 0.75), i.e. keep value on the
  board for the streak. Alpha 5 (the grid edge) won for C-tri chain 6 penny, so that row may still be under-tuned, which would
  understate its gap.
- **Caps >= 8 and all A rows**: tuning changed the Planner by <= 2% (A: <= 5%). Depth 3 (beam 8x4 or 24x6) and forcing
  streak-friendly weights did not beat depth 2 on C-tri chain 10 4Q: 86.6 at depth 3 vs 88.2. Streak-3 play was achievable
  (32% of bars) but scored lower (83.4 vs 88.5). So the streak-2 lock under 4Q looks like a real property of the rules for
  this planner family, not a tuning artefact.
- AnySum cap 8/10/unlimited rows use the original weights. An aborted first tuning pass showed <= 1.6% change at cap 8/10,
  and these rows are degenerate anyway.

## Caps, sampling shortcuts and bot weaknesses that could distort the numbers

- **Unlimited chains, AnySum (sampled).** The exhaustive list is about 32-42k moves per board and runs past 5M DFS nodes on
  70-95% of boards (1.7-2.6 s each), so it cannot be used. `Enumerate` is **exact for paths of <= 10 coins** and adds long
  paths from 24 seeded random self-avoiding walks per start cell (seeded by a board hash, so every bot gets the same list for
  the same board). About 16% of listed moves are sampled. On 96 benchmark boards the sampler recovered only **~0.3% of the
  distinct long moves** (`bench2`).
  - Exact regardless of sampling: existence checks (dead board, fresh-board bar), which use the exact search with a memoised
    second phase.
  - Distorted: the Random bot (it sees few long moves) and possibly the Planner (it may miss good long clears).
  - Trust these rows for "bar always available / degenerate" (exact), not for precise skill gaps.
- **Unlimited chains, FourQuarters: exact.** Non-quarter paths cap at 25c, so the memoised exhaustive enumeration is cheap
  (0.4 ms mid, 22 ms penny-heavy; 35k moves on a fresh penny-heavy board). There were no node-cap hits in any game (cap rate 0
  in the CSV), so these rows need no sampling caveat.
- Node budgets: 20M nodes per move list (never hit), 4M per exhaustive long-path existence phase (never hit in these runs).
- **Planner**: depth 2 with a beam of 8, and it treats refills as unusable (pessimistic). It cannot plan the 4-move streak
  (5 -> 10 -> 25 -> bar), which is likely why streak 4 is ~0%. The skill gaps are lower bounds on what an expert could do.
  Weights were tuned per config on 48 held-out games. Picking the best of 192 settings adds selection noise (±2-5%), but the
  reported runs use disjoint seeds, so the reported numbers are unbiased.
- **Greedy** ignores the hot coin unless a bar is available. GreedyHot shows this costs only about 1-5%, so it does not
  inflate the C gaps.
- Dead-board rates are small counts (see the target notes above). The dead target uses max(Planner, Greedy), and Random's
  rate is typically 1.5-2x higher. A real novice could see about 6-7 per 1000 on the chain-6 rule sets.
- 40-move fixed games only. No fuel/return format was run for the new rules.

## Recommendation

1. **C, chain 6, AnySum, Triangular, mid or small-heavy weights.** All targets met: +147% (mid) / +150% (small) over
   Greedy, fresh bar 29% / 3%, dead <= 3.8 per 1000, Planner bar every 3.6 / 5.1 moves, Planner 77% / 88% streak-3 vs Greedy
   2% / 5%. It gives the strongest incentive to build streaks. The risk is that the gap may be *too* steep for casual players.
2. **C, chain 6, AnySum, Linear (small-heavy for slower pacing).** All targets met with the gentlest gap (+78% mid, +83%
   small). It is the simplest payout to explain, and still shows Compound working.
3. **C, chain 8, FourQuarters, Triangular** (small-heavy or penny-heavy for lower dead rates), as the "quarters" alternative:
   +38-47% gap, fresh bar ~0-1%, dead <= 2.2/1000, bar every 3.4-4.4 moves. It misses the streak target, because play is a
   streak-2 loop, so Compound is only a flat bonus there. Unlimited chains add nothing over cap 8.

No variant-A rule set meets the target. The closest is A chain 5 (+33% gap, but Greedy sees 31 dead boards per 1000).

## Full generated tables

Columns: cents/move ± 95% CI per bot; paired gaps; fresh-board bar rate (exact); dead + composition-dead per 1000 moves for Planner / Greedy / Random; composition-dead part (max of Planner, Greedy); moves per bar; valid moves on fresh boards / mean during the Planner's games; targets met (flags name the misses).

### Stage 1 - mid weights (35/30/25/10)

| config | Planner | Greedy | GreedyBig | Random | P vs G | G vs R | fresh bar | dead+comp /1000 P / G / R | of which comp (P/G) | moves/bar P / G | valid moves fresh / play(P) | targets |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| A chain 4 any mid | 21.6 ± 0.4 | 20.2 ± 0.4 | 20.3 ± 0.4 | 18.6 ± 0.4 | +6.8% ± 2.5 | +8.6% | 1.0% | 334.5 / 362.0 / 345.6 | 24.8 | 4.6 / 4.9 | 54 / 11 | 2/4 miss gap+dead |
| C-lin chain 4 any mid | 37.6 ± 0.9 | 31.0 ± 0.9 | 30.7 ± 0.8 | 25.9 ± 0.8 | +21.3% ± 3.6 | +19.7% | 1.0% | 329.0 / 367.6 / 345.6 | 22.9 | 4.7 / 4.9 | 54 / 14 | 2/5 miss gap+dead+streak |
| C-tri chain 4 any mid | 55.0 ± 1.6 | 42.5 ± 1.5 | 42.1 ± 1.4 | 33.7 ± 1.3 | +29.3% ± 5.1 | +26.0% | 1.0% | 328.4 / 367.6 / 345.6 | 22.8 | 4.7 / 4.9 | 54 / 14 | 2/5 miss gap+dead+streak |
| C-dbl chain 4 any mid | 38.9 ± 1.0 | 31.9 ± 1.0 | 31.7 ± 0.9 | 26.5 ± 0.8 | +22.0% ± 4.0 | +20.2% | 1.0% | 329.0 / 367.6 / 345.6 | 22.9 | 4.7 / 4.9 | 54 / 14 | 2/5 miss gap+dead+streak |
| A chain 5 any mid | 20.5 ± 0.4 | 15.4 ± 0.4 | 15.6 ± 0.4 | 13.2 ± 0.4 | +32.8% ± 2.2 | +16.8% | 1.0% | 3.9 / 31.4 / 39.4 | 0.0 | 4.9 / 6.5 | 70 / 32 | 3/4 miss dead |
| C-lin chain 5 any mid | 51.0 ± 0.8 | 27.0 ± 0.8 | 25.5 ± 0.9 | 17.6 ± 0.7 | +88.9% ± 3.9 | +53.7% | 1.0% | 4.4 / 30.8 / 39.4 | 0.0 | 5.0 / 6.4 | 70 / 35 | 3/5 miss dead+streak |
| C-tri chain 5 any mid | 97.4 ± 2.2 | 40.6 ± 1.6 | 37.1 ± 1.7 | 22.7 ± 1.3 | +139.8% ± 6.2 | +78.8% | 1.0% | 8.0 / 30.8 / 39.4 | 0.0 | 5.2 / 6.4 | 70 / 32 | 3/5 miss dead+streak |
| C-dbl chain 5 any mid | 66.5 ± 1.5 | 29.2 ± 1.0 | 27.3 ± 1.1 | 18.4 ± 0.8 | +127.4% ± 5.5 | +58.8% | 1.0% | 6.8 / 30.8 / 39.4 | 0.0 | 5.1 / 6.4 | 70 / 33 | 3/5 miss dead+streak |
| A chain 6 any mid | 28.1 ± 0.4 | 25.4 ± 0.5 | 25.4 ± 0.5 | 20.8 ± 0.5 | +10.6% ± 1.3 | +21.9% | 29.0% | 3.2 / 3.0 / 6.4 | 0.0 | 3.6 / 3.9 | 112 / 60 | 3/4 miss gap |
| C-lin chain 6 any mid | 73.8 ± 1.3 | 41.5 ± 0.8 | 38.7 ± 0.9 | 28.1 ± 0.8 | +77.6% ± 2.9 | +48.0% | 29.0% | 3.6 / 2.6 / 6.4 | 0.0 | 3.5 / 4.0 | 112 / 65 | 5/5 **ALL** |
| C-tri chain 6 any mid | 144.3 ± 2.4 | 58.4 ± 1.4 | 52.4 ± 1.5 | 35.9 ± 1.4 | +147.0% ± 4.1 | +62.8% | 29.0% | 3.1 / 2.6 / 6.4 | 0.0 | 3.6 / 4.0 | 112 / 65 | 5/5 **ALL** |
| C-dbl chain 6 any mid | 92.6 ± 1.7 | 42.1 ± 0.9 | 39.1 ± 0.9 | 28.7 ± 0.9 | +119.8% ± 4.3 | +46.9% | 29.0% | 4.8 / 2.6 / 6.4 | 0.0 | 4.0 / 4.0 | 112 / 62 | 5/5 **ALL** |
| A chain 8 any mid | 51.3 ± 0.5 | 48.1 ± 0.5 | 48.3 ± 0.5 | 35.7 ± 0.6 | +6.8% ± 0.7 | +34.7% | 65.5% | 0.0 / 0.0 / 0.0 | 0.0 | 1.9 / 2.1 | 620 / 951 | 1/4 miss gap+fresh+pace |
| C-lin chain 8 any mid | 98.1 ± 0.4 | 76.4 ± 0.7 | 70.3 ± 0.8 | 44.1 ± 0.9 | +28.4% ± 0.9 | +73.3% | 65.5% | 0.0 / 0.0 / 0.0 | 0.0 | 2.0 / 2.1 | 620 / 675 | 1/5 miss gap+fresh+pace+streak |
| C-tri chain 8 any mid | 147.0 ± 0.6 | 104.9 ± 1.2 | 92.4 ± 1.4 | 52.6 ± 1.4 | +40.1% ± 1.2 | +99.5% | 65.5% | 0.0 / 0.0 / 0.0 | 0.0 | 2.0 / 2.1 | 620 / 675 | 2/5 miss fresh+pace+streak |
| C-dbl chain 8 any mid | 98.1 ± 0.4 | 76.4 ± 0.7 | 70.3 ± 0.8 | 44.2 ± 0.9 | +28.4% ± 0.9 | +72.9% | 65.5% | 0.0 / 0.0 / 0.0 | 0.0 | 2.0 / 2.1 | 620 / 675 | 1/5 miss gap+fresh+pace+streak |
| A chain 10 any mid | 65.6 ± 0.5 | 59.9 ± 0.5 | 59.8 ± 0.5 | 48.4 ± 0.6 | +9.5% ± 0.5 | +23.9% | 89.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.5 / 1.7 | 1003 / 1670 | 1/4 miss gap+fresh+pace |
| C-lin chain 10 any mid | 100.0 ± 0.0 | 88.5 ± 0.6 | 81.6 ± 0.7 | 58.7 ± 0.8 | +13.0% ± 0.6 | +50.8% | 89.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.9 / 1.7 | 1003 / 593 | 1/5 miss gap+fresh+pace+streak |
| C-tri chain 10 any mid | 147.6 ± 0.2 | 117.1 ± 1.0 | 103.4 ± 1.3 | 69.0 ± 1.4 | +26.1% ± 0.9 | +69.7% | 89.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.9 / 1.7 | 1003 / 593 | 1/5 miss gap+fresh+pace+streak |
| C-dbl chain 10 any mid | 100.0 ± 0.0 | 88.5 ± 0.6 | 81.6 ± 0.7 | 58.7 ± 0.8 | +13.0% ± 0.6 | +50.7% | 89.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.9 / 1.7 | 1003 / 593 | 1/5 miss gap+fresh+pace+streak |
| A chain unl any mid | 100.0 ± 0.0 | 100.0 ± 0.0 | 100.0 ± 0.0 | 60.7 ± 0.8 | +0.0% ± 0.0 | +64.8% | 100.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.0 / 1.0 | 1200 / 513 (16% sampled) | 1/4 miss gap+fresh+pace |
| C-lin chain unl any mid | 100.0 ± 0.0 | 100.0 ± 0.0 | 100.0 ± 0.0 | 68.6 ± 0.9 | -0.0% ± 0.0 | +45.8% | 100.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.4 / 1.0 | 1200 / 451 (16% sampled) | 1/5 miss gap+fresh+pace+streak |
| C-tri chain unl any mid | 128.5 ± 0.9 | 100.0 ± 0.0 | 100.0 ± 0.0 | 76.5 ± 1.3 | +28.5% ± 0.9 | +30.7% | 100.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.4 / 1.0 | 1200 / 450 (16% sampled) | 1/5 miss gap+fresh+pace+streak |
| C-dbl chain unl any mid | 100.0 ± 0.0 | 100.0 ± 0.0 | 100.0 ± 0.0 | 68.6 ± 0.9 | -0.0% ± 0.0 | +45.7% | 100.0% | 0.0 / 0.0 / 0.0 | 0.0 | 1.4 / 1.0 | 1200 / 451 (16% sampled) | 1/5 miss gap+fresh+pace+streak |
| A chain 4 4Q mid | 21.6 ± 0.4 | 20.2 ± 0.4 | 20.3 ± 0.4 | 18.6 ± 0.4 | +6.8% ± 2.5 | +8.6% | 1.0% | 334.5 / 362.0 / 345.6 | 24.8 | 4.6 / 4.9 | 54 / 11 | 2/4 miss gap+dead |
| C-lin chain 4 4Q mid | 37.6 ± 0.9 | 31.0 ± 0.9 | 30.7 ± 0.8 | 25.9 ± 0.8 | +21.3% ± 3.6 | +19.7% | 1.0% | 329.0 / 367.6 / 345.6 | 22.9 | 4.7 / 4.9 | 54 / 14 | 2/5 miss gap+dead+streak |
| C-tri chain 4 4Q mid | 55.0 ± 1.6 | 42.5 ± 1.5 | 42.1 ± 1.4 | 33.7 ± 1.3 | +29.3% ± 5.1 | +26.0% | 1.0% | 328.4 / 367.6 / 345.6 | 22.8 | 4.7 / 4.9 | 54 / 14 | 2/5 miss gap+dead+streak |
| C-dbl chain 4 4Q mid | 38.9 ± 1.0 | 31.9 ± 1.0 | 31.7 ± 0.9 | 26.5 ± 0.8 | +22.0% ± 4.0 | +20.2% | 1.0% | 329.0 / 367.6 / 345.6 | 22.9 | 4.7 / 4.9 | 54 / 14 | 2/5 miss gap+dead+streak |
| A chain 5 4Q mid | 20.5 ± 0.4 | 15.4 ± 0.4 | 15.6 ± 0.4 | 13.2 ± 0.4 | +32.8% ± 2.2 | +16.8% | 1.0% | 3.9 / 31.4 / 39.4 | 0.0 | 4.9 / 6.5 | 70 / 32 | 3/4 miss dead |
| C-lin chain 5 4Q mid | 51.0 ± 0.8 | 27.0 ± 0.8 | 25.5 ± 0.9 | 17.6 ± 0.7 | +88.9% ± 3.9 | +53.7% | 1.0% | 4.4 / 30.8 / 39.4 | 0.0 | 5.0 / 6.4 | 70 / 35 | 3/5 miss dead+streak |
| C-tri chain 5 4Q mid | 97.4 ± 2.2 | 40.6 ± 1.6 | 37.1 ± 1.7 | 22.7 ± 1.3 | +139.8% ± 6.2 | +78.8% | 1.0% | 8.0 / 30.8 / 39.4 | 0.0 | 5.2 / 6.4 | 70 / 32 | 3/5 miss dead+streak |
| C-dbl chain 5 4Q mid | 66.5 ± 1.5 | 29.2 ± 1.0 | 27.3 ± 1.1 | 18.4 ± 0.8 | +127.4% ± 5.5 | +58.8% | 1.0% | 6.8 / 30.8 / 39.4 | 0.0 | 5.1 / 6.4 | 70 / 33 | 3/5 miss dead+streak |
| A chain 6 4Q mid | 20.4 ± 0.4 | 17.7 ± 0.3 | 17.6 ± 0.3 | 14.3 ± 0.4 | +15.8% ± 1.9 | +23.2% | 1.0% | 12.1 / 26.5 / 35.0 | 0.0 | 4.9 / 5.7 | 110 / 34 | 2/4 miss gap+dead |
| C-lin chain 6 4Q mid | 51.3 ± 0.8 | 29.5 ± 0.8 | 28.3 ± 0.8 | 18.9 ± 0.7 | +73.9% ± 3.5 | +56.0% | 1.0% | 3.4 / 28.0 / 35.0 | 0.0 | 5.0 / 5.6 | 110 / 61 | 4/5 miss dead |
| C-tri chain 6 4Q mid | 94.0 ± 2.0 | 42.8 ± 1.6 | 40.5 ± 1.5 | 24.1 ± 1.3 | +119.6% ± 5.7 | +77.9% | 1.0% | 7.1 / 28.0 / 35.0 | 0.0 | 5.1 / 5.6 | 110 / 46 | 4/5 miss dead |
| C-dbl chain 6 4Q mid | 64.3 ± 1.2 | 31.1 ± 1.0 | 29.8 ± 0.9 | 19.5 ± 0.8 | +106.8% ± 4.6 | +59.4% | 1.0% | 3.4 / 28.0 / 35.0 | 0.0 | 5.0 / 5.6 | 110 / 61 | 4/5 miss dead |
| A chain 8 4Q mid | 28.4 ± 0.3 | 24.6 ± 0.4 | 24.4 ± 0.3 | 18.7 ± 0.4 | +15.7% ± 1.3 | +31.4% | 1.0% | 0.2 / 2.6 / 5.5 | 0.0 | 3.5 / 4.1 | 602 / 105 | 3/4 miss gap |
| C-lin chain 8 4Q mid | 57.9 ± 0.7 | 44.2 ± 0.7 | 41.3 ± 0.7 | 23.6 ± 0.7 | +31.0% ± 1.6 | +86.8% | 1.0% | 0.4 / 2.2 / 5.5 | 0.0 | 3.5 / 4.1 | 602 / 144 | 4/5 miss streak |
| C-tri chain 8 4Q mid | 88.1 ± 0.9 | 63.8 ± 1.2 | 58.2 ± 1.2 | 28.9 ± 1.1 | +38.1% ± 1.7 | +120.5% | 1.0% | 0.0 / 2.2 / 5.5 | 0.0 | 3.4 / 4.1 | 602 / 174 | 4/5 miss streak |
| C-dbl chain 8 4Q mid | 57.9 ± 0.7 | 44.2 ± 0.7 | 41.3 ± 0.7 | 24.0 ± 0.7 | +30.9% ± 1.6 | +84.4% | 1.0% | 0.4 / 2.2 / 5.5 | 0.0 | 3.5 / 4.1 | 602 / 144 | 4/5 miss streak |
| A chain 10 4Q mid | 28.3 ± 0.4 | 24.6 ± 0.4 | 24.8 ± 0.3 | 18.6 ± 0.4 | +15.3% ± 1.2 | +32.3% | 1.0% | 1.5 / 3.5 / 8.2 | 0.0 | 3.5 / 4.1 | 883 / 94 | 3/4 miss gap |
| C-lin chain 10 4Q mid | 57.9 ± 0.6 | 43.8 ± 0.8 | 41.6 ± 0.7 | 23.2 ± 0.6 | +32.0% ± 1.6 | +88.6% | 1.0% | 1.6 / 3.8 / 8.2 | 0.0 | 3.4 / 4.1 | 883 / 144 | 4/5 miss streak |
| C-tri chain 10 4Q mid | 88.3 ± 1.0 | 63.1 ± 1.3 | 58.5 ± 1.2 | 28.2 ± 1.0 | +40.0% ± 1.8 | +124.1% | 1.0% | 0.4 / 3.8 / 8.2 | 0.0 | 3.4 / 4.1 | 883 / 163 | 4/5 miss streak |
| C-dbl chain 10 4Q mid | 57.9 ± 0.6 | 43.8 ± 0.8 | 41.7 ± 0.7 | 23.5 ± 0.6 | +32.0% ± 1.6 | +86.6% | 1.0% | 1.6 / 3.8 / 8.2 | 0.0 | 3.4 / 4.1 | 883 / 144 | 4/5 miss streak |
| A chain unl 4Q mid | 28.4 ± 0.3 | 24.6 ± 0.4 | 24.6 ± 0.3 | 18.8 ± 0.4 | +15.3% ± 1.1 | +31.2% | 1.0% | 0.6 / 4.4 / 9.4 | 0.0 | 3.5 / 4.1 | 1164 / 94 | 3/4 miss gap |
| C-lin chain unl 4Q mid | 57.5 ± 0.6 | 43.7 ± 0.8 | 41.0 ± 0.8 | 23.7 ± 0.6 | +31.7% ± 1.5 | +84.7% | 1.0% | 2.5 / 5.1 / 9.4 | 0.0 | 3.5 / 4.1 | 1164 / 124 | 3/5 miss dead+streak |
| C-tri chain unl 4Q mid | 87.6 ± 1.0 | 62.8 ± 1.3 | 57.4 ± 1.3 | 28.8 ± 1.1 | +39.6% ± 1.8 | +118.3% | 1.0% | 0.5 / 5.1 / 9.4 | 0.0 | 3.4 / 4.1 | 1164 / 162 | 3/5 miss dead+streak |
| C-dbl chain unl 4Q mid | 57.6 ± 0.6 | 43.7 ± 0.8 | 41.0 ± 0.8 | 23.9 ± 0.7 | +31.8% ± 1.4 | +83.1% | 1.0% | 2.4 / 5.1 / 9.4 | 0.0 | 3.5 / 4.1 | 1164 / 124 | 3/5 miss dead+streak |

Variant C - streak at banking (share of bars at streak 1 / 2 / 3 / 4+) and mean bar multiplier, Planner vs Greedy (GreedyBig, Random in the CSV):

| config | Planner bars/game | Planner x1 / x2 / x3 / x4+ | Planner mean mult | Greedy bars/game | Greedy x1 / x2 / x3 / x4+ | Greedy mean mult | GreedyHot c/move | GreedyHot x3+ | P vs GreedyHot | Random x3+ |
|---|---|---|---|---|---|---|---|---|---|---|
| C-lin chain 4 any mid | 8.6 | 31 / 63 / 6 / 0% | 1.75 | 8.1 | 52 / 44 / 4 / 0% | 1.52 | 31.5 | 6% | +19.2% | 3% |
| C-tri chain 4 any mid | 8.6 | 31 / 63 / 6 / 0% | 2.56 | 8.1 | 52 / 44 / 4 / 0% | 2.09 | 43.9 | 6% | +25.1% | 3% |
| C-dbl chain 4 any mid | 8.6 | 31 / 63 / 6 / 0% | 1.81 | 8.1 | 52 / 44 / 4 / 0% | 1.57 | 32.6 | 6% | +19.2% | 3% |
| C-lin chain 5 any mid | 8.0 | 8 / 29 / 63 / 0% | 2.55 | 6.2 | 40 / 47 / 12 / 0% | 1.74 | 27.3 | 17% | +87.1% | 5% |
| C-tri chain 5 any mid | 7.8 | 6 / 33 / 52 / 8% | 5.02 | 6.2 | 40 / 47 / 12 / 0% | 2.61 | 41.8 | 17% | +133.3% | 5% |
| C-dbl chain 5 any mid | 7.9 | 6 / 30 / 59 / 5% | 3.38 | 6.2 | 40 / 47 / 12 / 0% | 1.88 | 30.2 | 17% | +120.4% | 5% |
| C-lin chain 6 any mid | 11.3 | 1 / 36 / 63 / 0% | 2.62 | 10.1 | 38 / 60 / 2 / 0% | 1.65 | 41.7 | 4% | +77.0% | 3% |
| C-tri chain 6 any mid | 11.0 | 2 / 22 / 77 / 0% | 5.26 | 10.1 | 38 / 60 / 2 / 0% | 2.31 | 59.3 | 4% | +143.3% | 3% |
| C-dbl chain 6 any mid | 10.1 | 5 / 10 / 85 / 0% | 3.66 | 10.1 | 38 / 60 / 2 / 0% | 1.67 | 42.8 | 4% | +116.3% | 3% |
| C-lin chain 8 any mid | 19.7 | 1 / 99 / 0 / 0% | 1.99 | 19.2 | 40 / 60 / 0 / 0% | 1.60 | 76.7 | 0% | +27.9% | 0% |
| C-tri chain 8 any mid | 19.7 | 1 / 99 / 0 / 0% | 2.99 | 19.2 | 40 / 60 / 0 / 0% | 2.19 | 105.4 | 0% | +39.5% | 0% |
| C-dbl chain 8 any mid | 19.7 | 1 / 99 / 0 / 0% | 1.99 | 19.2 | 40 / 60 / 0 / 0% | 1.60 | 76.7 | 0% | +27.9% | 0% |
| C-lin chain 10 any mid | 21.0 | 9 / 91 / 0 / 0% | 1.91 | 23.9 | 52 / 48 / 0 / 0% | 1.48 | 88.3 | 0% | +13.2% | 0% |
| C-tri chain 10 any mid | 20.9 | 9 / 91 / 0 / 0% | 2.82 | 23.9 | 52 / 48 / 0 / 0% | 1.96 | 116.8 | 0% | +26.4% | 0% |
| C-dbl chain 10 any mid | 21.0 | 9 / 91 / 0 / 0% | 1.91 | 23.9 | 52 / 48 / 0 / 0% | 1.48 | 88.3 | 0% | +13.2% | 0% |
| C-lin chain unl any mid | 28.8 | 61 / 39 / 0 / 0% | 1.39 | 40.0 | 100 / 0 / 0 / 0% | 1.00 | 100.0 | 0% | -0.0% | 0% |
| C-tri chain unl any mid | 28.6 | 60 / 40 / 0 / 0% | 1.80 | 40.0 | 100 / 0 / 0 / 0% | 1.00 | 100.0 | 0% | +28.5% | 0% |
| C-dbl chain unl any mid | 28.8 | 61 / 39 / 0 / 0% | 1.39 | 40.0 | 100 / 0 / 0 / 0% | 1.00 | 100.0 | 0% | -0.0% | 0% |
| C-lin chain 4 4Q mid | 8.6 | 31 / 63 / 6 / 0% | 1.75 | 8.1 | 52 / 44 / 4 / 0% | 1.52 | 31.5 | 6% | +19.2% | 3% |
| C-tri chain 4 4Q mid | 8.6 | 31 / 63 / 6 / 0% | 2.56 | 8.1 | 52 / 44 / 4 / 0% | 2.09 | 43.9 | 6% | +25.1% | 3% |
| C-dbl chain 4 4Q mid | 8.6 | 31 / 63 / 6 / 0% | 1.81 | 8.1 | 52 / 44 / 4 / 0% | 1.57 | 32.6 | 6% | +19.2% | 3% |
| C-lin chain 5 4Q mid | 8.0 | 8 / 29 / 63 / 0% | 2.55 | 6.2 | 40 / 47 / 12 / 0% | 1.74 | 27.3 | 17% | +87.1% | 5% |
| C-tri chain 5 4Q mid | 7.8 | 6 / 33 / 52 / 8% | 5.02 | 6.2 | 40 / 47 / 12 / 0% | 2.61 | 41.8 | 17% | +133.3% | 5% |
| C-dbl chain 5 4Q mid | 7.9 | 6 / 30 / 59 / 5% | 3.38 | 6.2 | 40 / 47 / 12 / 0% | 1.88 | 30.2 | 17% | +120.4% | 5% |
| C-lin chain 6 4Q mid | 8.1 | 8 / 29 / 62 / 0% | 2.55 | 7.1 | 43 / 48 / 9 / 0% | 1.66 | 31.0 | 16% | +65.7% | 4% |
| C-tri chain 6 4Q mid | 7.8 | 10 / 24 / 66 / 0% | 4.81 | 7.1 | 43 / 48 / 9 / 0% | 2.41 | 46.9 | 16% | +100.5% | 4% |
| C-dbl chain 6 4Q mid | 8.1 | 8 / 29 / 62 / 0% | 3.19 | 7.1 | 43 / 48 / 9 / 0% | 1.75 | 33.8 | 16% | +90.4% | 4% |
| C-lin chain 8 4Q mid | 11.6 | 0 / 100 / 0 / 0% | 2.00 | 9.8 | 21 / 79 / 0 / 0% | 1.80 | 43.5 | 0% | +33.0% | 2% |
| C-tri chain 8 4Q mid | 11.8 | 0 / 100 / 0 / 0% | 3.00 | 9.8 | 21 / 79 / 0 / 0% | 2.59 | 62.4 | 0% | +41.4% | 2% |
| C-dbl chain 8 4Q mid | 11.6 | 0 / 100 / 0 / 0% | 2.00 | 9.8 | 21 / 79 / 0 / 0% | 1.80 | 43.6 | 0% | +32.9% | 2% |
| C-lin chain 10 4Q mid | 11.6 | 1 / 99 / 0 / 0% | 1.99 | 9.8 | 22 / 78 / 0 / 0% | 1.79 | 44.4 | 1% | +30.2% | 1% |
| C-tri chain 10 4Q mid | 11.8 | 0 / 100 / 0 / 0% | 3.00 | 9.8 | 22 / 78 / 0 / 0% | 2.57 | 64.2 | 1% | +37.5% | 1% |
| C-dbl chain 10 4Q mid | 11.6 | 1 / 99 / 0 / 0% | 1.99 | 9.8 | 22 / 78 / 0 / 0% | 1.79 | 44.6 | 1% | +29.7% | 1% |
| C-lin chain unl 4Q mid | 11.5 | 0 / 100 / 0 / 0% | 2.00 | 9.9 | 23 / 77 / 0 / 0% | 1.77 | 44.0 | 0% | +30.9% | 1% |
| C-tri chain unl 4Q mid | 11.7 | 0 / 100 / 0 / 0% | 2.99 | 9.9 | 23 / 77 / 0 / 0% | 2.55 | 63.4 | 0% | +38.3% | 1% |
| C-dbl chain unl 4Q mid | 11.5 | 0 / 100 / 0 / 0% | 2.00 | 9.9 | 23 / 77 / 0 / 0% | 1.77 | 44.1 | 0% | +30.7% | 1% |

### Stage 2 - small-heavy (45/30/20/5) and penny-heavy (55/30/12/3)

| config | Planner | Greedy | GreedyBig | Random | P vs G | G vs R | fresh bar | dead+comp /1000 P / G / R | of which comp (P/G) | moves/bar P / G | valid moves fresh / play(P) | targets |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| A chain 6 any small | 19.9 ± 0.3 | 17.2 ± 0.4 | 17.5 ± 0.4 | 14.0 ± 0.3 | +16.0% ± 1.7 | +23.0% | 3.0% | 0.2 / 3.5 / 6.8 | 0.0 | 5.0 / 5.8 | 219 / 108 | 3/4 miss gap |
| C-lin chain 6 any small | 55.3 ± 1.0 | 30.3 ± 0.8 | 28.3 ± 0.8 | 18.7 ± 0.6 | +82.8% ± 3.3 | +62.0% | 3.0% | 3.0 / 3.8 / 6.8 | 0.0 | 5.2 / 5.7 | 219 / 84 | 5/5 **ALL** |
| C-tri chain 6 any small | 110.0 ± 2.2 | 44.0 ± 1.3 | 39.7 ± 1.4 | 23.8 ± 1.1 | +149.7% ± 4.9 | +85.2% | 3.0% | 1.6 / 3.8 / 6.8 | 0.0 | 5.1 / 5.7 | 219 / 86 | 5/5 **ALL** |
| C-dbl chain 6 any small | 73.1 ± 1.6 | 31.2 ± 0.8 | 28.9 ± 0.9 | 19.1 ± 0.7 | +134.5% ± 5.0 | +63.4% | 3.0% | 4.0 / 3.8 / 6.8 | 0.0 | 5.2 / 5.7 | 219 / 86 | 5/5 **ALL** |
| C-tri chain 6 4Q small | 78.2 ± 2.1 | 32.7 ± 1.4 | 31.6 ± 1.6 | 15.1 ± 0.9 | +139.1% ± 7.2 | +116.6% | 0.0% | 5.4 / 25.4 / 25.9 | 0.0 | 6.8 / 8.2 | 219 / 96 | 2/5 miss dead+pace+streak |
| A chain unl 4Q small | 23.8 ± 0.3 | 20.4 ± 0.3 | 20.7 ± 0.3 | 14.7 ± 0.3 | +16.5% ± 1.3 | +38.7% | 0.0% | 0.1 / 1.6 / 4.0 | 0.0 | 4.2 / 4.9 | 5779 / 256 | 3/4 miss gap |
| C-tri chain 8 4Q small | 74.8 ± 0.7 | 53.5 ± 1.1 | 49.0 ± 1.2 | 20.3 ± 0.9 | +39.8% ± 2.0 | +163.1% | 0.0% | 0.0 / 1.2 / 2.6 | 0.0 | 4.0 / 5.0 | 1557 / 374 | 4/5 miss streak |
| C-tri chain unl 4Q small | 74.7 ± 0.8 | 54.1 ± 1.0 | 51.5 ± 1.2 | 21.6 ± 0.9 | +38.1% ± 2.0 | +150.7% | 0.0% | 0.0 / 1.6 / 4.0 | 0.0 | 4.0 / 4.9 | 5779 / 361 | 4/5 miss streak |
| A chain 6 any penny | 15.1 ± 0.3 | 12.7 ± 0.3 | 12.8 ± 0.3 | 9.9 ± 0.3 | +19.1% ± 2.4 | +28.5% | 0.5% | 0.2 / 2.0 / 2.1 | 0.0 | 6.6 / 7.9 | 491 / 184 | 2/4 miss gap+pace |
| C-lin chain 6 any penny | 43.5 ± 0.9 | 22.2 ± 0.7 | 21.3 ± 0.7 | 13.2 ± 0.6 | +96.1% ± 4.1 | +67.4% | 0.5% | 0.1 / 2.1 / 2.1 | 0.0 | 6.8 / 7.8 | 491 / 187 | 4/5 miss pace |
| C-tri chain 6 any penny | 87.1 ± 2.0 | 32.3 ± 1.3 | 30.4 ± 1.3 | 16.9 ± 1.0 | +169.8% ± 6.0 | +90.8% | 0.5% | 0.2 / 2.1 / 2.1 | 0.0 | 6.8 / 7.8 | 491 / 161 | 4/5 miss pace |
| C-dbl chain 6 any penny | 57.2 ± 1.3 | 22.9 ± 0.8 | 21.9 ± 0.8 | 13.6 ± 0.6 | +150.1% ± 5.6 | +68.8% | 0.5% | 0.6 / 2.1 / 2.1 | 0.0 | 6.8 / 7.8 | 491 / 166 | 4/5 miss pace |
| C-tri chain 6 4Q penny | 65.1 ± 1.8 | 25.2 ± 1.5 | 25.1 ± 1.5 | 8.7 ± 0.7 | +158.5% ± 8.4 | +190.9% | 0.0% | 1.5 / 15.6 / 16.8 | 0.0 | 8.5 / 11.0 | 491 / 225 | 2/5 miss dead+pace+streak |
| A chain unl 4Q penny | 22.0 ± 0.3 | 19.1 ± 0.3 | 19.0 ± 0.3 | 12.3 ± 0.3 | +15.4% ± 1.5 | +55.0% | 0.0% | 0.0 / 0.6 / 1.2 | 0.0 | 4.5 / 5.2 | 35520 / 1187 | 3/4 miss gap |
| C-tri chain 8 4Q penny | 71.4 ± 0.9 | 48.6 ± 1.2 | 45.6 ± 1.3 | 14.9 ± 0.8 | +47.1% ± 2.7 | +225.1% | 0.0% | 0.0 / 0.1 / 0.6 | 0.0 | 4.4 / 5.6 | 2619 / 1186 | 4/5 miss streak |
| C-tri chain unl 4Q penny | 69.3 ± 0.7 | 49.6 ± 1.0 | 47.6 ± 1.1 | 17.3 ± 0.8 | +39.5% ± 2.0 | +186.8% | 0.0% | 0.0 / 0.5 / 1.2 | 0.0 | 4.3 / 5.2 | 35520 / 1365 | 4/5 miss streak |

Variant C - streak at banking (share of bars at streak 1 / 2 / 3 / 4+) and mean bar multiplier, Planner vs Greedy (GreedyBig, Random in the CSV):

| config | Planner bars/game | Planner x1 / x2 / x3 / x4+ | Planner mean mult | Greedy bars/game | Greedy x1 / x2 / x3 / x4+ | Greedy mean mult | GreedyHot c/move | GreedyHot x3+ | P vs GreedyHot | Random x3+ |
|---|---|---|---|---|---|---|---|---|---|---|
| C-lin chain 6 any small | 7.7 | 2 / 10 / 88 / 0% | 2.87 | 7.0 | 31 / 64 / 5 / 0% | 1.74 | 31.1 | 9% | +77.9% | 3% |
| C-tri chain 6 any small | 7.8 | 1 / 11 / 88 / 0% | 5.63 | 7.0 | 31 / 64 / 5 / 0% | 2.53 | 46.4 | 9% | +137.1% | 3% |
| C-dbl chain 6 any small | 7.6 | 3 / 5 / 92 / 0% | 3.83 | 7.0 | 31 / 64 / 5 / 0% | 1.79 | 32.6 | 9% | +124.0% | 3% |
| C-tri chain 6 4Q small | 5.9 | 8 / 12 / 79 / 1% | 5.31 | 4.9 | 41 / 42 / 16 / 0% | 2.67 | 35.9 | 24% | +117.8% | 4% |
| C-tri chain 8 4Q small | 10.0 | 0 / 100 / 0 / 0% | 3.00 | 8.1 | 19 / 81 / 1 / 0% | 2.65 | 54.0 | 0% | +38.3% | 1% |
| C-tri chain unl 4Q small | 10.0 | 0 / 100 / 0 / 0% | 3.00 | 8.2 | 18 / 82 / 0 / 0% | 2.64 | 53.0 | 0% | +40.9% | 1% |
| C-lin chain 6 any penny | 5.9 | 1 / 3 / 96 / 0% | 2.95 | 5.1 | 32 / 63 / 5 / 0% | 1.74 | 23.5 | 8% | +85.2% | 3% |
| C-tri chain 6 any penny | 5.9 | 1 / 2 / 97 / 0% | 5.92 | 5.1 | 32 / 63 / 5 / 0% | 2.53 | 35.2 | 8% | +147.1% | 3% |
| C-dbl chain 6 any penny | 5.8 | 1 / 3 / 96 / 0% | 3.91 | 5.1 | 32 / 63 / 5 / 0% | 1.79 | 24.6 | 8% | +132.3% | 3% |
| C-tri chain 6 4Q penny | 4.7 | 7 / 6 / 86 / 2% | 5.55 | 3.6 | 42 / 37 / 20 / 0% | 2.78 | 28.5 | 32% | +128.9% | 3% |
| C-tri chain 8 4Q penny | 9.1 | 0 / 95 / 5 / 0% | 3.14 | 7.1 | 21 / 74 / 5 / 0% | 2.72 | 49.8 | 6% | +43.4% | 2% |
| C-tri chain unl 4Q penny | 9.2 | 0 / 100 / 0 / 0% | 3.00 | 7.7 | 21 / 79 / 0 / 0% | 2.59 | 50.3 | 0% | +37.7% | 1% |

### Enumeration benchmark used for the unlimited-chain trust statement (`bench2 --games 48 --only unl`, fresh + after 15 random moves)

```
weights      bar   chain | ms/enum  moves   long(sampled)  | fresh$ | exhaustive (5M-node budget, memo): ms, moves, long moves, capHit, long coverage, all coverage
Mid          any     unl |    3.84    945      171      | 100.0% | 1752 ms, 32723, 32165, 69/96, 0.3%, 2.0%
Mid          4Q      unl |    0.27    412        1      |   2.1% | 0.4 ms, 460, 49, 0/96, 3.0%, 89.7%   <- sweep uses the exhaustive list for 4Q
SmallHeavy   any     unl |    2.72   1831      186      | 100.0% | 2405 ms, 36522, 36105, 80/96, 0.4%, 1.5%
SmallHeavy   4Q      unl |    0.53   1248       11      |   0.0% | 2.2 ms, 2735, 1499, 0/96, 0.7%, 45.6%
PennyHeavy   any     unl |    3.34   3465      183      | 100.0% | 2583 ms, 41637, 41128, 91/96, 0.4%, 1.6%
PennyHeavy   4Q      unl |    1.23   2661       53      |   0.0% | 21.8 ms, 17845, 15237, 0/96, 0.3%, 14.9%
```

Reproduce: `./build.sh && dotnet build/Sim.dll tune2 --games 48 --configs <list> --tuned results/planner_tuned.txt`, then `dotnet build/Sim.dll sweep --tag stage1 --tuned results/planner_tuned.txt` and `dotnet build/Sim.dll sweep --tag stage2 --configs A:6:any,C-lin:6:any,C-tri:6:any,C-dbl:6:any,C-tri:6:4Q,A:unl:4Q,C-tri:8:4Q,C-tri:unl:4Q --weights small,penny --tuned results/planner_tuned.txt`. Stdout logs: `results/sweep_stage1_stdout.txt`, `results/sweep_stage2_stdout.txt`.
