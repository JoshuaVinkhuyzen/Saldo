"""
Lists Saldo's translatable English texts and checks a language file against them.

    python tools/strings.py                 # report for every language file
    python tools/strings.py nl --missing    # print the untranslated texts as JSON, ready to fill in

English text is the key (see src/Saldo.Presentation/Localization/Loc.cs). The texts are collected from
Saldo.UI (the views) and Saldo.Presentation (the view models, the guides, Loc itself):
  - XAML (.axaml): every {l:T ...} markup extension, quoted ('...') or not, the element form
    <l:T Key="..." />, and CommandParameter literals that are translated where they are used;
  - C#: Loc.T("..."), Loc.F("...", ...) and Loc.Plural(n, "...", "...");
  - Saldo.Core: what it tells the user when something cannot be done. Core raises a
    UserErrorException whose key is the English sentence, and the app shows Loc.F(key, args);
    so every such key is collected here (see user_error_keys);
  - the catalogues whose English is translated where it is shown: the guides (Services/Guides.cs),
    Getting started's choices, the theme choices, the starter categories of a new ledger, language
    names, sidebar labels, enum names, the format and rate validation messages and month
    abbreviations.
"""
import json
import os
import re
import sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src')
UI = os.path.join(ROOT, 'Saldo.UI')
PRESENTATION = os.path.join(ROOT, 'Saldo.Presentation')
LOCALIZATION = os.path.join(PRESENTATION, 'Localization')

# Avalonia: Text="{l:T Add entry}", Text="{l:T 'Yes, delete'}", and <l:T Key="..." />.
AXAML_T = re.compile(r"\{l:T\s+(?:'([^']*)'|([^}']*))\}")
AXAML_T_ELEMENT = re.compile(r'<l:T\s+Key="([^"]*)"')
CS_STRING = r'"((?:[^"\\]|\\.)*)"'
CS_CALL = re.compile(r'Loc\.(?:T|F)\(\s*' + CS_STRING)
# The count may be an expression with commas of its own: skip to the first two string literals.
CS_PLURAL = re.compile(r'Loc\.Plural\([^";]*?' + CS_STRING + r'\s*,\s*' + CS_STRING)
ENTITIES = {'&amp;': '&', '&lt;': '<', '&gt;': '>', '&quot;': '"', '&apos;': "'", '&#8212;': '—'}


def unescape_xml(text):
    for entity, char in ENTITIES.items():
        text = text.replace(entity, char)
    return text


def unescape_cs(text):
    return text.encode('utf-8').decode('unicode_escape').encode('latin-1').decode('utf-8')


def interesting(text):
    # Letters, and not an icon glyph, a number or a format-only string.
    return re.search(r'[A-Za-z]{2}', text) is not None and not text.startswith('&#x')


def user_error_keys(text):
    """The key of every UserErrorException raised in a C# source: the string literals of its
    first argument, which can be a choice between two ("a ? "X" : "Y")."""
    keys = []
    for match in re.finditer(r'UserErrorException\(', text):
        i, depth = match.end(), 1
        while i < len(text) and depth > 0:
            char = text[i]
            if char == '"':
                j = i + 1
                while j < len(text) and text[j] != '"':
                    j += 2 if text[j] == '\\' else 1
                if depth == 1:
                    keys.append(unescape_cs(text[i + 1:j]))
                i = j + 1
                continue
            if char == '(':
                depth += 1
            elif char == ')':
                depth -= 1
            elif char == ',' and depth == 1:
                break
            i += 1
    return keys


def files(folder, extension):
    for directory, subdirectories, names in os.walk(folder):
        subdirectories[:] = [d for d in subdirectories if d not in ('bin', 'obj')]
        for name in names:
            if name.endswith(extension):
                yield os.path.join(directory, name)


def collect():
    keys = set()
    for path in files(UI, '.axaml'):
        text = open(path, encoding='utf-8-sig').read()
        for match in AXAML_T.finditer(text):
            keys.add(unescape_xml((match.group(1) if match.group(1) is not None else match.group(2)).strip()))
        for match in AXAML_T_ELEMENT.finditer(text):
            keys.add(unescape_xml(match.group(1)))
        # A command's English argument that is translated where it is used (ShowComingSoon).
        for match in re.finditer(r'CommandParameter="([^"{][^"]*)"', text):
            if interesting(match.group(1)):
                keys.add(unescape_xml(match.group(1)))

    for path in [*files(UI, '.cs'), *files(PRESENTATION, '.cs')]:
        text = open(path, encoding='utf-8-sig').read()
        for match in CS_CALL.finditer(text):
            keys.add(unescape_cs(match.group(1)))
        for match in CS_PLURAL.finditer(text):
            keys.add(unescape_cs(match.group(1)))
            keys.add(unescape_cs(match.group(2)))

    # Catalogues translated where they are shown.
    guides = open(os.path.join(PRESENTATION, 'Services', 'Guides.cs'), encoding='utf-8').read()
    # A title, a body and, where the body speaks of a mouse, the same in a finger's words.
    for match in re.finditer(r'new\("[^"]+",\s*' + CS_STRING + r',\s*' + CS_STRING + r'(?:,\s*' + CS_STRING + r')?', guides):
        keys.update(unescape_cs(g) for g in match.groups() if g is not None)

    chooser = open(os.path.join(PRESENTATION, 'ViewModels', 'GuideChooserViewModel.cs'), encoding='utf-8').read()
    for match in re.finditer(r'new\((?:"[^"]+"|SetupKey),\s*' + CS_STRING + r',\s*' + CS_STRING, chooser):
        keys.update(unescape_cs(g) for g in match.groups())

    welcome = open(os.path.join(PRESENTATION, 'ViewModels', 'WelcomeViewModel.cs'), encoding='utf-8').read()
    for match in re.finditer(r'new\(AppTheme\.\w+,\s*' + CS_STRING + r',\s*' + CS_STRING, welcome):
        keys.update(unescape_cs(g) for g in match.groups())

    loc = open(os.path.join(LOCALIZATION, 'Loc.cs'), encoding='utf-8').read()
    for match in re.finditer(r'new\("[^"]+",\s*"[^"]*",\s*' + CS_STRING, loc):
        keys.add(unescape_cs(match.group(1)))

    settings = open(os.path.join(PRESENTATION, 'ViewModels', 'SettingsViewModel.cs'), encoding='utf-8').read()
    keys.update(unescape_cs(m) for m in re.findall(r'new\((?:true|false|"[^"]*"|string\.Empty|DayOfWeek\.\w+),\s*' + CS_STRING + r'\)', settings))

    main = open(os.path.join(PRESENTATION, 'ViewModels', 'MainViewModel.cs'), encoding='utf-8').read()
    keys.update(re.findall(r'new NavItem\("([^"]+)"', main))

    validation = open(os.path.join(ROOT, 'Saldo.Core', 'Services', 'FormatSettingsService.cs'), encoding='utf-8-sig').read()
    keys.update(unescape_cs(m) for m in re.findall(r'return ' + CS_STRING + ';', validation))

    # The rate checks hand back a sentence or null, the same way.
    projector = open(os.path.join(ROOT, 'Saldo.Core', 'Services', 'PortfolioProjector.cs'), encoding='utf-8-sig').read()
    keys.update(unescape_cs(m) for m in re.findall(r'(?:return|\?)\s*' + CS_STRING + r'\s*(?:;|:)', projector))

    # So does the passphrase rule of the cloud backup (0.5.0).
    cloud_key = open(os.path.join(ROOT, 'Saldo.Core', 'Cloud', 'CloudKey.cs'), encoding='utf-8-sig').read()
    keys.update(unescape_cs(m) for m in re.findall(r'\?\s*' + CS_STRING + r'\s*:', cloud_key))

    # What Core tells the user: UserErrorException keys, the messages kept as constants, and the
    # sentences handed to helpers that raise one.
    for path in files(os.path.join(ROOT, 'Saldo.Core'), '.cs'):
        text = open(path, encoding='utf-8-sig').read()
        keys.update(user_error_keys(text))
        keys.update(unescape_cs(m) for m in re.findall(r'const string \w+Message\s*=\s*' + CS_STRING, text))
        keys.update(unescape_cs(m) for m in re.findall(r'OrThrow\w*\(\s*\w+,\s*' + CS_STRING, text))
        # What the import's preview says about a row (0.5.0): an ImportNote's key, as an error's.
        keys.update(unescape_cs(m) for m in re.findall(r'ImportNote\(\s*' + CS_STRING, text))

    # The mapping step's "what is missing" sentences, handed back as keys.
    mapping = open(os.path.join(ROOT, 'Saldo.Core', 'Transfer', 'ColumnMapping.cs'), encoding='utf-8-sig').read()
    keys.update(unescape_cs(m) for m in re.findall(r'return ' + CS_STRING + ';', mapping))

    # The categories a new ledger can start with (WelcomeViewModel.Starters), subcategories included.
    starters = re.search(r'Starters\s*=\s*\[(.*?)\n    \];', welcome, re.S)
    if starters:
        keys.update(unescape_cs(m) for m in re.findall(CS_STRING, starters.group(1)))

    keys.update(['Income', 'Expense', 'Day', 'Week', 'Month', 'Quarter', 'Year'])
    keys.update(['{0}, per week', '{0}, per month', '{0}, per quarter', '{0}, per year'])
    keys.update(['Done', 'Lifetime', 'Custom', 'TOTAL'])
    keys.update(['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'])
    return {k for k in keys if interesting(k)}


def main():
    keys = collect()
    languages = [n[len('Strings.'):-len('.json')] for n in os.listdir(LOCALIZATION) if n.startswith('Strings.')]
    wanted = [a for a in sys.argv[1:] if not a.startswith('--')] or languages
    for tag in wanted:
        path = os.path.join(LOCALIZATION, f'Strings.{tag}.json')
        have = json.load(open(path, encoding='utf-8')) if os.path.exists(path) else {}
        missing = sorted(k for k in keys if not have.get(k))
        orphaned = sorted(k for k in have if k not in keys)
        if '--missing' in sys.argv:
            json.dump({k: '' for k in missing}, sys.stdout, ensure_ascii=False, indent=2)
            print()
            continue
        print(f'{tag}: {len(keys) - len(missing)} of {len(keys)} translated, {len(missing)} missing, {len(orphaned)} orphaned')
        for k in missing[:40]:
            print('  missing: ', k)
        for k in orphaned[:40]:
            print('  orphaned:', k)


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    main()
