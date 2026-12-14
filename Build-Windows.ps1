[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [string]$NuGetSource
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Run this build on Windows.' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot 'dist' }
$dotnet = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $dotnet) { throw 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0, then reopen the terminal.' }
$sdks = & $dotnet.Source --list-sdks
if ($LASTEXITCODE -ne 0 -or ($sdks -join "`n") -notmatch '(?m)^10\.0\.\d+ \[') {
    throw 'The .NET 10 SDK is required. Install it with: winget install --id Microsoft.DotNet.SDK.10 -e'
}

$project = Join-Path $PSScriptRoot 'Client\Client.csproj'
$projectXml = [xml][IO.File]::ReadAllText($project)
$version = @($projectXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Client.csproj must specify an application version such as 3.4.0.' }
$name = "Demo-QuanLyNhanSu-$version-win-x64"
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$stage = (New-Item -ItemType Directory -Path (Join-Path $output ('.build-' + [guid]::NewGuid().ToString('N')))).FullName
$publish = Join-Path $stage 'publish'
$package = New-Item -ItemType Directory -Path (Join-Path $stage $name)
$packageGoogle = New-Item -ItemType Directory -Path (Join-Path $package.FullName 'Google')
$archive = Join-Path $output "$name.zip"

Push-Location $PSScriptRoot
try {
    $arguments = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-o', $publish)
    if ($NuGetSource) { $arguments += @('--source', $NuGetSource) }
    & $dotnet.Source @arguments
    if ($LASTEXITCODE -ne 0) { throw 'The build failed. Check the message above, including NuGet network access if package restore failed.' }
    $exe = Get-Item -LiteralPath (Join-Path $publish 'DemoQuanLyNhanSu.exe')
    if ($exe.VersionInfo.ProductVersion -ne $version) { throw 'The EXE version does not match Client.csproj.' }
    Copy-Item -LiteralPath $exe.FullName -Destination $package.FullName

    foreach ($file in @('Cai-Dat.cmd', 'Install-Windows.ps1', 'Lam-Sach-Du-Lieu.cmd', 'Reset-LocalData.ps1', 'THIET-LAP-GOOGLE.html', 'BAT-DAU.txt')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $package.FullName
    }
    $googleSource = Join-Path $PSScriptRoot 'Google'
    $parts = @('Forge.gs', 'Store.gs', 'Domain.gs', 'Workspace.gs', 'Operations.gs', 'Approvals.gs', 'Code.gs', 'Setup.gs')
    $script = ($parts | ForEach-Object { [IO.File]::ReadAllText((Join-Path $googleSource $_)) }) -join "`n`n"
    [IO.File]::WriteAllText((Join-Path $packageGoogle.FullName 'DemoQuanLyNhanSuGoogle.gs'), $script, [Text.UTF8Encoding]::new($false))
    foreach ($file in @('appsscript.json', 'FORGE-LICENSE.txt')) {
        Copy-Item -LiteralPath (Join-Path $googleSource $file) -Destination $packageGoogle.FullName
    }

    $stagedZip = Join-Path $stage "$name.zip"
    Compress-Archive -LiteralPath $package.FullName -DestinationPath $stagedZip -CompressionLevel Optimal
    $destination = New-Item -ItemType Directory -Path (Join-Path $output $name) -Force
    foreach ($item in Get-ChildItem -LiteralPath $package.FullName -Force) {
        Copy-Item -LiteralPath $item.FullName -Destination $destination.FullName -Recurse -Force
    }
    if (Test-Path -LiteralPath $archive) { [IO.File]::Replace($stagedZip, $archive, (Join-Path $stage 'previous.zip')) }
    else { [IO.File]::Move($stagedZip, $archive) }
    Write-Host "EXE: $(Join-Path $destination.FullName 'DemoQuanLyNhanSu.exe')"
    Write-Host "ZIP: $archive"
}
finally {
    Pop-Location
    $resolvedStage = (Resolve-Path -LiteralPath $stage).ProviderPath
    $outputPrefix = (Resolve-Path -LiteralPath $output).ProviderPath.TrimEnd('\') + '\'
    if ($resolvedStage.StartsWith($outputPrefix + '.build-', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
