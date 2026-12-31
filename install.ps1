# Installs the panel for the current user and starts it. Run it again to update. -Uninstall removes it.
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$target = "$env:LOCALAPPDATA\Programs\SessionPanel"
$link = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Session Panel.lnk"

function Stop-Panel {
    Get-Process SessionPanel -ErrorAction SilentlyContinue | Where-Object Path -eq "$target\SessionPanel.exe" | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}

if ($Uninstall) {
    Stop-Panel
    Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' SessionPanel -ErrorAction SilentlyContinue
    if (Test-Path $link) { Remove-Item $link }
    if (Test-Path $target) { Remove-Item $target -Recurse }
    'Removed.'
    return
}

# The panel runs on .NET 9 or later. Version 10 is offered, because 9 gets no more security updates.
function Test-Runtime {
    $versions = Get-ChildItem "$env:ProgramFiles\dotnet\shared\Microsoft.WindowsDesktop.App" -Directory -ErrorAction SilentlyContinue
    [bool]($versions | Where-Object { [int]($_.Name -split '\.')[0] -ge 9 })
}
if (-not (Test-Runtime)) {
    'The panel needs the .NET Desktop Runtime from Microsoft, and this computer does not have it.'
    if ((Read-Host 'Install .NET Desktop Runtime 10 now? (y/n)') -ne 'y') { 'Nothing was installed.'; return }
    winget install --id Microsoft.DotNet.DesktopRuntime.10 --exact --source winget
    if (-not (Test-Runtime)) { throw 'The .NET Desktop Runtime was not installed. Install it, then run this file again.' }
}

# From the source code the program is built first. In the download it is already beside this file.
$exe = "$PSScriptRoot\SessionPanel.exe"
if (Test-Path "$PSScriptRoot\SessionPanel\SessionPanel.csproj") {
    $exe = "$PSScriptRoot\dist\SessionPanel.exe"
    dotnet publish "$PSScriptRoot\SessionPanel" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o "$PSScriptRoot\dist"
    if ($LASTEXITCODE -ne 0) { throw 'The build failed. It needs the .NET SDK, version 9 or later.' }
}
if (-not (Test-Path $exe)) { throw 'SessionPanel.exe is missing. Take all the files out of the zip first.' }

Stop-Panel
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item $exe $target -Force

$s = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$s.TargetPath = "$target\SessionPanel.exe"
$s.WorkingDirectory = $target
$s.Save()

# Through Explorer, so that the panel does not belong to this terminal and stays when it closes.
explorer.exe $link
Start-Sleep -Seconds 4
if (Get-Process SessionPanel -ErrorAction SilentlyContinue) { 'Installed. The panel is open. You can also start it from the Start menu: Session Panel.' }
else { 'Installed, but it is not running yet. Windows may be asking if you want to run it. Otherwise start it from the Start menu: Session Panel.' }
