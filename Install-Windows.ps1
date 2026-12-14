[CmdletBinding()]
param(
    [string]$InstallDirectory = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\DemoQuanLyNhanSu'),
    [switch]$SkipShortcuts
)

$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'DemoQuanLyNhanSu.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw 'Extract the Windows release ZIP before running the installer. If you have the source ZIP, run Build-EXE.cmd first.'
}
$destination = (New-Item -ItemType Directory -Path $InstallDirectory -Force).FullName
$targetExe = Join-Path $destination 'DemoQuanLyNhanSu.exe'
if (![string]::Equals([IO.Path]::GetFullPath($exe), $targetExe, [StringComparison]::OrdinalIgnoreCase)) {
    $temporaryExe = Join-Path $destination ('update-' + [guid]::NewGuid().ToString('N') + '.tmp')
    $previousExe = $temporaryExe + '.bak'
    try {
        [IO.File]::Copy($exe, $temporaryExe)
        if (Test-Path -LiteralPath $targetExe) { [IO.File]::Replace($temporaryExe, $targetExe, $previousExe) }
        else { [IO.File]::Move($temporaryExe, $targetExe) }
    }
    catch {
        throw "Close any open Demo Quản lý nhân sự window, then run the installer again. $($_.Exception.Message)"
    }
    finally {
        [IO.File]::Delete($temporaryExe)
        [IO.File]::Delete($previousExe)
    }
}

foreach ($file in @('BAT-DAU.txt', 'THIET-LAP-GOOGLE.html', 'Lam-Sach-Du-Lieu.cmd', 'Reset-LocalData.ps1', 'Google\DemoQuanLyNhanSuGoogle.gs', 'Google\appsscript.json', 'Google\FORGE-LICENSE.txt')) {
    $source = Join-Path $PSScriptRoot $file
    $target = Join-Path $destination $file
    if ((Test-Path -LiteralPath $source -PathType Leaf) -and ![string]::Equals([IO.Path]::GetFullPath($source), $target, [StringComparison]::OrdinalIgnoreCase)) {
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        [IO.File]::Copy($source, $target, $true)
    }
}

if (!$SkipShortcuts) {
    $shell = New-Object -ComObject WScript.Shell
    foreach ($folder in @([Environment]::GetFolderPath('DesktopDirectory'), [Environment]::GetFolderPath('StartMenu'))) {
        if (!$folder) { continue }
        $shortcut = $shell.CreateShortcut((Join-Path $folder 'Demo Quản lý nhân sự.lnk'))
        $shortcut.TargetPath = $targetExe
        $shortcut.WorkingDirectory = $destination
        $shortcut.IconLocation = "$targetExe,0"
        $shortcut.Save()
    }
}
Write-Host "Installed: $targetExe"
