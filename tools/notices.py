"""
Writes THIRD-PARTY-NOTICES.txt: every library and font that ships inside Saldo, with its licence.

    dotnet restore src/Saldo.Desktop -r win-x64
    dotnet restore src/Saldo.Android
    python tools/notices.py

Run it after adding, removing or updating a package (ThirdPartyNoticesTests fails when one is
missing). It reads what the two restores resolved (obj/project.assets.json) and each package's own
licence from the NuGet cache, so nothing is downloaded. A licence it does not know stops it: check
that the licence fits the GPL 3.0 (docs/plans.md, "The licence") and add it to LICENCES.
"""
import glob
import json
import os
import re
import sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
HEADS = ('Saldo.Desktop', 'Saldo.Android')
# Licences that fit the GPL 3.0, as packages name them.
LICENCES = {'MIT', 'Apache-2.0', 'MIT AND Apache-2.0'}
# Packages that carry a licence file instead of a name, or no licence at all.
BY_NAME = {
    'Avalonia.Angle.Windows.Natives': 'BSD-3-Clause (ANGLE)',
    'SQLitePCLRaw.lib.e_sqlite3': 'SQLite: public domain; its build scripts: Apache-2.0',
}
GOOGLE_PLAY = 'MIT (the .NET binding) and Android Software Development Kit License (Google\'s library)'
# Never in a build of Saldo: tools for building, and the native parts for other systems.
LEFT_OUT = re.compile(r'NativeAssets\.(Linux|macOS|WebAssembly)|^Xamarin\.Build\.Download$')
RULE = '=' * 78


def read(path):
    with open(path, encoding='utf-8-sig', errors='replace') as file:
        return file.read().replace('\r\n', '\n').strip('\n')


def packages():
    """(name, version) -> its folder, for each package that puts something in a build."""
    found = {}
    for head in HEADS:
        path = os.path.join(ROOT, 'src', head, 'obj', 'project.assets.json')
        if not os.path.exists(path):
            sys.exit(f'Restore src/{head} first (see the top of this file).')
        with open(path, encoding='utf-8') as file:
            assets = json.load(file)
        folders = list(assets['packageFolders'])
        for target in assets['targets'].values():
            for key, value in target.items():
                name, version = key.split('/')
                ships = any(not asset.endswith('_._')
                            for kind in ('runtime', 'native', 'runtimeTargets')
                            for asset in value.get(kind, {}))
                if value.get('type') != 'package' or not ships or LEFT_OUT.search(name):
                    continue
                for folder in folders:
                    path = os.path.join(folder, name.lower(), version.lower())
                    if os.path.isdir(path):
                        found[name, version] = path
    return found


def tag(nuspec, name):
    match = re.search(rf'<{name}[^>]*>(.*?)</{name}>', nuspec, re.S)
    return match[1].strip() if match else ''


def licence_of(name, nuspec):
    if name in BY_NAME:
        return BY_NAME[name]
    if name.startswith('Xamarin.GooglePlayServices.'):
        return GOOGLE_PLAY
    licence = tag(nuspec, 'license')
    if licence not in LICENCES:
        sys.exit(f'{name}: "{licence}" is not a licence this script knows. Check that it fits the GPL 3.0 first.')
    return licence


def file_in(folder, pattern):
    matches = sorted(glob.glob(os.path.join(folder, pattern)))
    if not matches:
        sys.exit(f'{pattern} is missing from {folder}.')
    return read(matches[0])


def newest(pattern):
    """The newest version of a runtime pack: .NET's own notices."""
    homes = [os.path.expanduser('~/.nuget/packages'), os.path.expanduser('~/.dotnet/packs'),
             r'C:\Program Files\dotnet\packs']
    folders = [path for home in homes for path in glob.glob(os.path.join(home, pattern))]
    if not folders:
        sys.exit(f'{pattern} was not found: restore or install it first.')
    return max(folders, key=lambda path: [int(part) for part in re.findall(r'\d+', os.path.basename(path))])


def main():
    found = packages()
    by_name = {name: path for (name, _), path in found.items()}
    rows = []
    for (name, version), path in sorted(found.items(), key=lambda item: item[0][0].lower()):
        nuspec = file_in(path, '*.nuspec')
        rows.append(f'{name} {version}\n    {licence_of(name, nuspec)}\n    {tag(nuspec, "copyright") or "By " + tag(nuspec, "authors")}')

    windows = newest('microsoft.netcore.app.runtime.win-x64/*')
    android = newest('Microsoft.Android.Ref.*/*')
    skia = by_name['SkiaSharp.NativeAssets.Win32']
    sections = [
        ('Open Sans (SIL Open Font License 1.1)', read(os.path.join(ROOT, 'src', 'Saldo.UI', 'Assets', 'Fonts', 'OpenSans-OFL.txt'))),
        ('The MIT License, for every library above marked MIT', file_in(windows, 'LICENSE.TXT')),
        ('The Apache License 2.0, for every library above marked Apache-2.0', file_in(by_name['Xamarin.KotlinX.Coroutines.Core'], 'THIRD-PARTY-NOTICES.txt')),
        ('ANGLE (BSD-3-Clause)', file_in(by_name['Avalonia.Angle.Windows.Natives'], 'LICENSE')),
        ('Google Play services (Android Software Development Kit License)', file_in(by_name['Xamarin.GooglePlayServices.Auth'], 'THIRD-PARTY-NOTICES.txt')),
        ('CommunityToolkit.Mvvm: its own notices', file_in(by_name['CommunityToolkit.Mvvm'], 'ThirdPartyNotices.txt')),
        ('SkiaSharp and HarfBuzzSharp: their own notices', file_in(skia, 'THIRD-PARTY-NOTICES.txt')),
        ('.NET: its own notices', file_in(windows, 'THIRD-PARTY-NOTICES.TXT')),
        ('.NET for Android: its own notices', file_in(android, 'THIRD-PARTY-NOTICES.TXT')),
    ]

    parts = [
        'Third-party software in Saldo\n\nSaldo itself is under the GNU General Public License 3.0 (see LICENSE and NOTICE.md). '
        'The font and the libraries below ship inside it, each under its own licence. '
        'Not every one is in every version: some are only in the Windows app or only in the Android app.\n\n'
        'Written by tools/notices.py; do not edit by hand.',
        'Open Sans\n    SIL Open Font License 1.1\n    Copyright 2020 The Open Sans Project Authors (https://github.com/googlefonts/opensans)',
        '.NET\n    MIT; the runtime inside the Windows app: .NET Library License (https://dotnet.microsoft.com/dotnet_library_license.htm)\n'
        '    Copyright (c) .NET Foundation and Contributors',
        *rows,
    ]
    for title, text in sections:
        parts.append(f'{RULE}\n{title}\n{RULE}')
        parts.append(text)

    with open(os.path.join(ROOT, 'THIRD-PARTY-NOTICES.txt'), 'w', encoding='utf-8', newline='\n') as file:
        file.write('\n\n'.join(parts) + '\n')
    print(f'THIRD-PARTY-NOTICES.txt: {len(rows)} packages, {len(sections)} licence texts.')


if __name__ == '__main__':
    main()
