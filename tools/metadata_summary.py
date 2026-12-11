"""Compare achievement catalogs and render the metadata workflow's reports."""

import argparse
import json
from pathlib import Path
import subprocess


def version_key(text):
    parts = tuple(map(int, text.split(".")))
    return parts + (0,) * (3 - len(parts))


def latest_version(entries):
    return max((item["Version"].strip() for item in entries.values()), key=version_key)


def catalog_changes(previous, current):
    old_ids, new_ids = previous.keys(), current.keys()
    return {
        "old_count": len(previous),
        "new_count": len(current),
        "added_count": len(new_ids - old_ids),
        "removed_count": len(old_ids - new_ids),
        "modified_count": sum(previous[key] != current[key] for key in old_ids & new_ids),
    }


def write_check_summaries(summary_path, source_path, title, result, sources):
    if summary_path:
        with summary_path.open("a", encoding="utf-8", newline="\n") as stream:
            stream.write(
                f"## {title}\n\n"
                f"- Version: {result['old_version']} → {result['new_version']}\n"
                f"- Entries: {result['old_count']} → {result['new_count']}\n"
                f"- Added / removed / modified: {result['added_count']} / "
                f"{result['removed_count']} / {result['modified_count']}\n"
                f"{sources}"
            )
    if source_path:
        with source_path.open("w", encoding="utf-8", newline="\n") as stream:
            stream.write(f"### {title}\n\n{sources}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Report staged catalog changes against the checked-out default branch.")
    parser.add_argument("metadata_dir", type=Path, help="Repository-relative catalog directory")
    args = parser.parse_args()

    print("| 游戏 | 目录版本（主干 → PR） | 条目数（主干 → PR） | 新增 | 移除 | 修改 |")
    print("| --- | --- | --- | ---: | ---: | ---: |")
    for game, prefix in (("绝区零", "Zzz"), ("星穹铁道", "Hsr"), ("原神", "Genshin")):
        path = (args.metadata_dir / f"{prefix}AchievementInfo.json").as_posix()
        base = json.loads(subprocess.check_output(["git", "show", f"HEAD:{path}"]))
        staged = json.loads(subprocess.check_output(["git", "show", f":{path}"]))
        if prefix == "Genshin":
            base_version, staged_version = base["version"], staged["version"]
            base, staged = base["items"], staged["items"]
        else:
            base_version, staged_version = latest_version(base), latest_version(staged)
        changes = catalog_changes(base, staged)
        print(
            f"| {game} | {base_version} → {staged_version} "
            f"| {changes['old_count']} → {changes['new_count']} | {changes['added_count']} "
            f"| {changes['removed_count']} | {changes['modified_count']} |"
        )
