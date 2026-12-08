"""Pack -> install templates -> test package -> install NuGet in a fresh official app.
Run: python tests/package-smoke.py (requires .NET 10; publishes nothing).
"""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import uuid
import zipfile
from xml.sax.saxutils import escape

repo = Path(__file__).resolve().parents[1]
version = "1.4.6-smoke." + uuid.uuid4().hex


def run(*args, cwd, env):
    result = subprocess.run(["dotnet", *map(str, args)], cwd=cwd, env=env,
                            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    print(result.stdout, flush=True)
    if result.returncode:
        raise RuntimeError(f"dotnet {args} exited {result.returncode}")
    return result.stdout


def main():
    with tempfile.TemporaryDirectory(prefix="dotblaze-package-") as temporary:
        root = Path(temporary)
        feed = root / "feed"
        feed.mkdir()
        env = dict(os.environ, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
        (root / "NuGet.Config").write_text(
            '<configuration><packageSources><clear />'
            f'<add key="local" value="{escape(str(feed), {chr(34): "&quot;"})}" />'
            '<add key="nuget" value="https://api.nuget.org/v3/index.json" />'
            '</packageSources></configuration>', encoding="utf-8")
        for name in ["DotBlaze", "DotBlaze.Testing", "DotBlaze.UI"]:
            run("pack", repo / "src" / name, "-c", "Release", f"-p:Version={version}", "-o", feed, cwd=root, env=env)

        with zipfile.ZipFile(feed / f"DotBlaze.UI.{version}.nupkg") as package:
            expected = {"tools/dotblaze/views/components/ui/" + p.name
                        for p in (repo / "src/DotBlaze.UI/components").glob("*.blade.html")}
            assert expected and expected <= set(package.namelist()), "Missing editor component sources"

        templates = root / "templates"
        shutil.copytree(repo / "templates", templates,
                        ignore=shutil.ignore_patterns("bin", "obj", "node_modules", "storage", ".env", "artifacts"))
        shutil.copyfile(repo / "README.md", root / "README.md")
        # Do not apply this checkout's source-reference override to the copied templates.
        (templates / "Directory.Build.targets").unlink()
        for project in templates.rglob("*.csproj"):
            text = project.read_text(encoding="utf-8")
            for name in ["DotBlaze", "DotBlaze.Testing"]:
                text = text.replace(f'Include="{name}" Version="1.4.6"', f'Include="{name}" Version="{version}"')
            project.write_text(text, encoding="utf-8")
        run("pack", templates / "DotBlaze.Templates.csproj", f"-p:Version={version}", "-o", feed, cwd=root, env=env)
        hive = root / "template-hive"
        run("new", "install", feed / f"DotBlaze.Templates.{version}.nupkg", "--debug:custom-hive", hive, cwd=root, env=env)
        run("new", "dotblaze-package", "-n", "Acme.Courier", "-o", "package", "--debug:custom-hive", hive, cwd=root, env=env)
        package_root = root / "package"
        run("test", "Acme.Courier.slnx", cwd=package_root, env=env)
        run("pack", "src/Acme.Courier", "-c", "Release", f"-p:Version={version}", "-o", feed, cwd=package_root, env=env)
        run("new", "dotblaze-app", "-n", "Consumer", "-o", "consumer", "--debug:custom-hive", hive, cwd=root, env=env)
        app = root / "consumer"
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
