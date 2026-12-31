# Builds dist\SessionPanel.msix for the Microsoft Store. Needs the .NET SDK 10 and the Windows SDK.
# The first three values come from Partner Center, Product identity. The Store signs the package itself.
param(
    [string]$Name = 'IdanAzama.SessionPanel',
    [string]$Publisher = 'CN=07A4FA24-31BB-45FE-B7F3-AE15557FE50E',
    [string]$PublisherName = 'Idan Azama',
    [string]$DotNet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
function Invoke-Tool { & $args[0] @($args[1]); if ($LASTEXITCODE -ne 0) { throw "$($args[0]) failed" } }

$root = Split-Path $PSScriptRoot
$out = "$root\dist\store"
$tools = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
if (-not $tools) { throw 'The Windows SDK is missing.' }

if (Test-Path $out) { Remove-Item $out -Recurse }
Invoke-Tool $DotNet @('publish', "$root\SessionPanel", '-c', 'Release', '-p:Store=true', '-o', $out)
Copy-Item "$PSScriptRoot\Images", "$PSScriptRoot\Sounds" $out -Recurse

$version = (Get-Item "$out\SessionPanel.exe").VersionInfo
$manifest = Get-Content "$PSScriptRoot\AppxManifest.xml" -Raw
$values = @{ Name = $Name; Publisher = $Publisher; PublisherName = $PublisherName; Version = "$($version.FileMajorPart).$($version.FileMinorPart).$($version.FileBuildPart).0" }
foreach ($key in $values.Keys) { $manifest = $manifest.Replace("@$key@", [Security.SecurityElement]::Escape($values[$key])) }
[IO.File]::WriteAllText("$out\AppxManifest.xml", $manifest)

# The index that lets Windows pick the right size of each picture.
$config = "$root\dist\priconfig.xml"
Invoke-Tool "$tools\makepri.exe" @('createconfig', '/cf', $config, '/dq', 'en-US', '/o')
[xml]$xml = Get-Content $config
[void]$xml.resources.RemoveChild($xml.resources.packaging) # it would put the large pictures in a package of their own
$xml.Save($config)
Invoke-Tool "$tools\makepri.exe" @('new', '/pr', $out, '/cf', $config, '/of', "$out\resources.pri", '/mn', "$out\AppxManifest.xml", '/o')
Invoke-Tool "$tools\makeappx.exe" @('pack', '/d', $out, '/p', "$root\dist\SessionPanel.msix", '/o')
