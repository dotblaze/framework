"""Check the first-party catalog, pack a release locally or validate its NuGet feed."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

repo = Path(__file__).resolve().parents[1]
prefix = ET.parse(repo / "src/Directory.Build.props").findtext(".//VersionPrefix")
templates = repo / "templates/DotBlaze.Templates.csproj"
cli = "DotBlaze.Cli"
url = "https://github.com/dotblaze/framework"


def release_version(version):
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", prefix):
        raise ValueError(f"Invalid VersionPrefix: {prefix}")
    label = r"(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*)"
    if not re.fullmatch(re.escape(prefix) + rf"(?:-{label}(?:\.{label})*)?", version):
        raise ValueError(f"Expected {prefix} or its prerelease, got {version!r}")
    return version


def same(label, expected, actual):
    if expected != actual:
        raise ValueError(f"{label}: missing {sorted(expected - actual)}, unexpected {sorted(actual - expected)}")


def references(project):
    return {r.get("Include"): r.get("Version") for r in project.iter("PackageReference")
            if re.fullmatch(r"DotBlaze(?:\..+)?", r.get("Include", ""))}


def template_projects(directory):
    return [path for path in directory.glob("dotblaze-*/**/*.csproj")
            if not {"bin", "obj", "node_modules"}.intersection(path.relative_to(directory).parts)]


def catalog():
    paths = [*sorted((repo / "src").glob("*/*.csproj")), templates]
    projects = {p.stem: p for p in paths}
    directory = (repo / "docs/package-directory.md").read_text(encoding="utf-8").split("## Community packages")[0]
    rows = re.findall(r"^\| (DotBlaze[\w.]*) \| .+? \| (.+?) \|$", directory, re.M)
    same("Package directory", set(projects), {name for name, _ in rows})
    if len(paths) != len(projects) or len(rows) != len(projects):
        raise ValueError("Duplicate package ID")
    solution = ET.parse(repo / "DotBlaze.slnx")
    included = {p.get("Path") for p in solution.iter("Project") if p.get("Path").startswith("src/")
                or p.get("Path") == "templates/DotBlaze.Templates.csproj"}
    same("Solution", {p.relative_to(repo).as_posix() for p in paths}, included)
    for name, links in rows:
        path = projects[name]
        project = ET.parse(path)
        if project.findtext(".//PackageId", name) != name or project.findtext(".//TargetFramework") != "net10.0":
            raise ValueError(f"{name}: check PackageId and TargetFramework")
        targets = [repo / "docs" / link for link in re.findall(r"\]\(([^)#]+)", links)]
        if len(targets) < 2 or targets[0].resolve() != path.parent or not all(p.is_file() for p in targets[1:]):
            raise ValueError(f"{name}: check source and documentation links")
    if ET.parse(templates).findtext(".//VersionPrefix") != prefix:
        raise ValueError("Template version differs from src/Directory.Build.props")
    for path in template_projects(templates.parent):
        for name, version in references(ET.parse(path)).items():
            if name not in projects or version != prefix:
                raise ValueError(f"{path}: unexpected {name} {version}")
    return projects


def stage_templates(root, version):
    target = root / "templates"
    shutil.copytree(templates.parent, target, ignore=shutil.ignore_patterns(
        "bin", "obj", "node_modules", "storage", ".env", "artifacts", "Directory.Build.targets"))
    shutil.copyfile(repo / "README.md", root / "README.md")
    for path in template_projects(target):
        project = ET.parse(path, parser=ET.XMLParser(target=ET.TreeBuilder(insert_comments=True)))
        names = references(project)
        if names:
            for ref in project.iter("PackageReference"):
                if ref.get("Include") in names:
                    ref.set("Version", version)
            project.write(path, encoding="utf-8")
    return target / templates.name


def pack(feed, version, projects):
    feed.mkdir(parents=True, exist_ok=True)
    if any(feed.iterdir()):
        raise ValueError(f"Pack requires an empty directory: {feed}")
    with tempfile.TemporaryDirectory(prefix="dbz-pack-") as tmp:
        root = Path(tmp)
        solution = ET.Element("Solution")
        for path in projects.values():
            if path == templates:
                path = stage_templates(root, version)
            ET.SubElement(solution, "Project", Path=path.as_posix())
        ET.ElementTree(solution).write(root / "Pack.slnx", encoding="utf-8")
        commit = os.environ.get("GITHUB_SHA")
        subprocess.run(["dotnet", "pack", "Pack.slnx", "-c", "Release", "-m:4", "-v:q",
                        *([f"-p:RepositoryCommit={commit}"] if commit else []),
                        "--artifacts-path", root / "artifacts", f"-p:Version={version}",
                        f"-p:PackageOutputPath={feed}"], cwd=root, check=True)


def verify(feed, version, projects):
    expected = {f"{name}.{version}.nupkg" for name in projects}
    expected.update(f"{name}.{version}.snupkg" for name in projects if name != templates.stem)
    same("Release feed", expected, {p.name for p in feed.iterdir()})
    for name, path in projects.items():
        with zipfile.ZipFile(feed / f"{name}.{version}.nupkg") as package:
            meta = ET.fromstring(package.read(f"{name}.nuspec")).find("{*}metadata")
            fields = {"id": name, "version": version, "projectUrl": url, "readme": "README.md",
                      "description": ET.parse(path).findtext(".//Description"), "license": "MIT"}
            for field, value in fields.items():
                if not value or meta.findtext("{*}" + field) != value:
                    raise ValueError(f"{name}: expected {field} = {value}")
            if (meta.find("{*}license").get("type") != "expression" or not meta.findtext("{*}authors")
                    or meta.find(f"{{*}}repository[@type='git'][@url='{url}']") is None or not package.read("README.md")):
                raise ValueError(f"{name}: incomplete NuGet metadata")
            refs = {Path(r.get("Include").replace("\\", "/")).stem for r in ET.parse(path).iter("ProjectReference")}
            deps = {(d.get("id"), d.get("version")) for d in meta.findall(".//{*}dependency")
                    if d.get("id") == "DotBlaze" or d.get("id").startswith("DotBlaze.")}
            same(name, {(dep, version) for dep in refs}, deps)
            if path == templates:
                for kind in ("app", "package", "panel"):
                    package.getinfo(f"content/dotblaze-{kind}/.template.config/template.json")
                for project in template_projects(templates.parent):
                    packed = package.read("content/" + project.relative_to(templates.parent).as_posix())
                    if references(ET.fromstring(packed)) != dict.fromkeys(references(ET.parse(project)), version):
                        raise ValueError(f"Incorrect dependencies in packed {project.name}")
                continue
            folder = "tools/net10.0/any" if name == cli else "lib/net10.0"
            for ext in ("dll", "xml"):
                package.getinfo(f"{folder}/{name}.{ext}")
            with zipfile.ZipFile(feed / f"{name}.{version}.snupkg") as symbols:
                symbols.getinfo(f"{folder}/{name}.pdb")
    print(f"Verified {len(projects)} packages and {len(projects)-1} symbol packages.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--version", default=prefix)
    source.add_argument("--tag", help="Validate a pushed vX.Y.Z tag, optionally with a prerelease suffix")
    action = parser.add_mutually_exclusive_group()
    action.add_argument("--pack", type=Path, help="Pack and verify a new feed")
    action.add_argument("--feed", type=Path, help="Verify an existing feed")
    options = parser.parse_args()
    if options.tag is not None and not options.tag.startswith("v"):
        parser.error("Expected a v-prefixed release tag")
    version = release_version(options.tag[1:] if options.tag else options.version)
    projects = catalog()
    if options.pack:
        pack(options.pack.resolve(), version, projects)
    if options.pack or options.feed:
        verify(options.pack or options.feed, version, projects)
    else:
        print(version)
