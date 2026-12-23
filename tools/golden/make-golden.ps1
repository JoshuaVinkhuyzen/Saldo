<#
Makes one golden database with a released version's own code (see src/Saldo.Core.Tests/Golden/README.md).

    .\tools\golden\make-golden.ps1 -Version 0.4.0 -Commit e1b5a0a -Symbol V040

1. Checks the release commit out in a throwaway, detached worktree under -Root.
2. Switches that version's default data folder off: Core's AppPaths throws instead of naming
   %LOCALAPPDATA%\Saldo, and the script stops if any other code in it names that folder.
3. Builds tools/golden/MakeGolden.cs against that worktree's Saldo.Core, with -Symbol defined,
   and runs it on a new file under -Root (SALDO_DATA_DIR points there too).
4. Copies the file to src/Saldo.Core.Tests/Golden/saldo-<Version>.db and removes the worktree.

Nothing of the old version's UI is built or run; only its Core.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Commit,
    [Parameter(Mandatory)] [string] $Symbol,
    [string] $Root = (Join-Path $env:TEMP 'saldo-golden')
)

# Native tools write progress to stderr, which 'Stop' would treat as a failure; exit codes are checked instead.
$ErrorActionPreference = 'Continue'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $Root $Version
$tree = Join-Path $work 'tree'
$gen = Join-Path $work 'gen'
$db = Join-Path $work "saldo-$Version.db"
$target = Join-Path $repo "src\Saldo.Core.Tests\Golden\saldo-$Version.db"

if (Test-Path $work) { throw "$work exists; remove it first (git worktree remove, then the folder)." }
New-Item -ItemType Directory -Force $gen | Out-Null

git -C $repo worktree add --detach $tree $Commit
if ($LASTEXITCODE -ne 0) { throw "git worktree add failed" }

try {
    # 2. The old version must not be able to find the real data folder.
    $paths = Join-Path $tree 'src\Saldo.Core\Data\AppPaths.cs'
    $text = Get-Content $paths -Raw
    $patched = $text.Replace(
        'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),',
        '((Func<string>)(() => throw new InvalidOperationException("Golden-fixture build: the default data folder is disabled.")))(),')
    if ($patched -eq $text) { throw "AppPaths.cs did not look as expected; read it and adapt this script." }
    Set-Content -Path $paths -Value $patched -Encoding utf8 -NoNewline

    $left = Get-ChildItem (Join-Path $tree 'src') -Recurse -Filter *.cs |
        Select-String -Pattern 'LocalApplicationData' -SimpleMatch
    if ($left) { throw "Other code still names LocalApplicationData:`n$($left -join "`n")" }

    # 3. Build the generator against that Core and run it.
    $core = Join-Path $tree 'src\Saldo.Core\Saldo.Core.csproj'
    $source = Join-Path $repo 'tools\golden\MakeGolden.cs'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <DefineConstants>`$(DefineConstants);$Symbol</DefineConstants>
    <NoWarn>`$(NoWarn);CS9113</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$core" />
    <Compile Include="$source" />
  </ItemGroup>
</Project>
"@ | Set-Content -Path (Join-Path $gen 'MakeGolden.csproj') -Encoding utf8

    $env:SALDO_DATA_DIR = $work
    dotnet run --project (Join-Path $gen 'MakeGolden.csproj') -- $db
    if ($LASTEXITCODE -ne 0) { throw "The generator failed." }

    # 4. Into the test project.
    Copy-Item $db $target -Force
    Write-Host "Copied to $target"
}
finally {
    git -C $repo worktree remove --force $tree
}
