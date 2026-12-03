---
name: game-ui-craft
description: Craft rules for this project's game UI and art (coin-chaining puzzle, bank-vault theme, "Bright and chunky" direction). Load before drawing, exporting, building or reviewing any screen, sprite, animation, sound or player-facing text, so the result reads as made by a senior game UI artist and not as generated or template work.
---

# Game UI craft

The owner's standing brief: it must look like a proper, shippable casual game, "refined and not AI", and it is
judged against top-charting apps (Royal Match, Candy Crush, Match Factory, Block Blast, Coin Sort, Two Dots).
The approved base is `design/frames/bright-v3.html` and `bright-v4-screens.html`. Reference screenshots of the
benchmark apps are in the session scratchpad `teardown/` folder when available; look at them, do not work from memory.

Use this as a checklist. A screen is not done until every rule has been checked against a rendered screenshot.
`design/critique-round*.md` holds the latest independent critique; its open items outrank the general rules below.

## How to work

1. Plan before drawing: name the palette tokens, the type roles, the one hero element, and the layout idea.
   Ask what you would draw for any similar game; whatever matches that default needs a reason to stay.
2. Render, look at the image, and critique it as a demanding art director. At least three look-and-fix rounds.
3. Put the frame beside a benchmark screenshot of the same kind of screen and name where ours is weaker.
4. Before finishing, find the single most generic element on the screen and redraw it.
5. Remove one thing. Every effect, label and ornament needs a job.

## Palette and light

1. One light direction (top-left) for every highlight, bevel, gloss and shadow on a screen.
2. Shading shifts hue as well as value: warm light side, cool shadow side. Never shade by adding black.
3. Outline and side-wall colours are a darkened version of the fill's own hue, never pure black or neutral grey.
4. The screen must not be one hue. Blue is the world; place warm accents (copper, gold, orange, cream)
   deliberately so each screen has temperature contrast.
5. Gold means reward or primary action: bars, the Play button, earned stars. Do not spend it on selection or chrome.
6. No decorative gradient washes, no purple-to-blue gradients, no glow without a light source.

## Shape, material and construction

7. One construction recipe per component tier, used everywhere: primary button, secondary card, round control,
   read-out plaque, sheet. Tiers must look visibly different in weight from each other.
8. Corner radius varies by role (pill, chunky panel, small chip). Do not put one radius on everything.
9. Raised things have a visible side or lip and a grounded shadow in the hue of what is beneath them.
10. Coins are metals first (copper 1, nickel 5, silver 10, gold 25) and must stay distinct by value in greyscale,
    by rim shape, by size step and by numeral treatment. The numeral is the loudest thing on a coin.
11. Do not nest a panel in a panel in a panel.

## Hierarchy and layout

12. One hero per screen, clearly larger than everything else. In play it is the board.
13. The board is at least 94% of screen width; coins about 14% of width; touch targets at least 44 pt.
14. Primary action sits in thumb reach in the lower third. Nothing important in the top corners except read-outs.
15. At least one deliberate asymmetry or overlap per screen (a plaque offset, an object breaking a panel edge).
    Perfect symmetry everywhere reads as template.
16. No dead zones: unused space is either given to the hero or closed up.
17. Lay out on the 4/8 spacing scale, to shared edges; optically centre numerals and icons by eye, per glyph.

## Type and lettering

18. Display lettering (logo, level numbers, win titles, big button labels) is drawn or customised, not a stock
    font with a stroke. UI text uses Nunito on a set scale of at most three sizes per screen.
19. Counters use fixed-width digits so numbers do not jitter.
20. Labels are short and in sentence case unless they are tiny tracked captions on a read-out; do not put an
    all-caps label above everything.

## Ornament, icons and illustration

21. Every ornament belongs to the vault world: rivets, seams, dials, deposit boxes, bolts, brass, ledgers.
    No sunbursts, clouds, sparkles, generic confetti stars or flames.
22. One icon family: same grid, stroke weight, corner softness and light direction. Draw icons; no emoji.
23. Not every icon needs a rounded-square tile behind it.
24. Illustrations need depth cues (overlap, perspective, cast shadow, atmospheric falloff) and one focal point.

## Motion and sound

25. Motion answers a player action or a state change. No idle fade-and-slide entrances on every element.
26. One easing set: overshoot for pops, ease-out for settling, ease-in only for anticipation. Same event, same
    timing, everywhere. Snap to the rest value at the end of every effect.
27. Feedback is tiered: small (coin added to chain), medium (merge), large (bar on a streak of 3 or more,
    new best, level won). Reserve shake and bursts for the large tier. Keep input unblocked.
28. Each reward plays once. Respect the Reduce motion setting; keep flashes under three per second.
29. Sounds have two or more pitch or timing variants so repeats do not sound identical.

## Copy

30. Button labels are verbs of three words or fewer, and the same action has the same name on every screen.
31. Plain and specific: say what happens. No exclamation-mark hype, no forced groups of three, no emoji.
32. Failure text gives direction, not mood: what was missing and what to do next. Never pressure to pay or watch.
33. Numbers on screen must be consistent with each other and with the rules (stars, totals, costs, bests).

## Owner decisions (do not revisit)

- No chain-link graphics connecting coins on the board. The owner rejected them outright (2026-11-30).
  Show a chain in progress with lifted, ringed coins and at most a clean, quiet path line; the selection
  must read from the coins themselves. The chain link may stay in the logo.
- Direction is "Bright and chunky" with real coin metals (copper, nickel, silver, gold).
- "This can't look AI" is the standing bar: when in doubt, redraw the most generic element.

## Rules of the game that the art must never contradict

- No star gating: rooms and levels unlock only by beating the previous level.
- No lives, energy, boosters, forced ads or purchase prompts on failure.
- A total of 100 is a gold bar that leaves the board; there are no 100 coins on the board.

## Related skills in this project

`frontend-design` (anti-template process and writing guidance, written for web pages: take the rules, ignore the
web-specific parts), `game-feel` (tiered juice, easing, accessibility toggles), `game-ui-ux` (anchors, scaling,
safe areas, screen stack).
