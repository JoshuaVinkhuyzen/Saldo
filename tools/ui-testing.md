# Checking UI changes in the running app

There is no browser, but Saldo's running window **can** be driven from PowerShell through UI
Automation. This is not a weak fallback: it has caught many real bugs that a clean build and
passing unit tests both missed (a view that silently showed zeros, text frozen by the
translator, a table that no longer fitted). Use it rather than skipping verification.

## The helper: `tools/ui.ps1`

Windows PowerShell 5.1; dot-source it:

```
. .\tools\ui.ps1
Start-App seeded              # Saldo on <scratch>\seeded, with SALDO_DATA_DIR set
Invoke-Name 'Analytics'       # press a button by its automation name
Text-Of 'TotalIncomeValue'    # read a value by its AutomationProperties.HelpText
Shot ledger                   # a PNG of the window, whatever is on top of it
Stop-App
```

## Three rules, built into it

- **Never the real data, never Joshua's own window.** It runs a copy on a scratch folder
  (`SALDO_UI_SCRATCH`, default `%TEMP%\saldo-ui`) and only ever touches the process it
  started. Seed that folder with `SALDO_DATA_DIR` set.
- **Hands off by default.** Joshua is usually at the computer while this runs. Buttons are
  pressed through automation patterns (`Invoke-El`, `Set-Value`, `Select-El`, `Pick-Item`) and
  screenshots are taken with `PrintWindow`, so nothing moves the pointer, types into Joshua's
  windows or takes the foreground. The mouse and keyboard functions need `$AllowInput = $true`
  and refuse a point or a focus that is not Saldo's.
- **Close with `Stop-App`** (`CloseMainWindow`), never `taskkill /F`. And stop the app before
  building: it locks `Saldo.Core.dll`.

**Expect company.** Joshua has picked up the test window and used it mid-run (changed the
theme and the language, dragged sliders). Before trusting a surprising result, look at the
scratch database's `AppSettings`, or the log.

**What patterns cannot do**, and so needs `$AllowInput` and a moment when nobody is using the
computer: the Ledger's period pills (`TogglePattern` flips a toggle button without running its
`Command`), double-clicks (a pivot cell's drill-down, a row), the mouse wheel, hovering, and
anything about the keyboard itself.

## Gotchas, roughly in the order they bite

- **A view that is never navigated to must load itself.** Every view's code-behind has a
  `Loaded` handler that activates its view model.
- **Owned dialogs are nested under their owner** in the automation tree, not under the desktop
  root (`Get-Dialog`). After Restore a backup the app **restarts as a new process**
  (`Follow-Restart`). The recovery screen is shown before any main window exists: it *is* the
  process's main window then.
- **Match on name AND `ControlType`.** A field label and its control share a name ("Decimal
  separator" is both a `TextBlock` and the `ComboBox`); the label comes first in the tree.
- **Names follow the language unless fixed.** Sidebar buttons, and any button without an
  `AutomationProperties.Name`, are "Opslaan", "Annuleren", "Kasboek" in Dutch.
- **Label value-showing `TextBlock`s with `AutomationProperties.HelpText`, not `.Name`.**
  `.Name` overrides the accessible name and hides the value from screen readers too.
- **A control scrolled out of view still has a `BoundingRectangle`**, and a click there lands on
  whatever is on screen, possibly another program. `Click-At` checks the point is Saldo's;
  `Invoke-El` does not need the control on screen at all.
- **A wheel event scrolls by its size**; `Wheel-At` sends one event per notch, as a real wheel does.
  `Wheel-At` sends one event per notch.
- **A drop-down opens with only the items on screen clickable**; `Pick-Item` selects by pattern
  and reads back what ended up selected.
- **Calendar cells are named in full**, in the interface language's culture: months
  "October 2026", days as the culture writes a long date. The arrows are "Previous" and "Next".
- **Flip animations finish in under a second**, faster than a screenshot. Sample the element's
  `Name` every ~30 ms rather than taking a screenshot.
- **Collapsed elements are absent from the tree**, not offscreen. **Plain `Border`s never appear
  in it at all.** An element that draws itself appears only if it creates an automation peer
  (`BarChart` does; `GrowthChart`, `DebtChart` and `DonutChart` do not).
- **A DataGrid exposes only the rows it has built**: the ones on screen.
- **A failed step can leave a modal dialog open**, and every later step lands on nothing. Close
  dialogs before trusting later results.
- **PowerShell variables are case-insensitive.** A script-level `$ts` overwrites `ui.ps1`'s
  `$TS` (`TreeScope`) and every later `FindAll` fails. Same for `$ct`, `$ae`, `$sp`.
- **Write test scripts in ASCII**, or save them with a BOM. Windows PowerShell 5.1 reads a
  BOM-less UTF-8 script as ANSI, and a `€` in it becomes a parse error.
- **Seed data differs per year.** A subcategory present in 2024 may have no rows in 2026.
- **Don't identify the current page by its title text**: the sidebar labels are always in the
  tree. Check for something only that page has (the `Pivot` grid, `EntriesGrid`).
- **A storyboard path through a CLR property crashes the app** the moment it runs:
  `(Border.Child).(UIElement.Opacity)` fails because `Child` is not a dependency property.

## Things particular to Avalonia

`Start-App` starts `src\Saldo.Desktop\bin\Debug\net10.0\Saldo.exe`; `-Exe` starts another
build, such as the published one in `dist\Saldo`.

- **The sidebar's buttons are named by page key**, in English whatever the language:
  `Ledger`, `Analytics`, `Investments`, `Debt`, `EmergencyFund`, `Settings`.
- **A popup is a window of its own** (the calendar, a drop-down): `PrintWindow` on the main
  window does not show it. Check what a popup does through automation instead (invoke a cell,
  read the result).
- **`Place <width> <height>`** shows the adaptive layout: 1000 wide gives the icon rail, 420
  the phone layout with its bottom bar. The window can be made that narrow.
- **The drawn pivot's cells are not in the automation tree.**
- **Don't cut a test script's output short** with `Select-Object -First`: it stops the script
  before `Stop-App`, and the copy left running locks the build.

## Android

An emulator called `SaldoTest` (Android 15, x86_64) is set up in `%LOCALAPPDATA%\Android\Sdk`.
Start it **without a window**, so nothing appears on Joshua's screen; screenshots come through
`adb`:

```
%LOCALAPPDATA%\Android\Sdk\emulator\emulator.exe -avd SaldoTest -no-window -no-audio -no-boot-anim -gpu swiftshader_indirect
adb wait-for-device
adb install -r src\Saldo.Android\bin\Release\net10.0-android\app.saldo-Signed.apk
adb shell monkey -p app.saldo -c android.intent.category.LAUNCHER 1
adb exec-out screencap -p > shot.png
adb shell input tap <x> <y>          # in the screenshot's pixels (1080 x 2400)
adb shell input keyevent 4           # Back
adb emu kill
```

- **Use a Release build**: a Debug APK has no assemblies in it (fast deployment) and crashes.
- `adb uninstall app.saldo` wipes the app's data; `install -r` keeps it.
- **Stop the emulator before timing anything on Windows**: it takes enough CPU to more than
  double the start-up time.
- A tap goes to the emulator, never to Joshua's mouse or keyboard, so it is allowed.

## Measuring speed

**The built-in speed test** (2026-11-16) times the heaviest screens the same way every time; it
compared WPF with Avalonia for 0.3.0 (the results are in [docs/plans.md](../docs/plans.md)).
Set **`SALDO_SPEEDTEST`** to a file and start the app: it works through the steps by itself (`Saldo.Presentation/Diagnostics/SpeedTest.cs`),
writes the results there and to the log, and closes. Nothing attaches to the window, no mouse or
keyboard is used, and the window does not take the focus.

```
set SALDO_DATA_DIR=C:\Temp\saldo-speed
cd tools
dotnet run seed.cs -- --large          # about five thousand entries, 2018 to today
```

Then mark the setup done and the guides off in that database (`Setup.Completed` = `true`,
`Guide.Enabled` = `false` in `AppSettings`), so nothing waits for an answer, and run each app on
a **fresh copy** of it, built in Release:

```
set SALDO_SPEEDTEST=C:\Temp\saldo-speed\avalonia.tsv
src\Saldo.Desktop\bin\Release\net10.0\Saldo.exe
```

Since 0.5.0 Analytics' steps end with **typing into the search**: a letter every 90 ms (each
timed to the next frame, which shows a stutter), then the last letter until the page has loaded
what was typed, by week in a year and over all years.

Since 0.4.0 it ends with **the two sliders**: a drag over every value of the fund's months and
Investments' years, each step timed to the next frame, with a count of the steps whose figure
did not change (which would mean the page held it back).

`SALDO_PIVOT=grid` draws the pivot with Avalonia's DataGrid instead of the drawn
`PivotTable`: the like-for-like comparison with WPF's DataGrid. The published exe can be timed
the same way.

Each step has a **total** (from the change to the window having caught up, including the
database and Analytics' 160 ms settling delay) and a **UI** time (from the moment the page's data
started to change). "Caught up" is the UI thread idle, one frame drawn, and idle again, so every
figure includes up to one frame (about 17 ms) of waiting.

Learnt the hard way in 0.2.0:

- **An attached UI Automation client made WPF slower**, and may do the same to any UI. Once
  anything had asked for the window's automation tree, WPF re-walked its peers after every
  layout pass (for a DataGrid,
  every cell). Timings taken through `ui.ps1` are inflated. Measure with a `Stopwatch` written
  to the log, started by raw input, in a fresh process nothing has inspected.
- **Collapsing a part of the page does not switch its cost off.** A dirty element is measured
  even when an ancestor is collapsed.
- **A template's literal and a `TemplateBinding` look the same** to
  `DependencyPropertyHelper.GetValueSource` (`ParentTemplate`, not an expression), and
  `ReadLocalValue` returns nothing for either.
