"""Install the application packages from a fresh feed and exercise its SQLite migrations."""
import argparse
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import tempfile
import uuid
import xml.etree.ElementTree as ET
import zipfile

from release import prefix, release_version

repo = Path(__file__).resolve().parents[1]
src = repo / "src"


def catalog():
    directory = (repo / "docs/package-directory.md").read_text(encoding="utf-8")
    section = directory.split("## Application packages\n")[1].split("\n## ")[0]
    names = re.findall(r"^\| (DotBlaze\.[\w.]+) \|", section, re.M)
    if not names or len(names) != len(set(names)):
        raise ValueError("Missing or duplicate application packages")
    return names


def check_results(names, trx):
    matrix = (repo / "docs/package-readiness.md").read_text(encoding="utf-8")
    rows = re.findall(r"^\| (DotBlaze\.[\w.]+) \| .+? \| `([\w.]+)` \|$", matrix, re.M)
    if sorted(names) != sorted(name for name, _ in rows):
        raise ValueError("The readiness matrix must cover each application package exactly once")
    results = ET.parse(trx).findall(".//{*}UnitTestResult")
    for name, test in rows:
        matches = [r for r in results if r.get("testName", "").split("(")[0] == "SampleApp.Tests." + test]
        if not matches or any(r.get("outcome") != "Passed" for r in matches):
            raise ValueError(f"{name} requires a passing {test}")
    print(f"Verified regression results for {len(rows)} application packages.", flush=True)


def projects(names):
    found = set()
    pending = [src / name / (name + ".csproj") for name in names]
    while pending:
        path = pending.pop().resolve()
        if path in found:
            continue
        found.add(path)
        for ref in ET.parse(path).iter("ProjectReference"):
            pending.append(path.parent / ref.attrib["Include"].replace("\\", "/"))
    return sorted(found)


def smoke(root, names, source, version):
    env = {k: v for k, v in os.environ.items() if not k.lower().startswith(("database__", "db_", "app_"))}
    database = root / "application.db"
    env.update(APP_ENV="Testing", database__default="sqlite", database__connections__sqlite__database=str(database),
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args):
        subprocess.run(["dotnet", *map(str, args)], cwd=root, env=env, check=True)

    feed = root / "feed"
    feed.mkdir()
    graph = projects(names)
    if source:
        env.update(NUGET_PACKAGES=str(root / "packages"), MSBUILDDISABLENODEREUSE="1")
        for path in graph:
            shutil.copyfile(source / f"{path.stem}.{version}.nupkg", feed / f"{path.stem}.{version}.nupkg")
    else:
        solution = ET.Element("Solution")
        for path in graph:
            ET.SubElement(solution, "Project", Path=path.as_posix())
        ET.ElementTree(solution).write(root / "ApplicationPackages.slnx", encoding="utf-8")
        run("pack", "ApplicationPackages.slnx", "-c", "Release", "-m:4", "-v:q", "--artifacts-path", root / "artifacts",
            f"-p:Version={version}", f"-p:PackageOutputPath={feed}")
    for path in graph:
        with zipfile.ZipFile(feed / f"{path.stem}.{version}.nupkg") as package:
            package.getinfo(f"lib/net10.0/{path.stem}.dll")
            for asset in ET.parse(path).findall(".//None[@Pack='true'][@PackagePath='assets/']"):
                if "Update" in asset.attrib:
                    package.getinfo("assets/" + asset.attrib["Update"])

    consumer = root / "Consumer"
    consumer.mkdir()
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk.Web")
    props = ET.SubElement(project, "PropertyGroup")
    ET.SubElement(props, "TargetFramework").text = "net10.0"
    ET.SubElement(props, "ImplicitUsings").text = "enable"
    items = ET.SubElement(project, "ItemGroup")
    for name in ["DotBlaze", *names]:
        ET.SubElement(items, "PackageReference", Include=name, Version=f"[{version}]")
    ET.ElementTree(project).write(consumer / "Consumer.csproj", encoding="utf-8")
    (consumer / "Program.cs").write_text(
        'foreach (var name in new string[] { ' + ", ".join(f'"{n}"' for n in names) + ' })\n'
        '    System.Reflection.Assembly.Load(name).GetExportedTypes();\n'
        'DotBlaze.Application.Create(args).Run();\n', encoding="utf-8")
    (root / "NuGet.Config").write_text("""<configuration>
      <packageSources><clear/><add key="local" value="feed"/>
        <add key="nuget" value="https://api.nuget.org/v3/index.json"/></packageSources>
      <packageSourceMapping>
        <packageSource key="local"><package pattern="DotBlaze"/><package pattern="DotBlaze.*"/></packageSource>
        <packageSource key="nuget"><package pattern="*"/></packageSource>
      </packageSourceMapping></configuration>""", encoding="utf-8")
    run("build", consumer, "-c", "Release", "-v:q")

    def migrate(command):
        run("run", "--project", consumer, "-c", "Release", "--no-build", "--no-launch-profile", "--", command)
        if not database.is_file():
            raise ValueError("Consumer did not create its disposable SQLite database")
        db = sqlite3.connect(database)
        try:
            return (set(db.execute("SELECT migration,batch FROM migrations")),
                    set(db.execute("SELECT name,sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'")))
        finally:
            db.close()

    initial = migrate("migrate:status")
    applied = migrate("migrate")
    expected = {name for path in graph for file in path.parent.glob("*.cs")
                for name in re.findall(r'\[Migration\("([^"]+)"\)\]', file.read_text(encoding="utf-8"))}
    missing = expected - {name for name, _ in applied[0]}
    if missing or not applied[0]:
        raise ValueError(f"Missing package migrations: {missing}")
    if migrate("migrate") != applied or migrate("migrate:rollback") != initial or migrate("migrate") != applied:
        raise ValueError("SQLite schema or migration history did not round-trip")
    print(f"PASS: {len(names)} application packages installed, {len(graph)} packages checked, {len(applied[0])} migrations round-tripped.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trx", type=Path, help="Also require passing SampleApp regression tests for every application package")
    parser.add_argument("--feed", type=Path, help="Use already packed release artifacts")
    parser.add_argument("--version", default=prefix)
    options = parser.parse_args()
    version = release_version(options.version) if options.feed else prefix + "-appcheck." + uuid.uuid4().hex
    names = catalog()
    if options.trx:
        check_results(names, options.trx)
    with tempfile.TemporaryDirectory(prefix="dbz-app-packages-") as temporary:
        smoke(Path(temporary), names, options.feed, version)
