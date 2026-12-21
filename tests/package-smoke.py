"""Pack -> install templates -> test package -> install NuGet in a fresh official app.
Run: python tests/package-smoke.py (requires .NET 10; publishes nothing).
"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import uuid
import zipfile
from xml.sax.saxutils import escape

from release import prefix, release_version, stage_templates

repo = Path(__file__).resolve().parents[1]


def run(*args, cwd, env):
    result = subprocess.run(["dotnet", *map(str, args)], cwd=cwd, env=env,
                            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    print(result.stdout, flush=True)
    if result.returncode:
        raise RuntimeError(f"dotnet {args} exited {result.returncode}")
    return result.stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, help="Use already packed release artifacts")
    parser.add_argument("--version", default=prefix)
    options = parser.parse_args()
    version = release_version(options.version) if options.feed else prefix + "-smoke." + uuid.uuid4().hex
    with tempfile.TemporaryDirectory(prefix="dotblaze-package-") as temporary:
        root = Path(temporary)
        feed = root / "feed"
        feed.mkdir()
        env = dict(os.environ, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
        (root / "NuGet.Config").write_text(
            '<configuration><packageSources><clear />'
            f'<add key="local" value="{escape(str(feed), {chr(34): "&quot;"})}" />'
            '<add key="nuget" value="https://api.nuget.org/v3/index.json" />'
            '</packageSources><packageSourceMapping>'
            '<packageSource key="local"><package pattern="DotBlaze"/><package pattern="DotBlaze.*"/>'
            '<package pattern="Acme.Courier"/></packageSource>'
            '<packageSource key="nuget"><package pattern="*"/></packageSource>'
            '</packageSourceMapping></configuration>', encoding="utf-8")
        names = ["DotBlaze", "DotBlaze.Testing", "DotBlaze.UI"]
        if options.feed:
            env.update(NUGET_PACKAGES=str(root / "packages"), MSBUILDDISABLENODEREUSE="1")
            for name in [*names, "DotBlaze.Templates"]:
                shutil.copyfile(options.feed / f"{name}.{version}.nupkg", feed / f"{name}.{version}.nupkg")
        else:
            for name in names:
                run("pack", repo / "src" / name, "-c", "Release", f"-p:Version={version}", "-o", feed, cwd=root, env=env)
            run("pack", stage_templates(root, version), f"-p:Version={version}", "-o", feed, cwd=root, env=env)

        with zipfile.ZipFile(feed / f"DotBlaze.UI.{version}.nupkg") as package:
            expected = {"tools/dotblaze/views/components/ui/" + p.name
                        for p in (repo / "src/DotBlaze.UI/components").glob("*.blade.html")}
            assert expected and expected <= set(package.namelist()), "Missing editor component sources"

        hive = root / "template-hive"
        run("new", "install", feed / f"DotBlaze.Templates.{version}.nupkg", "--debug:custom-hive", hive, cwd=root, env=env)
        run("new", "dotblaze-package", "-n", "Acme.Courier", "-o", "package", "--debug:custom-hive", hive, cwd=root, env=env)
        package_root = root / "package"
        run("test", "Acme.Courier.slnx", cwd=package_root, env=env)
        run("pack", "src/Acme.Courier", "-c", "Release", f"-p:Version={version}", "-o", feed, cwd=package_root, env=env)
        run("new", "dotblaze-app", "-n", "Consumer", "-o", "consumer", "--debug:custom-hive", hive, cwd=root, env=env)
        app = root / "consumer"
        run("build", cwd=app, env=env)
        run("add", "package", "Acme.Courier", "--version", version, cwd=app, env=env)
        project = (app / "Consumer.csproj").read_text(encoding="utf-8")
        assert "ProjectReference" not in project and "Acme.Courier" in project
        assert all("Acme.Courier" not in p.read_text(encoding="utf-8") for p in app.rglob("*.cs"))
        output = run("run", "--no-launch-profile", "--", "Acme.Courier:hello", "Ada", cwd=app, env=env)
        assert "Hello, Ada." in output, "Packed package provider/command was not discovered"
        output = run("run", "--no-build", "--no-launch-profile", "--", "list", cwd=app, env=env)
        assert "Acme.Courier:hello" in output, "Packed package command missing from list"
        print("PASS: packed templates, generated package tests, editor sources and NuGet-only application discovery.")


if __name__ == "__main__":
    main()
