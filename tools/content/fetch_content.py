"""
Fetch Quran translations (QuranEnc.com) and hadith (HadeethEnc.com) into versioned,
offline JSON files bundled with the app under DailyPrayerTime.Native/Assets/Content.

Content policy (IslamHouse / QuranEnc / HadeethEnc): text is stored exactly as received
(no edits), the source is cited, and version info is kept so the app can show it and
check for newer versions. Re-run before each release to pick up new versions.

Usage:
    python tools/content/fetch_content.py              # everything
    python tools/content/fetch_content.py quran        # Quran only
    python tools/content/fetch_content.py hadith       # hadith only
    python tools/content/fetch_content.py check        # are bundled translations current?
"""
import json
import os
import sys
import time
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "DailyPrayerTime.Native", "Assets", "Content")
UA = "DailyPrayerTimer-ContentFetcher/1.0"
WORKERS = 4
DELAY = 0.15  # seconds between requests per worker

# App UI language -> QuranEnc translation key.
QURAN_TRANSLATIONS = {
    "bn": "bengali_rwwad",
    "en": "english_saheeh",
    "hi": "hindi_omari",
    "id": "indonesian_affairs",
    "ml": "malayalam_kunhi",
    "ta": "tamil_omar",
    "te": "telugu_muhammad",
}

# Hadith: full library in these languages; dhikr/dua subset in the others.
HADITH_FULL_LANGS = ["ar", "bn", "en"]
HADITH_DHIKR_LANGS = ["hi", "id", "ml", "ta", "te"]
# Category roots whose subtree is treated as "Adhkar & Duas" in the app.
DHIKR_ROOT_CATEGORIES = {"268", "465"}  # supplication & remembrance; adhkar of salah


def get_json(url, retries=4):
    for attempt in range(retries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept": "application/json"})
            with urllib.request.urlopen(req, timeout=60) as r:
                data = json.loads(r.read().decode("utf-8"))
            time.sleep(DELAY)
            return data
        except Exception as ex:  # network hiccup: back off and retry
            if attempt == retries - 1:
                raise RuntimeError(f"GET {url} failed: {ex}") from ex
            time.sleep(2 ** attempt)


def write_json(rel_path, obj):
    path = os.path.join(OUT, rel_path)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(obj, f, ensure_ascii=False, separators=(",", ":"))
    print(f"  wrote {rel_path} ({os.path.getsize(path) / 1024:.0f} KB)")


def now_iso():
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


# ---------------------------------------------------------------- Quran

def fetch_quran():
    print("Quran (QuranEnc.com)")
    all_tr = get_json("https://quranenc.com/api/v1/translations/list")["translations"]
    by_key = {t["key"]: t for t in all_tr}

    manifest = {"source": "QuranEnc.com", "source_url": "https://quranenc.com", "fetched": now_iso(), "translations": []}
    arabic = None

    for lang, key in QURAN_TRANSLATIONS.items():
        info = by_key.get(key)
        if info is None:
            print(f"  ! {key} not listed, skipped")
            continue
        print(f"  {key} v{info['version']}")
        with ThreadPoolExecutor(WORKERS) as pool:
            suras = list(pool.map(
                lambda s: get_json(f"https://quranenc.com/api/v1/translation/sura/{key}/{s}")["result"],
                range(1, 115)))

        # Arabic Uthmani text comes with every translation; keep it once.
        if arabic is None:
            arabic = [[a["arabic_text"] for a in sura] for sura in suras]

        write_json(f"quran/{key}.json", {
            "key": key,
            "language": lang,
            "title": info["title"],
            "description": info.get("description", ""),
            "version": info["version"],
            "last_update": info["last_update"],
            "source": "QuranEnc.com",
            "url": f"https://quranenc.com/en/browse/{key}",
            "fetched": now_iso(),
            # suras[s-1][a-1] = [translation, footnotes]
            "suras": [[[a["translation"], a.get("footnotes") or ""] for a in sura] for sura in suras],
        })
        manifest["translations"].append({
            "language": lang, "key": key, "title": info["title"], "version": info["version"],
        })

    write_json("quran/arabic.json", {
        "source": "QuranEnc.com (Uthmani script, Hafs)",
        "url": "https://quranenc.com",
        "fetched": now_iso(),
        "suras": arabic,
    })

    # Surah names for every app language (ar is native Arabic).
    names = {}
    for lang in ["ar", "en", "bn", "hi", "id", "ml", "ta", "te"]:
        try:
            res = get_json(f"https://quranenc.com/api/v1/translations/sowar_names?iso_code={lang}")
            names[lang] = res
        except Exception as ex:
            print(f"  ! sura names {lang}: {ex}")
    manifest["sura_names"] = names
    write_json("quran/manifest.json", manifest)


# ---------------------------------------------------------------- Hadith

def fetch_categories(lang):
    return get_json(f"https://hadeethenc.com/api/v1/categories/list/?language={lang}")


def subtree_ids(categories, roots):
    children = {}
    for c in categories:
        children.setdefault(str(c.get("parent_id") or ""), []).append(str(c["id"]))
    result, stack = set(), list(roots)
    while stack:
        cid = stack.pop()
        if cid in result:
            continue
        result.add(cid)
        stack.extend(children.get(cid, []))
    return result


def list_ids(lang, category_id):
    ids, page = [], 1
    while True:
        res = get_json(f"https://hadeethenc.com/api/v1/hadeeths/list/?language={lang}"
                       f"&category_id={category_id}&page={page}&per_page=100")
        ids.extend(str(h["id"]) for h in res.get("data", []))
        meta = res.get("meta", {})
        if int(meta.get("current_page", 1)) >= int(meta.get("last_page", 1)):
            return ids
        page += 1


def fetch_hadith_lang(lang, dhikr_only):
    print(f"  hadith [{lang}]{' (adhkar subset)' if dhikr_only else ''}")
    categories = fetch_categories(lang)
    dhikr_ids = subtree_ids(categories, DHIKR_ROOT_CATEGORIES)
    wanted = dhikr_ids if dhikr_only else {str(c["id"]) for c in categories}

    with ThreadPoolExecutor(WORKERS) as pool:
        id_lists = list(pool.map(lambda c: list_ids(lang, c), sorted(wanted)))
    hadith_ids = sorted({i for lst in id_lists for i in lst}, key=int)
    print(f"    {len(hadith_ids)} hadith in {len(wanted)} categories")

    def detail(hid):
        d = get_json(f"https://hadeethenc.com/api/v1/hadeeths/one/?language={lang}&id={hid}")
        if not isinstance(d, dict) or "hadeeth" not in d:
            return None
        return {
            "id": str(d["id"]),
            "title": d.get("title", ""),
            "hadeeth": d.get("hadeeth", ""),
            "attribution": d.get("attribution", ""),
            "grade": d.get("grade", ""),
            "explanation": d.get("explanation", ""),
            "hints": [h.strip() for h in (d.get("hints") or [])],
            "categories": [str(c) for c in d.get("categories", [])],
            "hadeeth_ar": d.get("hadeeth_ar", ""),
        }

    with ThreadPoolExecutor(WORKERS) as pool:
        items = [h for h in pool.map(detail, hadith_ids) if h]

    write_json(f"hadith/{lang}.json", {
        "language": lang,
        "source": "HadeethEnc.com",
        "url": "https://hadeethenc.com",
        "fetched": now_iso(),
        "scope": "adhkar" if dhikr_only else "full",
        "dhikr_categories": sorted(dhikr_ids, key=int),
        "categories": [{"id": str(c["id"]), "title": c["title"], "parent_id": str(c.get("parent_id") or ""),
                        "count": int(c.get("hadeeths_count") or 0)} for c in categories if str(c["id"]) in wanted],
        "hadeeths": items,
    })


def fetch_hadith():
    print("Hadith (HadeethEnc.com)")
    for lang in HADITH_FULL_LANGS:
        fetch_hadith_lang(lang, dhikr_only=False)
    for lang in HADITH_DHIKR_LANGS:
        fetch_hadith_lang(lang, dhikr_only=True)


def check_versions():
    """Report bundled Quran translations that are older than the QuranEnc.com release."""
    all_tr = {t["key"]: t for t in get_json("https://quranenc.com/api/v1/translations/list")["translations"]}
    outdated = 0
    for key in QURAN_TRANSLATIONS.values():
        path = os.path.join(OUT, "quran", f"{key}.json")
        if not os.path.exists(path):
            print(f"  {key}: not bundled")
            outdated += 1
            continue
        with open(path, encoding="utf-8") as f:
            bundled = json.load(f)["version"]
        latest = all_tr.get(key, {}).get("version", "?")
        flag = "OK" if bundled == latest else "UPDATE"
        if flag == "UPDATE":
            outdated += 1
        print(f"  {key}: bundled v{bundled}, latest v{latest}  [{flag}]")
    return outdated


if __name__ == "__main__":
    if sys.argv[1:] == ["check"]:
        sys.exit(1 if check_versions() else 0)
    parts = set(sys.argv[1:]) or {"quran", "hadith"}
    if "quran" in parts:
        fetch_quran()
    if "hadith" in parts:
        fetch_hadith()
    print("done")
