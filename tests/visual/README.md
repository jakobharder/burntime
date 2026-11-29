# Rendered scene regression tests

This suite runs the real MonoGame window and resource loader in separate classic,
newgfx, classic-no-hints, phone, and tablet processes. It requires .NET 10, a graphical desktop/OpenGL context,
and Python with Pillow. It does not work with the headless simulation renderer.

For isolated touch captures and input-dispatch assertions, run:

```sh
dotnet run --project source/Burntime.MonoGame/Burntime.MonoGame.csproj -- \
  --visual-test newgfx /tmp/burntime-touch-visual --touch
```

For a full desktop capture pass with gamepad prompts and controller-specific
scene updates, use `--gamepad` instead of `--touch`. This runs all ordinary scenes
with Xbox glyphs; native Steam glyphs are also covered by
`--store-capture steam OUTPUT_DIRECTORY`. The gamepad pass writes separate
captures and does not compare them to the keyboard baseline images.

Use `classic` instead of `newgfx` for the original graphics. These fixtures use
an isolated game/profile and verify selection without travel, single-tap tooltips,
second-tap primary actions and long-press secondary actions. Location fixtures also
check entrance labels, destination highlighting, cancelled commands, dragging over
labels, and switching back to gamepad input. They
capture PNGs without comparing them to the desktop baseline suite.

From the repository root:

```sh
python3 -m venv artifacts/visual-build/venv
artifacts/visual-build/venv/bin/pip install -r tests/visual/requirements.txt
scripts/visual-test.sh
```

Alternatively set `PYTHON` to an existing interpreter with Pillow installed.
Use `--mode classic`, `--mode newgfx`, or `--mode classic-no-hints` for a smaller
run, `--mode mobile` for the eight phone baselines, or `--mode tablet` for the
seven tablet HUD baselines. Use `--skip-build` when the dedicated build is already
current. The default is `--mode all` (three desktop variants plus phone and tablet);
`--mode both` still runs classic and newgfx.
`classic-no-hints` uses classic graphics and the normal Hide UI hints setting
(`prompts=2`), disabling tooltip panels and input prompts. The other variants
explicitly use Full hints (`prompts=0`).
The game's legacy item-name labels remain visible with hints off.

Each run writes a new directory under `artifacts/visual/` and prints the path to
`report.html`. It always keeps actual PNGs, including partial results after a
failure. The report shows the baseline, actual image, and magenta changed pixels.
`results.json` records pixel counts and failures; `process.log` and
`actual/resources.log` retain process output and resource requests. All resource
warnings fail the run independently of pixel comparisons. A hung process is
terminated after four minutes; an unsettled scene times out after one minute.

## Baseline review

Baselines live under `tests/visual/baselines/` in `classic`, `newgfx`,
`classic-no-hints`, `mobile`, and `tablet`. Missing baselines
are failures, including the first run: review the generated images before
establishing the initial baseline. The test never rewrites baselines.

After inspecting a report, explicitly accept selected images:

```sh
scripts/visual-accept.sh --run artifacts/visual/RUN --mode newgfx --scenario inventory
# Repeat --scenario to select several; --all explicitly selects the whole mode.
scripts/visual-accept.sh --run artifacts/visual/RUN --mode classic --all
```

Commit the resulting PNGs alongside intentional visual changes. Acceptance
refuses any mode with resource errors, a crash, or an incomplete capture suite.
Fix those first and capture again. For experimental comparisons, both commands
support `--baselines PATH` to use a disposable baseline directory.

Original portrait tables such as `GES_12.ANI` can retain a stale 41st offset
(`0x460d`) before zero padding. The loader excludes that entry only when it is
out of bounds or points backward; valid frames with the same offset are retained.
Other invalid offsets still produce resource warnings and fail this suite.

## Determinism and coverage

The suite uses Steam Deck test mode at 1280x800, with production xBR2 output for
newgfx and nearest-point output for classic variants, English,
keyboard prompts, seeded generation, disabled music, and an isolated user folder
inside each run. It never reads or writes the player's settings or saves. The
options screen uses a constant version label so a new commit does not cause a
visual difference. Gameplay and sprite animation time stay at zero except for
60 fixed 1/60-second menu frames after loading, allowing the portrait cover to
open before capture. Scene fades
advance at a fixed rate, and the wall-clock sprite loading fade is disabled.
Real delayed resource loading stays active. The test drives scene updates and
rendering on the graphics thread, then waits for loading and scene fades to
finish and three complete settled frames before reading the final backbuffer.
This includes classic's direct-to-framebuffer elements. Ordinary modal dialogs
are dismissed before fixtures force a scene change; the credits fixture retains
its intentional setup-tab continuation. The terminal last-rival dialog is captured
last in phone suites because dismissing it advances the game session.
Captured pixels are made opaque without changing their RGB values: the backbuffer
has already composited translucent UI, so PNG viewers must not blend it a second time.

`source/Burntime.Remaster/VisualTestScenes.cs` contains the ordered, deliberately
fixture list: menu in keyboard mode, the setup comparison and credits pages, options, world map, field manual, location, inventory, room, trader,
doctor, pub, restaurant, information, statistics, church, and return to the map.
The `keyboard-modifiers` fixture renders Mac Control/Option and Windows/Linux
Ctrl/Alt side by side with explicitly selected atlases. Both platform variants
are therefore checked on every host, including the native and xBR2 glyph sizes.
Both world-map fixtures press Left once after activation to select a neighboring
camp and display travel time. Options opens the settings page. Doctor offers a snake with patient health at 30, pub offers an empty
bottle, and restaurant offers a knife using normal navigation and Space/Enter
actions. Offers are returned and inventory order restored before leaving each
fixture, and patient health is restored; the service is not purchased.
Add scenarios there using normal scene activation and known game state. No
serialized state fields or save fixtures are needed.

Inventory and room open with the first inventory page active and no item focused.
The fixtures press Left to select the first inventory item; the room fixture then
presses Right three times to retain the room item tooltip in its capture.

`construction-undiscovered` and `construction-discovered` show a technician
focusing a spring with no tin or wire available. The first captures the unknown
trap recipe and Inspect prompt. The second uses the normal investigation
action, verifies that the recipe was learned, closes the dialog, and captures
the same material with the known recipe and Check materials prompt. Both also
run with hints disabled, where neither tooltip should appear.

The inventory fixture equips a steel helmet (armour), and the room fixture equips
a protective suit (gas and radiation protection). Each restores the original
inventory before the following fixture. Classic stats use `Dmg: minimum-maximum` and
`Def: percent` in both languages; newgfx retains localized ranges and uses the
small font for combat and hazard protection rows. All stat labels use colons;
hazard values follow their labels (`Gas: 100%`). Small type spells out Radiation
(Strahlung in German), while classic uses Rad. German supply labels use Essen
and Wasser with the compact day suffix T (9T in classic, 9 T in newgfx).
XP/EP are point counts without a percent sign. Newgfx English spells out Defense. For German review captures,
the private game runner also accepts `--language=de` after its output directory.

Comparison uses exact decoded RGBA pixels, including alpha and dimensions, not
PNG file bytes. Keep a consistent OS/GPU/driver environment for approved images;
this suite does not promise identical rendering across graphics drivers. It
checks fixed animation states and the selected scenes, not every resource,
animation frame, display filter, resolution, or gameplay-thread race.

Test the comparer and acceptance safeguards without opening the game:

```sh
artifacts/visual-build/venv/bin/python -m unittest discover -s tests/visual -p 'test_*.py'
```

## Setup notes

Game setup opens Notes with the NOTES button opposite EXIT. Ctrl / gamepad View
shortcuts remain available. The button participates in keyboard/gamepad focus navigation.
`resources/game/classic/lang/en/setupnotes.txt` contains its tab labels, comparison
with the originals, and credits. Patch Notes reads the embedded
`resources/Changelog.md` directly: edit that changelog and rebuild, with no second
copy to maintain. The small renderer supports the changelog's headings and bullets
and wraps text to the manual width. Patch notes currently use the changelog's English.

The setup comparison fixture selects NOTES with Down/Down/Left and activates it
with Primary, then exercises physical Ctrl and gamepad View input. Patch Notes
is opened for navigation coverage but excluded from screenshot baselines because
its changelog content changes with each release.

`mouse-location-hints` sends mouse movement through the normal input dispatcher
over an owned room containing food and a production tool. It verifies room hover
and active production before capturing the food bar and production indicator.

Newgfx captures use production xBR2 by default, including the smaller setup-notes
body font. The viewport is 455x237 logical pixels, with an 853x533 internal target,
a 1706x1066 xBR2 pass, and 1280x800 output. Older point-filtered newgfx baselines
need explicit review and replacement. `--native-filter` additionally enables
normal game filtering for classic variants; it is redundant for newgfx.
The tests still use keyboard prompts and fixed Xbox glyph settings, not live
Steam Deck input detection, and desktop GPU captures are not hardware certification.
Font descriptors define `line_height` in logical pixels; setup body text uses
`font-small.txt`, while headings and controls retain the regular font.

## Mobile screenshot baselines

The default suite includes eight exact mobile comparisons: world map, local scene,
inventory, trader, camp info, manual, options, and the local party menu. Run only
these with `scripts/visual-test.sh --mode mobile`. Review and accept them through
the same report workflow, using `--mode mobile` with `visual-accept.sh`.

These use remastered graphics, English, touch controls, and a fixed 2340x1080
landscape phone with left cutout insets (132 left, 12 top, 30 right, 63 bottom).
Shaders are disabled as in the existing phone review suite. Fixture setup can
navigate with keyboard actions, then `--touch-controls` keeps normal scene updates
and rendering in touch mode; the party-menu fixture also dispatches a real tap.
The eight images live in `tests/visual/baselines/mobile`. Safe-area assertion
failures also fail comparisons and block baseline acceptance.

Other phone sizes, cutout sides, and interaction sequences remain covered by the
extended assertion suites below, without adding more baseline variants. All phone
captures are desktop simulations, rather than captures from physical phones.

## Tablet HUD screenshot baselines

Run `scripts/visual-test.sh --mode tablet` for seven wide mobile HUD comparisons,
also included in the default suite. These use remastered graphics at 2752x2064
with a 40-pixel home-indicator inset, the mobile platform layout, and the original
bottom HUD rather than the phone sidebar.

The captures cover world-map touch/group selection, world/local gamepad selection
and action prompts, Talk and Fight buttons, the city HUD, and the local party menu.
Fixtures dispatch real button taps and check that controls and visible overlay
prompts stay inside the safe black HUD, with no duplicate legacy mouth indicator.
Shared `party-*` fixtures keep their own touch/gamepad modes; do not force touch
controls across this suite. Baselines live in `tests/visual/baselines/tablet` and
use the same explicit review/acceptance workflow as the other modes.

`--tablet` can also be passed to the private game runner with `--scenario=...` for
focused captures. This is a desktop simulation of the wide iOS/Android layout.
Other tablet shapes can be checked with the existing assertion fixtures without
committing a separate baseline matrix for every screen size.

## Compact party HUD

Capture a three-person party on world and local maps, including touch/gamepad,
member selection, supply warnings and group actions. Control bounds are checked:

```sh
dotnet bin/Release/Burntime.dll --store-capture phone /tmp/burntime-phone-hud
```

Use `phone-safe-left` and `phone-safe-right` for simulated cutouts on either
landscape edge, plus top and home-indicator insets. These check portrait, party
and global controls and map prompts against safe bounds while the map stays
edge-to-edge. Insets and safe bounds are recorded in `manifest.json`.

For the full screen suite, add `--phone-safe-left` or `--phone-safe-right` to
`--visual-test newgfx OUTPUT_DIRECTORY`. Add `--touch` for touch menus and item
actions. Visible controls, portraits, item grids, manuals, tooltips and menus
(including external shortcut glyphs) are checked against safe bounds; failures
are collected in `safe-area-errors.json` and make the run fail. The suite also
covers water sources, all options pages, language selection, pause, last-rival
choices, cutscenes and menus at opposite screen corners.
Use `--scenario=NAME` to recapture one fixture, or a comma-separated list such as
`--scenario=hud-menu-world-party,hud-menu-local-solo` to replay a transition.
Use `--phone-16x9` to check a narrower phone.
The camp-info fixtures also assert that the complete noticeboard fits inside the safe area.

The `hud-menu-*` fixtures exercise the compact HUD Menu button with one or two
panels, party-member selection, outside dismissal and cancelled touch drags.
They check enlarged row hit areas and reuse the existing menu and button artwork.
HUD taps run after resource loading and layout settle, then the runner waits again
before capturing the resulting UI.
The `hud-mode-talk`, `hud-mode-fight` and `hud-mode-city` fixtures check the
existing Talk/Fight icons, switching in both directions and city availability.

Maps keep their 160-unit logical height. Other compact scenes reserve enough
safe space for a 320x160 canvas, or 416x160 for inventory, trading and services.
On narrow or notched displays this reduces their output scale enough to fit
all item slots and controls without clipping.
