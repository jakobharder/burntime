# Development scripts

- Run commands from the repository root.

## Store screenshots

Capture the same deterministic campaign with iPad touch controls, Steam controller glyphs, and macOS mouse input:

```sh
# Once, if the visual-test Python environment is not installed:
python3 -m venv artifacts/visual-build/venv
artifacts/visual-build/venv/bin/pip install -r tests/visual/requirements.txt
scripts/capture-screenshots.sh
# Or capture one mode, optionally choosing a fresh output directory:
scripts/capture-screenshots.sh ipad artifacts/screenshots/ipad-review
scripts/capture-screenshots.sh steam artifacts/screenshots/steam-review
scripts/capture-screenshots.sh macos artifacts/screenshots/macos-review
# German versions of all modes (English is the default):
scripts/capture-screenshots.sh all artifacts/screenshots/german-review de
```

This runs the macOS/desktop MonoGame renderer and requires a graphical desktop.
It does not require a simulator, attached controller, Steam client, or a player save.
iPad uses 2752x2064 landscape, touch prompts, and the iOS shader-free output path.
Steam uses 1920x1080, gamepad prompts, and forced Steam controller glyphs.
macOS uses 2560x1600 with mouse input and entrance hover hints.
Each mode captures Antella, Sana beside an owned room with two rats and a rat
trap, a progressed world map retaining that camp's stock and production, and a
trader screen offering Jakob's meat, rags, and bones. A spring is focused to
show the undiscovered construction recipe tooltip ("Needed for ???").

The campaign uses seed 123, Extended rules, no AI workers, boss Jakob, day 42 (day 45 in the city),
fixed camp ownership, and fixed inventories. Scene time stays frozen, while
loading, GPU uploads, and fades finish before capture. Profiles are isolated in
the output folder. Existing screenshots are never overwritten.
Each mode folder contains four RGB JPEGs at quality 90 with 4:4:4 chroma,
plus `manifest.json`. Lossless PNG masters and diagnostic files remain in `raw/`
for pixel comparisons. Export rejects incomplete captures, wrong dimensions,
and resource warnings. The run folder records the source commit. `PYTHON` can
select another Python interpreter with Pillow installed. These are desktop
captures of platform layouts, so device checks remain a separate release step.

After a build, invoke the private runner directly for repeatability checks:

```sh
dotnet bin/Release/Burntime.dll --store-capture ipad /tmp/burntime-ipad-repeat
```

## Headless AI simulation

Run a deterministic four-AI game without opening a window:

```sh
scripts/ai-simulate.sh --turns 100 --difficulty hard --seed 123 --report ai-run.txt
```

- `--turns`: number of turns; default `100`.
- `--difficulty`: `easy`, `normal`, or `hard`; default `hard`.
- `--ai-difficulties`: four comma-separated per-player difficulties.
- `--ai`: `none`, `dos`, `amiga`, or `modern`; default `modern`.
- `--ai-profiles`: four comma-separated per-player profiles, overriding `--ai`.
- `--rules`: `dos`, `amiga`, `classic`, or `extended`; default `dos`.
- `--seed`: random seed for reproducible runs; default `1`.
- `--report`: optional output file; without it, the report is printed to the terminal.
- `--economy-report`: write structured per-turn economy JSON and continue past victory while a Modern AI remains.
- `--extended`: compatibility shorthand for `--rules extended`.
- `--load-save`: start the simulation from an existing `.sav` instead of a new game.
- `--save-at-end`: save the resulting game after the requested turns complete.
- `--smoke-test`: assert the selected rules/profiles and reject early non-combat
  deaths for DOS and Modern AI; Amiga AI is currently exempt.
- `--early-death-turn`: last turn considered early by `--smoke-test`; default `60`.

The report summarizes player condition, travel, camps, stationed NPCs, and major timeline events.

Continue a player save for 25 turns and write a new save:

```sh
scripts/ai-simulate.sh --load-save old.sav --turns 25 --save-at-end continued.sav
```

## Tests

### Location-map soak test

Run the real rendered location scene with accelerated deterministic activity:

```sh
scripts/location-soak.sh artifacts/location-soak/seed-101 --minutes=60 --seed=101 --speed=64
```

The fixture cycles mouse, keyboard, gamepad, and touch behavior while moving a
player group and repeatedly initiating combat against dogs, mutants, traders,
and human NPCs. It writes `report.txt`, `resources.log`, and `error.txt` on
failure. Seeds are reproducible. `--speed` controls simulation steps per rendered
frame (1-64); lower values more closely reproduce real-time rendering cadence.

### Cross-scene UI soak test

Fuzz ordinary scenes and item interfaces without gameplay-value assertions:

```sh
scripts/ui-soak.sh artifacts/ui-soak/seed-101 --minutes=30 --seed=101 --speed=32
```

This runner discovers selectable item types and visible controls at runtime,
then cycles semantic keyboard/gamepad actions, mouse hover/clicks, and touch
gestures across location, map, inventory, room, trader, service, information,
statistics, and options scenes. Content changes do not require expected-value
updates. A failure writes the exception and the last 256 actions to `error.txt`.

### Save-game compatibility

Place historical save fixtures below `tests/savegames`, grouped by release, and run:

```sh
scripts/savegame-test.sh
```

Every `.sav` is loaded recursively and advanced through at least one complete
turn, including human-controlled player slots. See
[`tests/savegames/README.md`](../tests/savegames/README.md) for the fixture layout.

### AI baselines

```sh
scripts/ai-refactor-check.sh
```

Runs 100 turns at Hard difficulty with seed 123 for Modern/Extended, DOS/DOS,
and Amiga/Amiga. Hashes cover gameplay state and the decision timeline, including
repeated attack-plan observations; wall-clock performance diagnostics are excluded.
Verify that timing noise is ignored and gameplay changes remain detectable with:

```sh
python3 -m unittest discover -s tests/ai-baseline -p 'test_*.py'
```

The baselines were refreshed on 2026-11-29 after repeat runs at `19c4c1eb`
matched an isolated `v1.3.2` build. The previous hashes dated from 2026-09-09,
before subsequent AI/rules changes (including the Amiga water-consumption fix),
NPC-name changes, and repeated attack-plan reporting. Review those changes and
repeatability before updating hashes; do not update them solely to silence a failure.

### Gameplay formulas

```sh
scripts/rules-test.sh
```

### Rules and AI smoke tests

```sh
scripts/ai-smoke-test.sh
```

### Modern AI economy

```sh
scripts/ai-economy-test.sh
```

See [economy test checks and mutation tests](../tests/ai-economy/README.md) for thresholds,
coverage rules, smaller development runs and failure reports.

### Player-experience checks

Included in `scripts/ai-smoke-test.sh`, using the same simulation build.

Six short weak-frontier scenarios (Normal/Hard, seeds 29/71/123) use Extended
rules and the ordinary Modern AI. A supplied, armed party starts at a productive,
garrisoned camp with a one-day route to a weak hostile camp and no reachable
neutral expansion. Within ten turns it must damage a defender during its own
action or capture the camp. Daily starvation does not count. No attack plan is
forced. This checks response to a clear opportunity, not campaign balance.

Reports and failure timelines go to `artifacts/ai-smoke-test/results`.
To run one case, use `scripts/ai-simulate.sh --weak-frontier-test --rules extended
--difficulty normal --seed 29 --turns 10` (on one line).

All headless reports also summarize targets with at least three attack-plan
starts within sixty game days. These are review-only signals, not assertions:
read the timeline to distinguish legitimate preparation or renewed attacks from
unproductive cancellations. Counts come from actual plan-start events rather
than parsing log text. The observer is runtime-only and does not affect saves.

### Rendered scene baselines

`scripts/visual-test.sh` captures and compares classic, newgfx, and classic with
UI hints off (`classic-no-hints`) using
real graphics and resource loading. It writes actual images and an HTML diff
report on every run. Use `scripts/visual-accept.sh` to promote reviewed images.
See [visual test setup and baseline workflow](../tests/visual/README.md).
