"""Pack all panel modules, generate an app's resource, then exercise it using NuGet only."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import uuid
from xml.sax.saxutils import escape

from release import prefix

repo = Path(__file__).resolve().parents[1]


def run(*args, cwd, env, expected=0):
    result = subprocess.run(["dotnet", *map(str, args)], cwd=cwd, env=env, text=True,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    print(result.stdout, flush=True)
    if result.returncode != expected:
        raise RuntimeError(f"dotnet {args} returned {result.returncode}, expected {expected}")
    return result.stdout


def main():
    with tempfile.TemporaryDirectory(prefix="dotblaze-panel-") as temporary:
        root = Path(temporary)
        feed = root / "feed"
        feed.mkdir()
        version = prefix + "-panel-smoke." + uuid.uuid4().hex
        env = dict(os.environ, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", APP_ENV="Testing")
        (root / "NuGet.Config").write_text(
            '<configuration><packageSources><clear />'
            f'<add key="local" value="{escape(str(feed), {chr(34): "&quot;"})}" />'
            '<add key="nuget" value="https://api.nuget.org/v3/index.json" />'
            '</packageSources></configuration>', encoding="utf-8")
        for name in ["DotBlaze", "DotBlaze.Testing", "DotBlaze.UI", "DotBlaze.Icon", "DotBlaze.Support", "DotBlaze.Schemas", "DotBlaze.Forms", "DotBlaze.Excel", "DotBlaze.Actions", "DotBlaze.Tables", "DotBlaze.Infolists", "DotBlaze.Widgets", "DotBlaze.Notifications", "DotBlaze.Panel"]:
            run("pack", repo / "src" / name, "-c", "Release", f"-p:Version={version}", "-o", feed, "-v", "quiet", cwd=root, env=env)
        app = root / "Consumer"
        app.mkdir()
        (app / "Consumer.csproj").write_text(f'''<Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
          <ItemGroup><PackageReference Include="DotBlaze.Panel" Version="{version}" /></ItemGroup>
        </Project>''', encoding="utf-8")
        (app / "Program.cs").write_text('DotBlaze.Application.Create(args).Run();\npublic partial class Program;\n', encoding="utf-8")
        shutil.copyfile(repo / "tests/fixtures/panel-consumer/Models.cs", app / "Models.cs")
        run("run", "--no-launch-profile", "--", "make:panel", "Admin", cwd=app, env=env)
        run("run", "--no-launch-profile", "--", "make:panel-resource", "Product", "--generate", "--view", cwd=app, env=env)
        run("build", "-v", "quiet", cwd=app, env=env)
        form = app / "app/Panel/Resources/Products/Schemas/ProductForm.cs"
        before = form.read_bytes()
        assert b"Secret" not in before and b"Numeric()" in before and b"Toggle.Make" in before
        run("run", "--no-build", "--no-launch-profile", "--", "make:panel-resource", "Product", "--generate", "--view", cwd=app, env=env, expected=1)
        assert form.read_bytes() == before, "Conflicting generation changed an existing file"
        resource_file = app / "app/Panel/Resources/Products/ProductResource.cs"
        resource_source = resource_file.read_bytes()
        resource_file.unlink()
        run("run", "--no-build", "--no-launch-profile", "--", "make:panel-resource", "Product", "--generate", "--view", cwd=app, env=env, expected=1)
        assert not resource_file.exists(), "A later schema conflict must not create the first file"
        resource_file.write_bytes(resource_source)
        run("run", "--no-build", "--no-launch-profile", "--", "make:panel", "../Escape", cwd=app, env=env, expected=1)
        test = root / "Consumer.Tests"
        test.mkdir()
        (test / "Consumer.Tests.csproj").write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><IsPackable>false</IsPackable></PropertyGroup>
          <ItemGroup><PackageReference Include="DotBlaze.Testing" Version="{version}" />
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" /><PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
            <ProjectReference Include="../Consumer/Consumer.csproj" /></ItemGroup>
        </Project>''', encoding="utf-8")
        shutil.copyfile(repo / "tests/fixtures/panel-consumer/ConsumerTest.cs", test / "ConsumerTest.cs")
        (root / "Consumer.slnx").write_text('<Solution><Project Path="Consumer/Consumer.csproj" /><Project Path="Consumer.Tests/Consumer.Tests.csproj" /></Solution>', encoding="utf-8")
        run("test", "-v", "quiet", cwd=test, env=env)
        run("pack", repo / "templates/DotBlaze.Templates.csproj", f"-p:Version={version}", "-o", feed, "-v", "quiet", cwd=root, env=env)
        hive = root / "template-hive"
        run("new", "install", feed / f"DotBlaze.Templates.{version}.nupkg", "--debug:custom-hive", hive, cwd=root, env=env)
        template_app = root / "TemplateConsumer"
        template_app.mkdir()
        (template_app / "TemplateConsumer.csproj").write_text((app / "Consumer.csproj").read_text(encoding="utf-8").replace('Sdk="Microsoft.NET.Sdk.Web"', 'Sdk="Microsoft.NET.Sdk"'), encoding="utf-8")
        run("new", "dotblaze-panel", "-n", "TemplateConsumer", "-o", "app/Providers/Panel", "--debug:custom-hive", hive, cwd=template_app, env=env)
        run("build", "-v", "quiet", cwd=template_app, env=env)
        run("run", "--no-build", "--no-launch-profile", "--", "make:panel-resource", "User", "--nested", "--parent=ProductResource", cwd=app, env=env)
        nested = (app / "app/Panel/Resources/Users/UserResource.cs").read_text(encoding="utf-8")
        assert "ParentResource => typeof(global::Consumer.Panel.Resources.Products.ProductResource)" in nested
        assert '["index"]' not in nested
        assert not (app / "app/Panel/Resources/Users/Pages/ListUsers.cs").exists()
        run("build", "-v", "quiet", cwd=app, env=env)
        print("PASS: NuGet-only generator including nested resources, compiled views, assets, Live validation/CRUD, Guid keys, typed fields, generation conflicts and packed provider template.")


if __name__ == "__main__":
    main()
