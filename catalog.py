"""Regenerate the embedded search dictionary. Optional dependency: pypinyin 0.56.0."""
import json
from pathlib import Path
import re

from pypinyin import Style, lazy_pinyin

ROOT = Path(__file__).resolve().parent


def keys(label):
    text = re.sub(r"[^\u3400-\u9fffA-Za-z0-9]+", "", label)
    tokens = lazy_pinyin(text, style=Style.NORMAL, errors="default")
    return "".join(tokens) + " " + "".join(t[0] for t in tokens if t)


def record(name, aliases, work, shelf, folder):
    spellings = " ".join(
        keys(word) for word in aliases.split() if re.search(r"[\u3400-\u9fff]", word)
    )
    terms = " ".join([aliases, work, shelf, keys(name), keys(work), spellings])
    return {"Name": name, "Terms": terms, "Folder": folder, "Work": work}


def main():
    source = json.loads((ROOT / "catalog-source.json").read_text(encoding="utf-8"))
    people = {person["folder"]: record(**person) for person in source["people"]}
    titles = {caption: keys(caption) for caption in source["captions"]}
    if len(people) != len(source["people"]) or len(titles) != len(source["captions"]):
        raise ValueError("Duplicate folder or caption")
    data = json.dumps(
        {"People": people, "Titles": titles}, ensure_ascii=False, separators=(",", ":")
    )
    (ROOT / "catalog.json").write_text(data, encoding="utf-8")
    print(len(people), "groups,", len(titles), "captions")


if __name__ == "__main__":
    main()
