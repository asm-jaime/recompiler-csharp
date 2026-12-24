from pathlib import Path
import re


root = Path(__file__).resolve().parents[1]


def write_shared_skills(archive, top):
    guides = set()
    for name in ("recompile.md", "mod.md"):
        path = root / "skills" / name
        archive.write(path, f"{top}/skills/{name}")
        guides.update(re.findall(r"resources\.howto/[\w.-]+\.txt", path.read_text(encoding="utf-8")))
    for guide in sorted(guides):
        archive.write(root / guide, f"{top}/{guide}")
