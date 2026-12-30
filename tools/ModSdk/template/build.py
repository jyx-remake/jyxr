"""Build the two sample projects. Only package/mood is installable."""
from pathlib import Path
import shutil
import subprocess

root = Path(__file__).resolve().parent
dest = root / "package/mood/bin"
dest.mkdir(exist_ok=True, parents=True)
for name in ("Mood", "Visual"):
    project = root / name
    subprocess.run(["dotnet", "build", str(project / (name + ".csproj")), "-c", "Release"], check=True)
    shutil.copyfile(project / "bin/Release/net10.0" / (name + ".dll"), dest / (name + ".dll"))
print(f"Built {dest.parent}")
