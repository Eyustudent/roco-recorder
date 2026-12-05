"""Build the compendium@1 data package from the official Roco Kingdom compendium JSON.

Source: https://static.gamecenter.qq.com/xgame/roco-kingdom/compendium/d.json
Usage:
  python tools/build_compendium.py --source artifacts/t12/source/d.json \
      --out src/RocoRecorder.App/data --icons
"""
from __future__ import annotations

import argparse
import io
import json
import re
import time
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

BASE_URL = "https://static.gamecenter.qq.com/xgame/roco-kingdom/compendium/"
SITE = "https://static.gamecenter.qq.com/xgame/roco-kingdom/compendium/"
SNAPSHOT = "2026-12-05"
GAME_PATCH = "official-2026-12-05"
BUCKET_METHOD = {
    "s": "精灵技能",
    "b": "血脉技能",
    "t": "技能石",
}


def clean(value) -> str | None:
    if value is None:
        return None
    text = str(value).strip()
    return text or None


def to_int(value) -> int | None:
    text = clean(value)
    if text is None:
        return None
    if re.fullmatch(r"-?\d+", text):
        return int(text)
    return None


def dex_no(value) -> int | None:
    text = clean(value) or ""
    match = re.search(r"(\d+)", text)
    return int(match.group(1)) if match else None


def icon_url(relative: str) -> str:
    return BASE_URL + urllib.parse.quote(relative, safe="/?=&")


def download_icon(job: tuple[int, str, Path], size: int) -> tuple[int, bool, str]:
    spirit_id, relative, icons_dir = job
    target = icons_dir / f"{spirit_id}.png"
    if target.exists():
        return spirit_id, True, "cached"
    try:
        from PIL import Image

        last_error: Exception | None = None
        data = b""
        for attempt in range(4):
            try:
                req = urllib.request.Request(icon_url(relative), headers={"User-Agent": "Mozilla/5.0"})
                with urllib.request.urlopen(req, timeout=30) as response:
                    data = response.read()
                last_error = None
                break
            except Exception as exc:  # noqa: BLE001 - retry transient TLS/network errors
                last_error = exc
                time.sleep(1.0 + attempt)
        if last_error is not None:
            raise last_error

        image = Image.open(io.BytesIO(data)).convert("RGBA")
        image.thumbnail((size, size), Image.LANCZOS)
        canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        canvas.paste(image, ((size - image.width) // 2, (size - image.height) // 2), image)
        canvas.save(target, "PNG", optimize=True)
        return spirit_id, True, "ok"
    except Exception as exc:  # noqa: BLE001 - best effort, report per icon
        return spirit_id, False, f"{type(exc).__name__}: {exc}"


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--icons", action="store_true")
    parser.add_argument("--icon-size", type=int, default=256)
    args = parser.parse_args()

    raw = json.loads(Path(args.source).read_text(encoding="utf-8"))
    details: dict[str, dict] = raw["d"]
    list_rows: list[dict] = raw["l"]
    details_by_id = {int(k): v for k, v in details.items()}
    list_ids = [int(row["i"]) for row in list_rows]

    # Build the skill table once; learnsets reference it by id.
    skill_ids: dict[tuple, str] = {}
    skills: list[dict] = []
    learnsets: list[dict] = []
    for spirit_id in sorted(details_by_id):
        detail = details_by_id[spirit_id]
        for bucket, entries in (detail.get("sk") or {}).items():
            method = BUCKET_METHOD.get(bucket, bucket)
            for entry in entries:
                name = clean(entry.get("nm"))
                if not name:
                    continue
                key = (
                    name,
                    clean(entry.get("tp")),
                    clean(entry.get("el")),
                    to_int(entry.get("ec")),
                    to_int(entry.get("pw")),
                    clean(entry.get("ef")),
                )
                skill_id = skill_ids.get(key)
                if skill_id is None:
                    skill_id = f"skill-{len(skills) + 1:04d}"
                    skill_ids[key] = skill_id
                    skills.append(
                        {
                            "id": skill_id,
                            "name": name,
                            "type": key[2],
                            "category": key[1],
                            "power": key[4],
                            "cost": key[3],
                            "accuracy": None,
                            "target": None,
                            "text": key[5],
                            "tags": [],
                        }
                    )
                learnsets.append(
                    {
                        "spirit": f"spirit-{spirit_id}",
                        "skill": skill_id,
                        "method": method,
                        "level": to_int(entry.get("lv")),
                    }
                )

    icons_dir = Path(args.out) / "icons"
    if args.icons:
        icons_dir.mkdir(parents=True, exist_ok=True)
    downloaded: dict[int, bool] = {}

    if args.icons:
        jobs = []
        for spirit_id, detail in details_by_id.items():
            relative = clean(detail.get("img"))
            if relative:
                jobs.append((spirit_id, relative, icons_dir))
        failures = 0
        with ThreadPoolExecutor(max_workers=12) as pool:
            futures = [pool.submit(download_icon, job, args.icon_size) for job in jobs]
            for future in as_completed(futures):
                spirit_id, ok, message = future.result()
                downloaded[spirit_id] = ok
                if not ok:
                    failures += 1
                    print(f"icon failed: {spirit_id} {message}")
        print(f"icons: {len(jobs) - failures}/{len(jobs)} ok")

    spirits: list[dict] = []
    for spirit_id in sorted(details_by_id):
        detail = details_by_id[spirit_id]
        name = clean(detail.get("fn")) or clean(detail.get("nm"))
        if not name:
            continue
        types = [value for key in ("e", "e2") if (value := clean(detail.get(key)))]
        stats = {
            "hp": to_int(detail.get("hp")) or 0,
            "atk": to_int(detail.get("atk")) or 0,
            "spa": to_int(detail.get("matk")) or 0,
            "def": to_int(detail.get("df")) or 0,
            "spd": to_int(detail.get("mdf")) or 0,
            "spe": to_int(detail.get("spd")) or 0,
        }
        ability_name = clean(detail.get("tn"))
        abilities = (
            [{"name": ability_name, "text": clean(detail.get("te"))}] if ability_name else []
        )
        evolution = detail.get("evo") or []
        chain = []
        for item in evolution:
            item_id = to_int(item.get("i"))
            if item_id and item_id not in chain:
                chain.append(item_id)
        position = chain.index(spirit_id) if spirit_id in chain else -1
        evolution_from = f"spirit-{chain[position - 1]}" if position > 0 else None
        evolution_to = f"spirit-{chain[position + 1]}" if 0 <= position < len(chain) - 1 else None
        forms = detail.get("forms") or []
        group = []
        for item in forms:
            item_id = to_int(item.get("i"))
            if item_id and item_id not in group:
                group.append(item_id)
        if spirit_id not in group:
            group.append(spirit_id)
        group.sort()
        species_id = group[0]
        variants = [
            {
                "id": f"spirit-{item_id}",
                "name": clean(details_by_id.get(item_id, {}).get("fn"))
                or clean(details_by_id.get(item_id, {}).get("nm")),
                "formName": clean(details_by_id.get(item_id, {}).get("f")),
                "assets": (
                    {"icon": f"icons/{item_id}.png", "portrait": None}
                    if downloaded.get(item_id)
                    else None
                ),
            }
            for item_id in group
            if item_id != spirit_id and item_id in details_by_id
        ]
        spirits.append(
            {
                "id": f"spirit-{spirit_id}",
                "dexNo": dex_no(detail.get("n")),
                "name": name,
                "nameEn": None,
                "baseName": clean(detail.get("nm")),
                "formName": clean(detail.get("f")),
                "aliases": [],
                "types": types,
                "stats": stats,
                "abilities": abilities,
                "evolution": {"from": evolution_from, "to": evolution_to},
                "evolutionChain": [f"spirit-{item}" for item in chain],
                "speciesId": f"spirit-{species_id}",
                "variants": variants,
                "height": clean(detail.get("h")),
                "weight": clean(detail.get("w")),
                "description": clean(detail.get("desc")),
                "assets": (
                    {"icon": f"icons/{spirit_id}.png", "portrait": None}
                    if downloaded.get(spirit_id)
                    else None
                ),
                "order": list_ids.index(spirit_id) if spirit_id in list_ids else 10000 + spirit_id,
            }
        )

    package = {
        "schema": "compendium@1",
        "gamePatch": GAME_PATCH,
        "source": {"site": SITE, "snapshotDate": SNAPSHOT},
        "spirits": spirits,
        "skills": skills,
        "learnsets": learnsets,
        "typeChart": {},
    }
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    (out / "compendium.json").write_text(
        json.dumps(package, ensure_ascii=False, separators=(",", ":")), encoding="utf-8"
    )
    print(
        f"wrote {out / 'compendium.json'}: spirits={len(spirits)} skills={len(skills)} "
        f"learnsets={len(learnsets)} bytes={(out / 'compendium.json').stat().st_size}"
    )


if __name__ == "__main__":
    main()
