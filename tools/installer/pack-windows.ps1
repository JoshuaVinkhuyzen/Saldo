<#
.SYNOPSIS
  Builds Saldo's Windows installer and update package (Velopack) into dist/windows/release.

  pwsh tools/installer/pack-windows.ps1                 the version in src/Version.props
  pwsh tools/installer/pack-windows.ps1 -NoGoogleDrive  a test build, without the OAuth client

  Everything in that folder goes onto the GitHub release, beside the APK. The previous release's
  package is fetched first, so people download only what changed. See tools/README.md.
#>
param(
    [string]$Version,
    [string]$Output,
    [switch]$NoGoogleDrive,
    [switch]$NoPrevious
)

$ErrorActionPreference = 'Stop'
$repository = 'https://github.com/JoshuaVinkhuyzen/Saldo'

# Never "Saldo": Velopack installs into %LOCALAPPDATA%\<id> and removes that folder when Saldo is
# uninstalled, and %LOCALAPPDATA%\Saldo is where the ledger is. Never change it either: an
# installed Saldo only takes updates carrying its own id.
$packId = 'JoshuaVinkhuyzen.Saldo'

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $root 'src/Saldo.Desktop/Saldo.Desktop.csproj'
if (-not $Version) { $Version = ([xml](Get-Content (Join-Path $root 'src/Version.props') -Raw)).SelectSingleNode('//SaldoVersion').InnerText }
if (-not $Output) { $Output = Join-Path $root 'dist/windows/release' }
$app = Join-Path $root 'dist/windows/app'

if (-not $NoGoogleDrive -and -not $env:SALDO_GOOGLE_CLIENT_ID -and -not (Test-Path (Join-Path $root 'src/GoogleOAuth.props'))) {
    throw 'No Google OAuth client (src/GoogleOAuth.props), so this Saldo would have no Google Drive. Add it, or pass -NoGoogleDrive for a test build.'
}

# Leftovers of another version would end up in the package or on the release.
foreach ($folder in $app, $Output) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
    New-Item $folder -ItemType Directory | Out-Null
}

Push-Location $root
try {
    Invoke-Checked 'dotnet tool restore' { dotnet tool restore }

    # Separate files, not one exe: updates then carry only the files that changed, and nothing has
    # to be unpacked at start-up.
    Invoke-Checked 'dotnet publish' {
        dotnet publish $project -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -p:DebugType=None "-p:Version=$Version" -o $app
    }

    if (-not $NoPrevious) {
        # The first installer has no earlier package to compare with, and that is fine.
        dotnet vpk '[win]' download github --repoUrl $repository --channel win -o $Output
        if ($LASTEXITCODE -ne 0) { Write-Warning 'No earlier package was fetched: this release has no small update, only the full one.' }
    }

    Invoke-Checked 'vpk pack' {
        dotnet vpk '[win]' pack --packId $packId --packVersion $Version --packDir $app --mainExe Saldo.exe `
            --packTitle Saldo --packAuthors 'Joshua van Saarloos Vinkhuyzen' --icon (Join-Path $root 'src/Saldo.UI/Assets/Saldo.ico') `
            --shortcuts StartMenuRoot --runtime win-x64 --channel win --noPortable -o $Output
    }
}
finally { Pop-Location }

# What people download, under one name for every version, so a link to the latest one keeps working:
# https://github.com/JoshuaVinkhuyzen/Saldo/releases/latest/download/Saldo-Setup.exe
Move-Item (Join-Path $Output "$packId-win-Setup.exe") (Join-Path $Output 'Saldo-Setup.exe') -Force

# The earlier package was only needed to compare with; the lists for older tools aren't used.
Get-ChildItem $Output -File | Where-Object {
    ($_.Extension -eq '.nupkg' -and $_.Name -notlike "$packId-$Version-*") -or $_.Name -in 'RELEASES', 'assets.win.json'
} | Remove-Item

Write-Host "`nSaldo $Version, for the GitHub release:"
Get-ChildItem $Output -File | ForEach-Object { '  {0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
