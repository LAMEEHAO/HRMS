#!/usr/bin/env python3
"""List strings marked for translation that have no Chinese or Malay translation yet.

Usage: python3 scripts/i18n-missing.py [paths...]      (default: whole project)
Same rules as tests/HRMS.Tests/TranslationCatalogTests.cs:
  C#/Razor: L["..."], Loc.T("..."), Loc.For(culture, "..."), Loc.ForFormat(culture, "..."),
            ErrorMessage = "..." and [Display(Name = "...")] (translated automatically by .NET)
  JS (wwwroot/js): t('...') / t("...")   -> must be in Resources/i18n/{culture}/js/*.json
Prints a JSON skeleton of the missing keys, ready to paste into a module's file.
"""
import json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
I18N = os.path.join(ROOT, "Resources", "i18n")
CULTURES = ["zh-CN", "ms"]
CS = re.compile(r'(?:(?<![\w.])L\[\s*|\bLoc\.T\(\s*|\bLoc\.(?:For|ForFormat)\([^,()]+,\s*|\bErrorMessage\s*=\s*|\bDisplay\(\s*Name\s*=\s*)"((?:\\.|[^"\\])*)"')
JS = re.compile(r'''(?<![\w.$])t\(\s*(['"])((?:\\.|(?!\1).)*?)\1\s*[,)]''')
SKIP = {"bin", "obj", "tests", "Tools", "scratch", "node_modules", ".git", ".claude"}

def load(culture, js_only=False):
    folder = os.path.join(I18N, culture, "js" if js_only else "")
    out = {}
    for dp, _, fs in os.walk(folder):
        for f in sorted(fs):
            if f.endswith(".json"):
                with open(os.path.join(dp, f), encoding="utf-8") as fh:
                    for k, v in json.load(fh).items():
                        out.setdefault(k, v)
    return out

def unescape(s):
    return s.replace('\\"', '"').replace("\\'", "'").replace("\\n", "\n").replace("\\t", "\t").replace("\\\\", "\\")

def files(paths):
    for p in paths:
        if os.path.isfile(p):
            yield p
            continue
        for dp, dns, fs in os.walk(p):
            dns[:] = [d for d in dns if d not in SKIP]
            for f in fs:
                yield os.path.join(dp, f)

def main():
    paths = sys.argv[1:] or [ROOT]
    cat = {c: load(c) for c in CULTURES}
    jscat = {c: load(c, True) for c in CULTURES}
    missing = {}
    for f in files(paths):
        is_js = f.endswith(".js") and (os.sep + "wwwroot" + os.sep + "js" + os.sep) in (os.sep + os.path.relpath(os.path.abspath(f), ROOT))
        if not (f.endswith(".cs") or f.endswith(".cshtml") or is_js):
            continue
        text = open(f, encoding="utf-8", errors="replace").read()
        keys = [unescape(m.group(2)) for m in JS.finditer(text)] if is_js else [unescape(m.group(1)) for m in CS.finditer(text)]
        for k in keys:
            for c in CULTURES:
                if k not in (jscat if is_js else cat)[c]:
                    missing.setdefault((c, is_js), set()).add(k)
    if not missing:
        print("All marked strings are translated.")
        return 0
    for (c, is_js), keys in sorted(missing.items()):
        print(f"== {c}{' (js/)' if is_js else ''}: {len(keys)} missing")
        print(json.dumps({k: "" for k in sorted(keys)}, ensure_ascii=False, indent=2))
    return 1

if __name__ == "__main__":
    sys.exit(main())
