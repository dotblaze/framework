param([Parameter(Mandatory)][string]$Feed, [string]$Version = '1.5.0')
$ErrorActionPreference = 'Stop'
$Feed = (Resolve-Path $Feed).Path
$folder = Join-Path (Split-Path $Feed) ("verify-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$projects = @()
$packages = Get-ChildItem $Feed -Filter '*.nupkg'
if ($packages.Count -eq 0) { throw 'No packages in feed' }
foreach ($file in $packages) {
    $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        $entry = $zip.Entries | Where-Object FullName -Like '*.nuspec' | Select-Object -First 1
        $reader = [IO.StreamReader]::new($entry.Open())
        try { $meta = ([xml]$reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
        $id = [string]$meta.id
        if ($id -notmatch '^DotBlaze(\.[A-Za-z0-9]+)*$' -or $meta.version -ne $Version -or
            $meta.license.type -ne 'expression' -or $meta.license.InnerText -ne 'MIT') { throw "Unexpected metadata in $file" }
    } finally { $zip.Dispose() }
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
$cache = [Security.SecurityElement]::Escape((Join-Path $HOME '.nuget/packages'))
Set-Content (Join-Path $folder 'NuGet.Config') @"
<configuration>
  <packageSources><clear/><add key="local" value="$source"/><add key="public" value="https://api.nuget.org/v3/index.json"/></packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="DotBlaze"/><package pattern="DotBlaze.*"/></packageSource>
    <packageSource key="public"><package pattern="*"/></packageSource>
  </packageSourceMapping>
  <fallbackPackageFolders><add key="existing" value="$cache"/></fallbackPackageFolders>
</configuration>
"@
Write-Output $folder
dotnet build $solution "-p:RestorePackagesPath=$folder/packages" -m:3 -v:q
if ($LASTEXITCODE) { throw 'Package consumption failed' }
Write-Output "Verified $($packages.Count) package manifests and $($projects.Count) independent library builds."
