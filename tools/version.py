"""Checks that a change to the app raised Saldo's version (CLAUDE.md, Versions).

    python tools/version.py                  against origin/main
    python tools/version.py --base <commit>  against another commit

It compares what is committed. When anything the app is built from changed, src/Version.props must be
exactly one step above the base's, and CHANGELOG.md must open with that version and say what changed.
GitHub Actions runs it on every pull request and on main (.github/workflows/version.yml).
"""
import argparse
import re
import subprocess
import sys

VERSION_FILE = "src/Version.props"
CHANGELOG = "CHANGELOG.md"


def git(*arguments):
    return subprocess.run(["git", *arguments], capture_output=True, text=True, encoding="utf-8")


def read(commit, path):
    """The file as it is in that commit, or None when it isn't there."""
    result = git("show", f"{commit}:{path}")
    return result.stdout if result.returncode == 0 else None


def version_in(text):
    match = re.search(r"<SaldoVersion>(\d+)\.(\d+)\.(\d+)</SaldoVersion>", text or "")
    return tuple(int(number) for number in match.groups()) if match else None


def written(version):
    return ".".join(str(number) for number in version)


def is_app(path):
    """Whether Saldo is built from this file: what is in src, but not the tests or notes."""
    parts = path.split("/")
    return (parts[0] == "src" and len(parts) > 1
            and not parts[1].endswith(".Tests")
            and not path.endswith((".md", ".example")))


def next_versions(version):
    major, minor, patch = version
    return [(major, minor, patch + 1), (major, minor + 1, 0), (major + 1, 0, 0)]


def newest_section(changelog):
    """The first version in the changelog, and what is written under it."""
    match = re.search(r"^## (\d+)\.(\d+)\.(\d+)\b[^\n]*\n(.*?)(?=^## |\Z)", changelog or "", re.M | re.S)
    if not match:
        return None, ""
    return tuple(int(number) for number in match.groups()[:3]), match.group(4).strip()


def problems(before, after, changed, changelog):
    """What is wrong, as sentences; empty when all is well. `before` is None where the base has no version."""
    if after is None:
        return [f"{VERSION_FILE} holds no version like 1.2.3."]

    found = []
    if before is not None:
        app = [path for path in changed if is_app(path)]
        if after == before and app:
            small, feature, redesign = (written(version) for version in next_versions(before))
            found.append(
                f"The app changed ({app[0]}{f' and {len(app) - 1} more' if len(app) > 1 else ''}) but its version "
                f"is still {written(before)}. Raise it in {VERSION_FILE}: {small} for something small, {feature} "
                f"for a bigger change to a feature, {redesign} for a redesign.")
        elif after != before and after not in next_versions(before):
            found.append(
                f"{written(after)} is not one step above {written(before)}: "
                f"it can be {', '.join(written(version) for version in next_versions(before))}.")

    newest, text = newest_section(changelog)
    if newest != after:
        found.append(f"{CHANGELOG} must open with a section for {written(after)}.")
    elif not text:
        found.append(f"{CHANGELOG} says nothing under {written(after)}.")
    return found


def main():
    parser = argparse.ArgumentParser(description="Checks that a change to the app raised Saldo's version.")
    parser.add_argument("--base", default="origin/main", help="the commit to compare with")
    base = parser.parse_args().base

    diff = git("-c", "core.quotepath=off", "diff", "--name-only", "--no-renames", base, "HEAD")
    if diff.returncode != 0:
        sys.exit(diff.stderr.strip())

    after = version_in(read("HEAD", VERSION_FILE))
    found = problems(version_in(read(base, VERSION_FILE)), after, diff.stdout.splitlines(), read("HEAD", CHANGELOG))
    if found:
        sys.exit("\n".join(found))
    print(f"Saldo {written(after)}: the version is in order.")


if __name__ == "__main__":
    main()
