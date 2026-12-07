"""Look up UI strings in localization.json without dumping the file.

Usage:
  python lookup_i18n.py --key login.signIn campaigns.title      # by dotted path
  python lookup_i18n.py --prefix auditLogs                       # every string under a path
  python lookup_i18n.py --text "Đăng nhập" "Sign in"             # by exact vi or en value
  python lookup_i18n.py --text "audit" --contains                # substring match

Prints one line per hit: path | vi | en
"""
import argparse
import json
import pathlib
import sys


def find_localization_path() -> pathlib.Path:
    here = pathlib.Path(__file__).resolve()
    rel = pathlib.Path("frontend/src/app/core/i18n/localization.json")
    for parent in here.parents:
        candidate = parent / rel
        if candidate.exists():
            return candidate
    raise FileNotFoundError(f"Could not locate {rel} from {here}")


def walk(node, prefix=""):
    if isinstance(node, dict):
        for key, value in node.items():
            yield from walk(value, f"{prefix}.{key}" if prefix else key)
    elif isinstance(node, list):
        for i, value in enumerate(node):
            yield from walk(value, f"{prefix}[{i}]")
    else:
        yield prefix, node


def get(node, path):
    for part in path.split("."):
        if not isinstance(node, dict) or part not in node:
            return None
        node = node[part]
    return node


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--key", nargs="*", default=[])
    ap.add_argument("--prefix", nargs="*", default=[])
    ap.add_argument("--text", nargs="*", default=[])
    ap.add_argument("--contains", action="store_true", help="substring, case-insensitive")
    args = ap.parse_args()

    sys.stdout.reconfigure(encoding="utf-8")
    path = find_localization_path()
    tr = json.loads(path.read_text(encoding="utf-8"))["translations"]
    vi, en = dict(walk(tr["vi"])), dict(walk(tr["en"]))

    def line(k):
        return f"{k} | {vi.get(k, '-')} | {en.get(k, '-')}"

    seen = []
    for key in args.key:
        node = get(tr["vi"], key)
        if node is None:
            print(f"{key} | NOT FOUND")
        elif isinstance(node, dict):
            seen += [p for p in vi if p.startswith(key + ".")]
        else:
            seen.append(key)
    for prefix in args.prefix:
        seen += [p for p in vi if p == prefix or p.startswith(prefix + ".")]
    for text in args.text:
        needle = text.lower()
        if args.contains:
            hits = [p for p in vi if needle in str(vi[p]).lower() or needle in str(en.get(p, "")).lower()]
        else:
            hits = [p for p in vi if str(vi[p]) == text or str(en.get(p, "")) == text]
        if not hits:
            print(f"{text} | NOT FOUND")
        seen += hits

    for p in dict.fromkeys(seen):
        print(line(p))


if __name__ == "__main__":
    main()
