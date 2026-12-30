"""Create a standalone API 3 sample from a local host build, without copying game assets."""
import argparse
from pathlib import Path
import shutil

here = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("destination", type=Path, help="New project directory")
parser.add_argument("--host", type=Path, default=here.parents[1] / "src/Game.Godot/.godot/mono/temp/bin/Debug")
args = parser.parse_args()
names = ["Game.Application", "Game.Core", "Game.Expressions", "Game.Presentation", "engine-free-rpg", "GodotSharp"]
libs = [args.host / (name + ".dll") for name in names]
for dll in libs:
    if not dll.is_file():
        parser.error(f"Build the Godot host first. Missing {dll}")
if args.destination.exists():
    parser.error("Choose a new directory. Existing projects are never overwritten.")
shutil.copytree(here / "template", args.destination,
                ignore=shutil.ignore_patterns("obj", "bin", "lib", "__pycache__", ".DS_Store"))
target = args.destination / "lib"
target.mkdir()
for dll in libs:
    shutil.copyfile(dll, target / dll.name)
print(f"Next: python3 \"{args.destination / 'build.py'}\"")
