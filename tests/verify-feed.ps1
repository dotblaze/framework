param([Parameter(Mandatory)][string]$Feed, [string]$Version, [switch]$Pack)
$ErrorActionPreference = 'Stop'
if (!$Version) {
    $Version = ([xml](Get-Content -Raw "$PSScriptRoot/../src/Directory.Build.props")).Project.PropertyGroup.VersionPrefix
}
$mode = if ($Pack) { '--pack' } else { '--feed' }
python "$PSScriptRoot/release.py" $mode $Feed --version $Version
if ($LASTEXITCODE) { throw 'Release validation failed' }
$Feed = (Resolve-Path $Feed).Path
$folder = Join-Path ([IO.Path]::GetTempPath()) ("dbz-verify-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
$projects = @()
$packages = Get-ChildItem $Feed -Filter '*.nupkg'
foreach ($file in $packages) {
    $id = $file.Name.Substring(0, $file.Name.Length - ".$Version.nupkg".Length)
    if ($id -in 'DotBlaze.Templates','DotBlaze.Cli') { continue }
    $sub = New-Item -ItemType Directory -Path (Join-Path $folder $id)
    $name = "Consume.$id.csproj"
    Set-Content -LiteralPath (Join-Path $sub $name) -Value @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" />
    <PackageReference Include="$id" Version="[$Version]" /></ItemGroup>
</Project>
"@
    $projects += "<Project Path='$id/$name' />"
}
$solution = Join-Path $folder 'verify.slnx'
Set-Content $solution "<Solution>$($projects -join '')</Solution>"
$source = [Security.SecurityElement]::Escape($Feed)
Set-Content (Join-Path $folder 'NuGet.Config') @"
<configuration>
  <config><add key="globalPackagesFolder" value="packages"/></config>
  <packageSources><clear/><add key="local" value="$source"/><add key="public" value="https://api.nuget.org/v3/index.json"/></packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="DotBlaze"/><package pattern="DotBlaze.*"/></packageSource>
    <packageSource key="public"><package pattern="*"/></packageSource>
  </packageSourceMapping>
  <fallbackPackageFolders><clear/></fallbackPackageFolders>
</configuration>
"@
Write-Output "Verifying in $folder"
dotnet build $solution -c Release "-p:RestorePackagesPath=$folder/packages" -m:3 -v:q -nr:false
if ($LASTEXITCODE) { throw 'Package consumption failed' }
dotnet tool install DotBlaze.Cli --version $Version --tool-path "$folder/tools" --configfile "$folder/NuGet.Config"
if ($LASTEXITCODE) { throw 'CLI installation failed' }
$actual = & "$folder/tools/dotblaze" --version
if ($LASTEXITCODE -or $actual -ne "DotBlaze CLI $Version") { throw "Unexpected CLI version: $actual" }
Write-Output $actual
Write-Output "Verified $($packages.Count) package manifests and $($projects.Count) independent library builds."
if ((Resolve-Path -LiteralPath $folder).Path -eq $folder) {
    Remove-Item -LiteralPath $folder -Recurse -Force
}
