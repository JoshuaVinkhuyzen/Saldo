# Drives a running Saldo from Windows PowerShell 5.1, for checking UI changes (tools/ui-testing.md).
# Dot-source it, then:
#
#     . .\tools\ui.ps1
#     Start-App seeded            # a copy of Saldo on <scratch>\seeded, never on the real data
#     Invoke-Name 'Analytics'     # press a button by its automation name
#     Text-Of 'TotalIncomeValue'  # read a value labelled with AutomationProperties.HelpText
#     Shot ledger                 # <scratch>\shots\ledger.png, whatever is on top of the window
#     Stop-App
#
# Rules it keeps:
#   - It only ever looks at, drives and closes the copy it started (its PID is kept in a file).
#     A Saldo the user has open is not touched, and neither is %LOCALAPPDATA%\Saldo: the copy
#     runs with SALDO_DATA_DIR set to a scratch folder. Seed one with tools/seed.cs under the
#     same variable.
#   - By default nothing moves the pointer, types, or takes the foreground: buttons are pressed
#     through UI Automation patterns and screenshots are taken with PrintWindow. So it can run
#     while someone is using the computer.
#   - The functions that do use the mouse or the keyboard (Click-At, Wheel-At, Keys, Type-Text)
#     need $AllowInput = $true first, and refuse to act on a point or a focus that is not Saldo's.
#
# Keep this file ASCII: PowerShell 5.1 reads a BOM-less UTF-8 script as ANSI.
# Do not name a variable $ts, $ct, $ae or $sp in a script that uses this: PowerShell variables
# are case-insensitive, and that overwrites the ones below.

Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms,WindowsBase
Add-Type -ReferencedAssemblies System.Drawing @"
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class SaldoUi {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int d, UIntPtr e);
  // The window as it would be drawn, whatever lies on top of it (PW_RENDERFULLCONTENT).
  public static Bitmap Capture(IntPtr h) {
    RECT r; GetWindowRect(h, out r);
    var bmp = new Bitmap(Math.Max(1, r.R - r.L), Math.Max(1, r.B - r.T));
    using (var g = Graphics.FromImage(bmp)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
    return bmp;
  }
}
"@
[void][SaldoUi]::SetProcessDPIAware()

$SP = if ($env:SALDO_UI_SCRATCH) { $env:SALDO_UI_SCRATCH } else { Join-Path $env:TEMP 'saldo-ui' }
New-Item -ItemType Directory -Force $SP | Out-Null
$EXE = Join-Path $PSScriptRoot '..\src\Saldo.Desktop\bin\Debug\net10.0\Saldo.exe'
$PIDFILE = Join-Path $SP 'app.pid'
$AllowInput = $false
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$TRUEC = [System.Windows.Automation.Condition]::TrueCondition

# ---- the copy under test ---------------------------------------------------------------------

function Get-AppProc {
  if (-not (Test-Path $PIDFILE)) { return $null }
  $p = Get-Process -Id ([int](Get-Content $PIDFILE)) -ErrorAction SilentlyContinue
  if ($p -and $p.ProcessName -eq 'Saldo') { $p } else { $null }
}
function Get-App { $p = Get-AppProc; if ($p -and $p.MainWindowHandle -ne 0) { $p } else { $null } }

# Starts Saldo on <scratch>\<data> (created on first use: an empty folder gives the first-time
# setup). -Exe starts another build, e.g. the published one in dist\Saldo.
function Start-App([string]$data = 'seeded', [string]$Exe = $EXE) {
  $p = Get-App
  if (-not $p) {
    $env:SALDO_DATA_DIR = Join-Path $SP $data
    $started = Start-Process $Exe -PassThru
    Set-Content $PIDFILE $started.Id
    for ($i = 0; $i -lt 80; $i++) { Start-Sleep -Milliseconds 300; $p = Get-App; if ($p) { break } }
    Start-Sleep -Milliseconds 800
  }
  $p
}
# Closes it the way a user would. Never taskkill: a killed Saldo can leave its database half written.
function Stop-App {
  $p = Get-AppProc
  if ($p) {
    [void]$p.CloseMainWindow()
    for ($i = 0; $i -lt 40; $i++) { Start-Sleep -Milliseconds 200; if (-not (Get-AppProc)) { break } }
    if (Get-AppProc) { "still running: $($p.Id)" }
  }
}
# After Restore a backup, Saldo restarts itself as a new process: find it and follow it.
function Follow-Restart([int[]]$otherPids = @()) {
  $old = if (Test-Path $PIDFILE) { [int](Get-Content $PIDFILE) } else { 0 }
  for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 300
    $new = Get-Process Saldo -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $old -and $otherPids -notcontains $_.Id } | Sort-Object StartTime -Descending | Select-Object -First 1
    if ($new) { Set-Content $PIDFILE $new.Id; return $new }
  }
  $null
}
function Get-Root { $p = Get-App; if (-not $p) { throw 'the test copy of Saldo is not running' }; $AE::FromHandle($p.MainWindowHandle) }
function Place([int]$w = 1400, [int]$h = 1000) {
  $p = Get-App
  if ([SaldoUi]::IsIconic($p.MainWindowHandle)) { [void][SaldoUi]::ShowWindow($p.MainWindowHandle, 4) }   # show, not activate
  [void][SaldoUi]::SetWindowPos($p.MainWindowHandle, [IntPtr]::Zero, 40, 20, $w, $h, 0x0014)             # keep z-order, do not activate
  Start-Sleep -Milliseconds 500
}
function Log-Tail([string]$data = 'seeded', [int]$lines = 25) {
  $f = Join-Path $SP "$data\Logs\saldo.log"
  if (Test-Path $f) { Get-Content $f -Tail $lines } else { 'no log file' }
}

# ---- finding things ---------------------------------------------------------------------------

function Find-All([string]$name, $type = $null, $root = $null) {
  if (-not $root) { $root = Get-Root }
  $out = @()
  foreach ($e in $root.FindAll($TS::Descendants, $TRUEC)) {
    try {
      if (($e.Current.Name -eq $name -or $e.Current.AutomationId -eq $name) -and (-not $type -or $e.Current.ControlType -eq $type)) { $out += $e }
    } catch {}
  }
  ,$out
}
function Find-One([string]$name, $type = $null, $root = $null) { $r = Find-All $name $type $root; if ($r.Count -gt 0) { $r[0] } else { $null } }
# By AutomationProperties.HelpText: how value-showing text blocks are labelled.
function Find-Help([string]$help, $root = $null) {
  if (-not $root) { $root = Get-Root }
  foreach ($e in $root.FindAll($TS::Descendants, $TRUEC)) { try { if ($e.Current.HelpText -eq $help) { return $e } } catch {} }
  $null
}
function Text-Of([string]$help) { $e = Find-Help $help; if ($e) { $e.Current.Name } else { '<absent>' } }
# The newest dialog. Owned dialogs sit under the main window in the tree, not under the desktop.
function Get-Dialog {
  $d = $null
  foreach ($w in (Get-Root).FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))) { $d = $w }
  $d
}
function Dump($root = $null, [switch]$All) {
  if (-not $root) { $root = Get-Root }
  foreach ($e in $root.FindAll($TS::Descendants, $TRUEC)) {
    try {
      $c = $e.Current
      if (-not $All -and $c.IsOffscreen) { continue }
      $r = $c.BoundingRectangle
      $kind = $c.ControlType.ProgrammaticName -replace 'ControlType\.',''
      $nm = $c.Name; if ($nm.Length -gt 90) { $nm = $nm.Substring(0, 90) + '~' }
      $extra = ''
      if ($c.HelpText) { $extra += " help='$($c.HelpText)'" }
      if (-not $c.IsEnabled) { $extra += ' DISABLED' }
      try { $extra += " val='$($e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value)'" } catch {}
      try { $extra += " tog=$($e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" } catch {}
      try { if ($e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $extra += ' SEL' } } catch {}
      $rs = if ($r.IsEmpty) { 'norect' } else { '{0},{1} {2}x{3}' -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height }
      '{0} | {1} | id={2} | {3}{4}' -f $kind, $nm, $c.AutomationId, $rs, $extra
    } catch {}
  }
}
# Every text on screen, in order: for reading a page in another language.
function Texts($root = $null) {
  if (-not $root) { $root = Get-Root }
  foreach ($e in $root.FindAll($TS::Descendants, $TRUEC)) {
    try { $c = $e.Current; if (-not $c.IsOffscreen -and $c.Name -and ($c.ControlType -eq $CT::Text -or $c.ControlType -eq $CT::Button -or $c.ControlType -eq $CT::RadioButton -or $c.ControlType -eq $CT::CheckBox)) { $c.Name } } catch {}
  }
}

# ---- acting, without the mouse or the keyboard ------------------------------------------------

# Presses a Button; works where it is scrolled out of view too. (Not for toggle buttons with a
# Command, such as the Ledger's period pills: TogglePattern flips them without running it.)
function Invoke-El($el) {
  if (-not $el) { throw 'Invoke-El: element is null' }
  $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 350
}
function Invoke-Name([string]$name, [int]$Index = 0) {
  $r = Find-All $name $CT::Button
  if ($r.Count -le $Index) { throw "Invoke-Name: '$name' not found (found $($r.Count))" }
  Invoke-El $r[$Index]
}
function Set-Value($el, [string]$text) {
  if (-not $el) { throw 'Set-Value: element is null' }
  $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 300
}
function Get-Value($el) { $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
# Radio buttons, list items and pills bound to IsChecked or IsSelected.
function Select-El($el) {
  if (-not $el) { throw 'Select-El: element is null' }
  $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 400
}
function Toggle-El($el) {
  if (-not $el) { throw 'Toggle-El: element is null' }
  $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 400
}
# Picks an item of a drop-down by the start of its name, and says what ended up selected.
function Pick-Item($combo, [string]$prefix) {
  if (-not $combo) { throw 'Pick-Item: combo is null' }
  $ec = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
  $ec.Expand(); Start-Sleep -Milliseconds 400
  foreach ($i in $combo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ListItem)))) {
    if ($i.Current.Name -like "$prefix*") { $i.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 300; break }
  }
  try { $ec.Collapse() } catch {}
  Start-Sleep -Milliseconds 500
  ($combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)).Current.GetSelection() | ForEach-Object { $_.Current.Name }
}

# ---- screenshots ------------------------------------------------------------------------------

function Window-Of($el) {
  $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
  $cur = $el
  while ($cur) { try { if ($cur.Current.NativeWindowHandle -ne 0) { return $cur } } catch {}; $cur = $walker.GetParent($cur) }
  $null
}
# Saves <scratch>\shots\<file>.png: the main window, or the window an element is in, cropped to
# that element. The window need not be in front or even visible on screen.
function Shot([string]$file, $el = $null) {
  if (-not $el) { $el = Get-Root }
  $win = Window-Of $el
  $h = [IntPtr]$win.Current.NativeWindowHandle
  $bmp = [SaldoUi]::Capture($h)
  if ($el -ne $win) {
    $wr = New-Object SaldoUi+RECT; [void][SaldoUi]::GetWindowRect($h, [ref]$wr)
    $r = $el.Current.BoundingRectangle
    $crop = New-Object System.Drawing.Rectangle ([int]($r.X - $wr.L)), ([int]($r.Y - $wr.T)), ([int]$r.Width), ([int]$r.Height)
    $crop.Intersect((New-Object System.Drawing.Rectangle 0, 0, $bmp.Width, $bmp.Height))
    if ($crop.Width -gt 0 -and $crop.Height -gt 0) { $part = $bmp.Clone($crop, $bmp.PixelFormat); $bmp.Dispose(); $bmp = $part }
  }
  $path = Join-Path $SP "shots\$file.png"
  New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  $path
}

# ---- the mouse and the keyboard: only with $AllowInput = $true, and only on Saldo ---------------

# True when the point is on a window of the copy under test. A control scrolled out of view still
# reports a rectangle, and a click there would land on whatever other program is at that spot.
function On-App([int]$x, [int]$y) {
  $p = Get-AppProc; if (-not $p) { return $false }
  try { return ($AE::FromPoint((New-Object System.Windows.Point $x, $y)).Current.ProcessId -eq $p.Id) } catch { return $false }
}
function App-HasFocus { $p = Get-AppProc; try { return ($p -and $AE::FocusedElement.Current.ProcessId -eq $p.Id) } catch { return $false } }
function Front { if (-not $AllowInput) { return }; $p = Get-App; [void][SaldoUi]::ShowWindow($p.MainWindowHandle, 9); [void][SaldoUi]::SetForegroundWindow($p.MainWindowHandle); Start-Sleep -Milliseconds 250 }
function Click-At([int]$x, [int]$y, [switch]$Double) {
  if (-not $AllowInput) { throw 'Click-At: set $AllowInput = $true first (this moves the pointer)' }
  if (-not (On-App $x $y)) { throw "Click-At: $x,$y is not on Saldo" }
  [void][SaldoUi]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 80
  [SaldoUi]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [SaldoUi]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
  if ($Double) { Start-Sleep -Milliseconds 60; [SaldoUi]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [SaldoUi]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
  Start-Sleep -Milliseconds 250
}
function Click-El($el, [switch]$Double) {
  if (-not $el) { throw 'Click-El: element is null' }
  $r = $el.Current.BoundingRectangle
  if ($r.IsEmpty) { throw 'Click-El: no rect' }
  Click-At ([int]($r.X + $r.Width / 2)) ([int]($r.Y + $r.Height / 2)) -Double:$Double
}
# One event per notch, as a real wheel sends them.
function Wheel-At([int]$x, [int]$y, [int]$notches) {
  if (-not $AllowInput) { throw 'Wheel-At: set $AllowInput = $true first (this moves the pointer)' }
  if (-not (On-App $x $y)) { throw "Wheel-At: $x,$y is not on Saldo" }
  [void][SaldoUi]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 80
  $step = if ($notches -lt 0) { -120 } else { 120 }
  for ($n = 0; $n -lt [math]::Abs($notches); $n++) { [SaldoUi]::mouse_event(0x0800, 0, 0, $step, [UIntPtr]::Zero); Start-Sleep -Milliseconds 25 }
  Start-Sleep -Milliseconds 300
}
function Keys([string]$k) {
  if (-not $AllowInput) { throw 'Keys: set $AllowInput = $true first (this types into whatever has the focus)' }
  if (-not (App-HasFocus)) { throw 'Keys: Saldo does not have the focus' }
  [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 200
}
function Type-Text([string]$s) { Keys ([regex]::Replace($s, '[+^%~(){}\[\]]', { param($m) '{' + $m.Value + '}' })) }
