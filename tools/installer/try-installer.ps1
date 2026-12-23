<#
.SYNOPSIS
  Installs, updates and uninstalls Saldo for real, and checks the ledger comes through untouched.

  For a throwaway Windows (GitHub Actions) only: it uses the real %LOCALAPPDATA%\Saldo on purpose,
  because that folder is exactly what must survive. It refuses to run anywhere else.
#>
param(
    [Parameter(Mandatory)][string]$OldRelease,
    [Parameter(Mandatory)][string]$NewRelease,
    [Parameter(Mandatory)][string]$NewestRelease,
    [Parameter(Mandatory)][string]$OldVersion,
    [Parameter(Mandatory)][string]$NewVersion,
    [Parameter(Mandatory)][string]$NewestVersion
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only for a throwaway machine: this uses the real data folder.' }

$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$data = Join-Path $env:LOCALAPPDATA 'Saldo'
$database = Join-Path $data 'saldo.db'
$log = Join-Path $data 'Logs\saldo.log'
$program = Join-Path $env:LOCALAPPDATA 'JoshuaVinkhuyzen.Saldo'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Saldo.lnk'
$scratch = Join-Path $env:RUNNER_TEMP 'saldo-try'
New-Item $scratch -ItemType Directory -Force | Out-Null

function Step([string]$Text) { Write-Host "== $Text" }
function Check([bool]$Condition, [string]$Text) {
    if (-not $Condition) {
        if (Test-Path $log) { Write-Host '--- saldo.log'; Get-Content $log }
        Get-ChildItem $program -Filter *.log -Recurse -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "--- $($_.Name)"; Get-Content $_.FullName -Tail 80 }
        throw "FAILED: $Text"
    }
    Write-Host "   ok: $Text"
}
function Wait-For([scriptblock]$Condition, [int]$Seconds = 60) {
    for ($i = 0; $i -lt $Seconds * 2; $i++) { if (& $Condition) { return $true }; Start-Sleep -Milliseconds 500 }
    return $false
}
function Test-Log([string]$Text) { (Test-Path $log) -and [bool](Select-String -Path $log -SimpleMatch $Text -Quiet) }
function Get-SaldoWindow { Get-Process Saldo -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1 }
function Get-RunningVersion { $p = Get-SaldoWindow; if ($p) { $p.MainModule.FileVersionInfo.ProductVersion.Split('+')[0] } }
function Close-Saldo {
    $process = Get-SaldoWindow
    [void]$process.CloseMainWindow()
    Check ($process.WaitForExit(30000)) 'Saldo closes'
}

Step 'A ledger from the loose exe (the 0.5.0 golden database)'
New-Item $data -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $root 'src/Saldo.Core.Tests/Golden/saldo-0.5.0.db') $database
# That ledger has the check for updates switched off, which Saldo rightly respects.
python -c "import sqlite3,sys; c=sqlite3.connect(sys.argv[1]); n=c.execute('update AppSettings set Value=? where Key=?', ('True','Updates.CheckOnStart')).rowcount; c.commit(); c.close(); sys.exit(n != 1)" $database
Check ($LASTEXITCODE -eq 0) 'the check for updates is on'
$original = (Get-FileHash $database).Hash

Step "Install $OldVersion"
Start-Process (Join-Path $OldRelease 'Saldo-Setup.exe') '--silent' -Wait
Check (Test-Path (Join-Path $program 'current\Saldo.exe')) 'the program is in its own folder'
Check (Test-Path $shortcut) 'Saldo is in the Start menu'
Check (-not (Test-Path (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Saldo.lnk'))) 'nothing is put on the desktop'
Check ((Get-FileHash $database).Hash -eq $original) 'installing leaves the ledger untouched'

Step 'Start from the Start menu, with an update out'
$env:SALDO_UPDATE_FEED = $NewRelease
Start-Process $shortcut
Check (Wait-For { Get-SaldoWindow }) 'the window opens'
Check ((Get-RunningVersion) -eq $OldVersion) "it is $OldVersion"
Check (Wait-For { Test-Log "Updates: $NewVersion is downloaded" } 120) 'the update is downloaded while Saldo runs'
Check ((Get-RunningVersion) -eq $OldVersion) "it is still $OldVersion until the next start"

Step 'A second start while one is running'
Start-Process $shortcut
Start-Sleep -Seconds 8
Check ((Get-RunningVersion) -eq $OldVersion) 'the running Saldo is left alone'
Check (-not (Test-Log "Updates: installing")) 'and nothing is installed under it'
Close-Saldo
Copy-Item $database (Join-Path $scratch 'before.db')

Step 'The next start installs it'
Start-Process $shortcut
Check (Wait-For { (Get-RunningVersion) -eq $NewVersion } 120) "Saldo opens as $NewVersion"
Check (Test-Path $shortcut) 'Saldo is still in the Start menu'
Close-Saldo
Copy-Item $database (Join-Path $scratch 'after.db')
Push-Location (Join-Path $root 'tools')
dotnet run inventory.cs -- compare (Join-Path $scratch 'before.db') (Join-Path $scratch 'after.db')
$same = $LASTEXITCODE -eq 0
Pop-Location
Check $same 'every row and value of the ledger is the same after the update'

Step 'Restart now'
$env:SALDO_UPDATE_FEED = $NewestRelease
Start-Process $shortcut
Check (Wait-For { Test-Log "Updates: $NewestVersion is downloaded" } 120) 'the next update is downloaded'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$names = 'Restart now', 'Nu opnieuw starten', 'Mulai ulang sekarang'
function Find-RestartButton {
    $window = [Windows.Automation.AutomationElement]::FromHandle((Get-SaldoWindow).MainWindowHandle)
    $buttons = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    $window.FindAll([Windows.Automation.TreeScope]::Descendants, $buttons) | Where-Object { $_.Current.Name -in $names } | Select-Object -First 1
}
Check (Wait-For { Find-RestartButton } 30) 'the notice offers it'
(Find-RestartButton).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
Check (Wait-For { (Get-RunningVersion) -eq $NewestVersion } 120) "Saldo comes back as $NewestVersion"
Close-Saldo

Step 'Offline'
$env:SALDO_UPDATE_FEED = 'http://localhost:9/'
Start-Process $shortcut
Check (Wait-For { Get-SaldoWindow }) 'the window opens'
Check (Wait-For { Test-Log 'Updates: no connection' }) 'the check gives up quietly'
Close-Saldo
$last = (Get-FileHash $database).Hash

Step 'Uninstall'
Start-Process (Join-Path $program 'Update.exe') '--uninstall', '--silent' -Wait
Check (Wait-For { -not (Test-Path $shortcut) } 30) 'Saldo is gone from the Start menu'
Check (Wait-For { -not (Test-Path (Join-Path $program 'current')) } 30) 'the program is gone'
Check ((Get-FileHash $database).Hash -eq $last) 'the ledger is still there, untouched'
Write-Host "`nAll good."
