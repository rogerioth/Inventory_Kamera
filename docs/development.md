# Development

How to build Inventory Kamera from source and work on it comfortably.

## Prerequisites

- **Visual Studio 2022** (Community edition is fine) with the
  **.NET desktop development** workload. The classic installer-project support workload is only
  needed if you want to build `Inventory Kamera Installer.vdproj`.
- **.NET Framework 4.7.2 targeting pack** (offered by the VS installer workload above).
- Windows 10/11. The app uses WinForms, Win32 interop, and per-monitor DPI calls — building or
  running on other platforms is not supported.

## Building

Clone, then pick one of these:

- Open `InventoryKamera.sln` in Visual Studio, restore happens automatically, press `F5`; or
- Command line:

  ```bat
  msbuild InventoryKamera.sln -t:restore -p:Configuration=Debug -p:Platform="Any CPU"
  msbuild InventoryKamera.sln -p:Configuration=Debug -p:Platform="Any CPU"
  ```

  (`msbuild` from a *Developer Command Prompt for VS 2022*.)
- Build and start the application project in one step:

  ```powershell
  .\scripts\run.ps1                        # Debug x64
  .\scripts\run.ps1 -Configuration Release
  ```

  [`scripts/run.ps1`](../scripts/run.ps1) finds MSBuild through vswhere or on `PATH`,
  restores and builds `InventoryKamera.csproj`, and starts the app from its output
  folder (`bin\x64\<Configuration>`; `bin\<Configuration>` for `-Platform AnyCPU`).
  It builds the project rather than the solution, so the installer project is not
  needed. `-Rebuild` discards the previous intermediate output. An instance already
  running from the same output folder blocks the build: close it, or pass
  `-CloseRunning` to let the script stop it first.

  The app starts **as administrator**: Windows asks for permission with a UAC prompt
  before it opens, unless the shell is already elevated. Genshin started as
  administrator (for example through *Run as administrator* on its launcher) only
  accepts clicks and keys from a program of the same privilege level, so an
  unelevated scan stops with *"The cursor could not reach the game"*. The build itself
  runs with the shell's privileges. An instance this script started is elevated as
  well: `-CloseRunning` asks for permission once more to stop it. Declining a prompt
  stops the script.

The first run of the built app generates `inventorylists/` by pulling game data from
[animegamedata2](https://gitlab.com/Dimbreath/animegamedata2) — an internet connection is required
and the first text-map download is tens of megabytes.

## Continuous integration

Run `.\tests\run-ci.ps1` from the repository root to rebuild Debug `AnyCPU` and
`x64` sequentially and run the seven default offline harnesses. This builds the
application project without the installer and sends no input to the game.
The harness runners share the compile-and-run recipe in
[`tests/harness.ps1`](../tests/harness.ps1); a runner passes only its own replay
options. `-BuildProject` builds the application first.
See [Continuous integration](continuous-integration.md) for service configuration,
the 54 grouped checks, local-only replays, and Sonar analysis limits.

## Running a scan while debugging

The scanner needs a live Genshin Impact window. Practical setup:

1. Run the game (windowed, 16:9/16:10, English) and stay on the Paimon menu.
2. Launch the app **from Visual Studio** (`F5`) so breakpoints land in scanner/OCR threads.
   A game started as administrator needs Visual Studio started as administrator as well,
   because the debugged app inherits its privilege level.
3. Breakpoints inside `ImageProcessorWorker` or scraper loops will freeze input automation while
   hit — stop the scan (`Enter`) before stepping for long, or the game menu may drift.

## Scan Results, menus and About

**View → Scan Results** (`Ctrl+R`, or **View Results…** in the Output section)
opens a resizable window that lists what the last finished scan collected:
characters with level, constellation and talents, the weapons and artifacts
equipped on them, the other weapons, the other artifacts by set, character
development items, materials with their counts, and achievements by category.

- `ui/ScanResults.cs` builds the list from the facts of a scan
  (`ScanSnapshot.FromFacts`) and selects the lines that match a query
  (`ScanSnapshot.Select`). The facts come from the `InventoryKamera` data object
  (`ScanSnapshot.Capture`) or from a saved export; the lines are made the same way
  from either. It has no UI, so its naming and filtering rules are plain code.
- `ui/main/ResultTree.cs` holds the filter box and the tree. The tree is
  owner-drawn: a shape before each line (one per group and per kind of item, the
  element for a character, a folder for a set), rarity stars drawn as shapes in
  the rarity's color, a lock in place of the word "locked", and the facts of each
  line right-aligned. The whole line answers the pointer, as in a file list: a
  click, a double-click and a right-click go to the line under it wherever across
  it they land (`FullRowSelect` keeps the control's own hit test in step, and
  `WndProc` makes the fold follow). It is double-buffered (`TVS_EX_DOUBLEBUFFER`)
  and repaints only the line the pointer leaves and the one it enters — it used
  to repaint the whole list on every move of the pointer, which blinked. A line
  folded by the reader stays folded; one folded only because a group above it was
  folded is opened again with it (`openLines`), which the control forgets by
  itself. A folded line keeps a single placeholder node that is filled in
  `OnBeforeExpand`, because the native tree view lays out every line it holds at
  once — thousands of them cost seconds. **Expand all** and **Collapse all**
  rebuild the list instead.
- `ui/Icons.cs` and `ui/IconShapes.cs` hold the shapes of Font Awesome Free 6.7.2
  as their SVG outlines and draw them as vectors (`Glyph.Draw`), so they are sharp
  at any size and need no font file beside the program. The filter box, the
  commands and the **Show:** boxes use the same shapes. Icons: CC BY 4.0,
  Copyright 2024 Fonticons, Inc. — the credit is in the About box and the README.
- `ui/main/ScanResultsForm.cs` is the window: the filter and the commands with
  icons, **Show:** boxes that stay pressed while a group is shown, the details of
  the selected line as a two-column table, status line and the context menu. The
  table (`DetailList`) fits its columns when it is placed at a new size, before
  the control works out its scroll bars, so it scrolls up and down only. The
  window stores its size and position in the `ResultsWindowBounds` setting.
- `ui/main/CommandButton.cs` draws the commands and the **Show:** boxes in full
  (`CommandButton`, `CommandBox`): a flat face with round corners, the name, and a
  shape centred on the line of the name, a set distance before it. They are not
  left to their controls with a picture and a text: a button and a check box in
  button appearance each place the two by a rule of their own, which put the
  shapes off the line of the names. A shape is placed by where its strokes begin
  and end (`Glyph.Ink`), so that a narrow one and a wide one stand the same way.
- `ui/main/MainForm.Menu.cs` builds the menu bar (File, View, Scan, Options,
  Help) and keeps the scan command, the Export item and the results window in
  step with the scanner through `ScanStateChanged`.

The filter matches every word typed against a line's name and details (all must
match); a line that matches itself is shown whole with everything below it,
otherwise only the matching lines below it are kept under their headings.
When more than 60 artifacts were scanned, the sets start folded.

The window reads the scanner's data only between scans — the scanner appends to
its lists from worker threads — and takes a new snapshot when a scan ends.
Windows created in code are not scaled by the designer, so they size themselves
through `ui/UiScale.cs` (`UiScale.Px`); fonts stay in points.

**Open scan…** lists the scans saved in the output folder:

- `ui/SavedScans.cs` lists them (`SavedScans.List`) and reads one back
  (`SavedScans.Load`). An export writes a `genshinData_GOOD_…` file and four
  achievement files within a moment of each other; files whose names lie within a
  minute of each other are one scan. They are listed newest first, the report
  standing for the achievement files (paimon.moe's file for older exports).
  GOOD keeps no rarity for a weapon, so a saved scan shows no stars on weapons
  and no R1; it also keeps one list of materials, where the scanner has two.
- `ui/main/SavedScanForm.cs` is the window that lists them by time, size,
  contents and file, says what the selected one holds (read in the background),
  and opens it. Columns sort by a click on their heading.
- While a saved scan is on view the results window keeps it, whatever the scanner
  does, until **Back to the current scan**.

**Help → About** (`ui/main/AboutBox.cs`) reads its facts when it opens: build
number, game data version (`DatabaseManager.LocalVersion`), .NET Framework
release, and the Windows version through `RtlGetVersion`, because
`Environment.OSVersion` reports 6.2 without a compatibility manifest. Its links
go through `ui/WebLink.cs`.

## Logging

NLog is configured in `Program.ConfigureLogging()`:

- `logging/InventoryKamera.log` — info and above
- `logging/InventoryKamera.debug.log` — everything
- `logging/archives/` — rotated archives (4 kept)

The main window's **Show Logs** checkbox opens the log panel below the scanner.
Each line shows the time, a message type and the text: warnings carry an amber
chip and errors a red one. The header counts the lines shown. Filter by
Info, Warnings, or Errors, copy the visible messages, or clear the display; a
right-click menu offers the same actions and **Wrap long lines**. Any Error or
Fatal message opens the panel on the error, from the start of its line, and
selects Errors automatically. Clearing the display or starting a new scan
leaves the file logs intact. The panel keeps the most recent 2,000 entries
(up to 500,000 characters); the files retain the full diagnostics.

**The divider** above the panel is a grip. Drag it to give either side more
room, or move it with the arrow keys once it has the focus: Page Up and Page
Down take steps of 80 pixels, Home and End go all the way. A double click, the
**Expand** button, or Enter or Space on the grip gives the log most of the
window; the same again brings the previous height back. Neither
panel keeps a fixed size, so a window made larger or smaller gives both their
share. The height the divider gives the log is kept for the next time the
panel opens, and hiding it with **Hide** and showing it again keeps the height
and the reader's place.

**Auto-scroll** follows the newest line only while the view rests on it.
Scrolling up — wheel, scrollbar or keys, without clicking into the log first —
pauses following and keeps the reader's place and selection while lines keep
arriving, and when old lines are cut from a full buffer; a **new lines** button
over the log returns to the end, as does scrolling back to the bottom. The
wheel moves the view exactly the lines the system asks for, at once: RichEdit's
own wheel glides behind the notches and, when they come fast, loses count of
them. Shift and the wheel scroll sideways, as far as the lines reach. Lines are
appended in place instead of redrawing the text, so the view does not flicker
while a scan logs heavily. A log shorter than the view rests on its newest line
from its first line: a scan clears the log, and the view follows it again as the
log grows past the bottom of the view.

`ui/main/LogView.cs` asks RichEdit for lines and places by message
(`EM_GETLINECOUNT`, `EM_POSFROMCHAR`, `EM_GETSCROLLPOS`, `EM_SETSCROLLPOS`),
none of which walk the text. The WinForms properties for the same facts —
`Lines`, `TextLength`, `GetPositionFromCharIndex` — do, and on a full buffer
cost milliseconds per call. Scrolls the log makes itself are not reported as
the reader's, so the column the reader scrolled sideways to survives them, and
the caret is kept on a whole line in sight, where RichEdit's own scrolls to the
caret change nothing. `tests/run-log-panel-tests.ps1` checks all of this on the
real main window, in a desktop session: it reads no game, sends no input to
the system and saves no setting.

Scan messages group character and inventory tasks with indented steps and
`[FAILURE]` details. Equipment OCR workers include item IDs because their
messages can arrive concurrently.

The Scan frame keeps the activity animation and adds a separate current-phase
progress bar. Equipment progress counts inspected cards against the game's
inventory total; the colored pills show confirmed results. Pending equipment
OCR jobs have their own progress when capture finishes. Characters count the
owned roster in a short name-only pass before reading full details. If that
count cannot be verified, the total stays `?` until a complete cycle is found.
During counting, the Characters pill shows `0 / 34...` as the number of unique
characters found grows. The ellipsis disappears when the complete roster and
starting position are verified; the accepted count then increases against that
final total. Interrupted counts discard their provisional total.
Achievement progress counts categories that reached their verified bottom,
while its pill shows confirmed completed IDs against the game's global total.
Material totals remain `?` during discovery. Filter stops, failures and
cancellation preserve the actual measured progress.

The artifact lookup regression harness runs without game input:

```powershell
.\tests\run-artifact-database-tests.ps1 -BuildProject
```

It verifies complete set generation, the one-piece Prayer sets, and rejection
of missing or ambiguous source data. Optional `-SourceDirectory` replays a saved
7.3 source dump (65 sets, 309 pieces); `-CaptureDirectory` replays the failed
artifact-name captures numbered 246–257. The harness builds a temporary lookup
in memory and leaves the application's cache and saved screenshots unchanged.
`-PageCaptureDirectory` replays the artifact page frames a scan saved
(`ArtifactsInventory<N>_8x4 - weight 0.png`) against the rows-captured-already
rule for a scroll that fell short; `-LastPageSelectedRow` is the row of the card
still selected on the last page, `-1` for none.

The lookup updater regression harness runs without network access or game input:

```powershell
.\tests\run-lookup-update-tests.ps1
```

Its default checks feed synthetic upstream documents to the production updater and
verify that a lookup directory keeps every table inside it, that empty documents never
publish tables or advance `version.txt`, and that an interrupted download leaves existing
tables and the version untouched. Pass `-SourceDirectory <saved dump directory>` to replay
a saved 7.3 dump: the updater must generate Anastasya and Danica with their elements,
weapon types and constellations, the 7.3 weapons and the Epochal Advent and Empyrean
Sojourn sets, the constellation orders must match the talents upstream names, the startup
repair must restore removed sets, and the scanner must recognize the generated entries
(character headers, equipped-character names, artifact names and model validation). Add
`-PreviousSourceDirectory <older dump>` and `-PreviousVersion` to generate from the older
dump first and verify that the incremental update keeps every existing entry. A dump may
keep upstream's `ExcelBinOutput/` and `TextMap/` folders or be a flat directory, and its
replays are local-only like the other saved sources.

During scans, every misread item is dumped with its screenshots into
`logging/<weapons|artifacts|characters|materials>/`. These folders are the first place to look when
debugging recognition problems, and the most useful thing to attach to a bug report. Check the
**Log All Screenshots** option to force captures even for reads that succeeded.

Material quantity diagnostics include the material name, inventory section and
page, capture rectangle, preprocessing/OCR attempts, and the saved crop path.
Quantity OCR isolates the complete number from the rarity stars and rejects wide
card borders when locating the digit line. Failed reads are
retried with another capture and remain explicit failures; an unreadable
quantity is omitted from export instead of being recorded as zero. Visited
names are tracked separately so a failed quantity cannot prevent the material
scan from reaching its end.

After building, run `.\tests\run-material-quantity-tests.ps1` to check quantity
voting without opening the app. Optional `-CaptureDirectory` replays the five
saved quantity crops from this failure report, including Ethereal Crystal's
known quantity of 39. This replay expects those original values and sends no
input to the game.

Use `-ScreenshotPath <path> -ExpectedQuantity <count>` to replay a specific saved
failure without assuming the older captures still contain their original quantities.
The Frost Emperor's Revival failure crops both contain `7`.

After building, run `.\tests\run-traveler-tests.ps1 -SourceDirectory <saved dump directory>`
to verify all seven Traveler elements, source-order independence, Cryo's C3/C5 order,
custom-name matching and the `TravelerCryo` GOOD export. Optional `-HeaderDirectory`
replays the saved `unknown_layca.png` header and checks that other unknown Cryo names
remain unresolved. These checks use the built application without opening it, writing
lookup caches, or sending game input.

Inventory entry reads the screen before it sends a key. Each inventory part
(weapons, artifacts, character development items, materials) enters from the
screen the player left the game on, or from the main menu screen the part before
it returned to: a verified Paimon menu is closed with Escape, verified gameplay
needs nothing, and any other screen is left with at most three Escape presses.
The game window is refocused first. A window Windows will not bring to the
front, or a screen that stays unrecognized, ends the scan as
`Scan stopped (navigation)` before the inventory key is sent. The page is proved
open by reading its item count; while it cannot be read, the page is entered
again, at most three times. A part that still fails is recorded, shown as a
flagged `Not scanned` line of its group in Scan Results, ends the scan as
`Finished with errors`, and its export is not offered for upload.
`tests/run-inventory-navigation-tests.ps1` traces the entry with fake input;
`-PaimonScreenshotPath` and `-InventoryScreenshotPath` replay saved frames
through the real recognizer.

Character navigation verifies the menu, selected page and detail overlays before
clicking. UI waits retain a minimum duration at fast scan settings, and screen
transitions allow up to six fresh captures before failing. Entry and missed
pane/detail clicks have bounded retries based on the newly verified screen.
Each detail opens from its base pane so an unchanged previous talent or
constellation overlay cannot be mistaken for the next one.
Initial entry preserves the original sequence: close verified Paimon, verify
gameplay, select party slot one, wait for the switch, and press the configured
Character hotkey. Gameplay can be established by the health bar, two distinct
party key labels and an Enter/Space control; garbled HP digits do not block entry.
There is no second gameplay/HP check between the party switch and the Character
hotkey. The resulting Character menu must still be verified before scanning.
A dropped hotkey is retried only while gameplay remains positively recognized.
Escape closes a detail only after that overlay is recognized. A lost
menu triggers bounded recovery using the Character hotkey from verified gameplay
or the verified Character tile from Paimon, followed by restoration of the
interrupted roster position before a retry.
Recovery traversal does not increase scan progress or count as a completed cycle.
An unrecoverable menu stops further game input and saves partial inventory data.
The recovery budget is renewed only after a different character position has
been inspected, so independent interruptions do not exhaust a lifetime limit.
One character still has a bounded retry count. If its details remain unreadable
but the Character menu and exact roster checkpoint can be verified, the scanner
omits that character and continues. Skips are logged with the failed action and
evidence; the phase and final status remain partial even when the roster wraps.
Unknown screens and unverified checkpoints cannot authorize skipping or Next.
A character the character data does not list — its plate reads clearly, but no
character of the data is like its name — is skipped under the name its plate
shows and logged once, as a warning: it is a gap in the data, not a failed read,
and it stays unexported until the character data lists it. A name one letter
from a listed character's is that character read wrongly, and is still logged as
a failure that names it.
The optional roster count runs once. Its reads and final restoration share a
bounded recovery path: if counting or restoration fails, the scanner discards
the denominator and verifies the original character checkpoint before continuing
the actual scan. It does not restart the count. An unreadable initial header
causes no roster movement; an unverified recovery still stops input. The
count's reads of a header are given up to seven tries and about four seconds,
since a plate the game is still drawing reads as nothing; a header that stays
unreadable ends the count as before, and is saved under
`logging/characters/roster_unreadable_*.png`.

Constellation recognition uses the selected sidebar control and repeated ring
edges, including colored glowing medallions. It does not depend on their titles
or require every active ring to be white.
Tests for white read each channel against the UI white of the same frame. The
recognizer takes that white from the brightest text of the Mora counter and the
three selectable sidebar tabs, and trusts a tint only when equally bright text
agrees on it. Neutral captures keep the raw channel thresholds, so a normal
display is unaffected. A display tint (night light, a blue-light filter, HDR
output) scales every channel of the UI's white; issue #48 rendered it as
(255,218,181), which hid each Constellation page below six activated rings and
would have read every Activate button as absent. The selected tab, lock and ring
tests, the white HUD text masks and the Activate button that ends the
constellation count now follow the frame's white. Evidence logs report
`display white=(r,g,b)` when a tint is applied.
After three ordinary verification captures miss, the remaining bounded captures
can use a more tolerant detector for the expected character pane or overlay.
It requires two of three fresh frames to agree on the exact state, supported
by independent controls such as the selected tab and repeated pane elements.
One inconclusive frame may separate those matches; a positively conflicting
state clears them immediately. Sidebar detection uses multiple distinct control
labels, so one label obscured by the selected tab's animation does not block a
pane whose contents remain recognizable.
Confirmed gameplay, Paimon and other specific panes cannot be overridden. No
extra navigation input is sent during this second pass, and scanned character
values retain their normal validation. Logs include the strict result, relaxed
signals and confirmation count; successful fallback also saves its screenshot.

Navigation diagnostics include the action, detected screen, OCR/visual evidence,
recovery attempt and absolute screenshot path under `logging/characters/navigation`.
Talent OCR failures also save a full screenshot with the crop and last OCR text.
Character header parsing ignores leading decorative separators, verifies the
element against the matched character, and rejects ambiguous names. A clipped
long name can receive a bounded tail repair only when its text reaches the crop
edge. Wrapped names are reconstructed around the element/slash line, including
OCR block readings that put the first name line before the element. A partial
reading can support a fuller reading of the same canonical name. Prefix/suffix
support alone cannot establish an identity or override a different resolved
character or element.
Talent panes use isolated control and level crops when broad OCR misses
colored labels; sparse detail overlays additionally require both detail tabs.
With the Talents entry uniquely selected in the sidebar, two level labels settle
the talent list, since no other pane shows one; a level raised by a constellation
is cyan and is read once more without the white-text threshold.
An overlay edge with incomplete detail evidence stays unknown, so controls
visible behind an opening drawer cannot authorize base-pane navigation.
Achievement Roman-numeral repairs belong only to `AchievementRecognizer`.
The shared OCR helper returns raw text and restores an engine's prior whitelist
after each numeric read, including failures, before returning it to the pool.
Run `.\tests\run-character-navigation-tests.ps1` for offline controller and
checkpoint checks. Optional `-CaptureDirectory` replays the saved Xiangling
constellation frame, Sigewinne's locked constellation with a long title, and
the gameplay header captured after the failure;
`-PaimonScreenshotPath` verifies a saved Paimon menu and its Character tile.
`-NavigationCaptureDirectory` replays all saved Paimon and failed gameplay frames
from the character-entry failure, including the HP bar interrupted by its own
text. These frames also drive the initial-entry controller through Escape,
party slot one and the configured Character hotkey using the actual recognizer.
`-PaneCaptureDirectory` replays the Yelan constellation failures through the
recognizer and pane-selection controller, with locked/open constellation details
as negative base-pane examples. Recovery tests inject navigation callbacks and
verify that an exhausted character retry can be omitted without exporting its
partial data or losing the next roster position.
`-CountCaptureDirectory` replays the saved roster-count interruption, its verified
Attributes entry and Paimon frames. The count checks also inject failures during
the count and final checkpoint restoration, verifying one recovery and no recount.
`-CharacterOcrCaptureDirectory` replays saved Kazuha, Wanderer, Skirk and wrapped
Yumemizuki Mizuki headers, Linnea's Talents pane, Chiori/Jean talent overlays and
other-screen guards. It
also reuses one OCR engine for character, numeric and achievement reads, checks
the character identity again, and verifies settings restoration on exceptions.
This replay needs the saved character/achievement catalogs and achievement page
alongside the failure captures; it opens no app and sends no game input.
`-WhiteCaptureDirectory` replays saved character frames against a warm display
tint; every frame must keep its screen identity, directly or through the
tolerant second pass the controller uses. A capture that already carries a tint
is reported with the white it was read against.
`-ScreenCaptureDirectory` replays the frames a scan saved when its tolerant
second pass confirmed a pane (`…tolerant_detection…_<State>.png`). Each must be
recognized again, by one capture or by the second pass; the output shows how
many the first capture settles.

## Where to make common changes

| Change | Location |
| --- | --- |
| New game version breaks lookups | Usually nothing — the updater regenerates `inventorylists/`. If parsing breaks: `data/DatabaseManager.cs` |
| OCR reads the wrong region | Region crops in `scraping/*Scraper.cs` |
| A stat/element name maps wrong | `scraping/GenshinProcesor.cs` (`Stats`, `Elements` dictionaries) |
| Add a menu/screen the scanner can walk | Subclass `scraping/InventoryScraper.cs` |
| Export format drift | `data/GOOD.cs` |
| Keybind handling | `game/Navigation.cs`, `ui/ExecutablesForm.cs` |
| A line of the Scan Results window (name, facts, grouping) | `ui/ScanResults.cs`; its drawing in `ui/main/ResultTree.cs` |
| The list of saved scans: what counts as one, how it is read | `ui/SavedScans.cs`; the window that lists them: `ui/main/SavedScanForm.cs` |
| A menu command | `ui/main/MainForm.Menu.cs` |
| Game data upstream moves again | URLs in `data/DatabaseManager.cs` and [docs/data-updater.md](data-updater.md) |

## Conventions

- C# with 4-space indentation; the codebase mixes tabs/spaces between files — match the file you
  are editing.
- Logging via NLog (`Logger.Info/Debug/Warn/Error`); user-facing errors go through
  `MessageBox` on the UI thread.
- OCR-facing names flow through `GenshinProcesor` GOOD-normalization — never compare raw OCR text
  against literal names.
- Keep scrapers input-only: they navigate and capture, they do not OCR (see
  [Scanning pipeline](scanning-pipeline.md)).

## Upstream

This is a community continuation of
[Andrewthe13th/Inventory_Kamera](https://github.com/Andrewthe13th/Inventory_Kamera). When fixing
scanner bugs, the upstream issue tracker can be a useful archive of known problems and their
diagnoses.
