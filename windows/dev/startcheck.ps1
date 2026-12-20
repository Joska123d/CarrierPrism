#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$Lab
)
# Separate, optional diagnostic for a failure before .NET's managed entry point.
# Build it AFTER the portable executable. Its allowlist includes the exact
# SHA-256 of that file. No network request, private key or installer is used.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows -or [IntPtr]::Size -ne 8) { throw 'Use 64-bit PowerShell on Windows.' }
$root = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
$appFile = Get-Item -LiteralPath $App
if ($appFile.Name -cne 'CarrierPrism.exe' -or $appFile.Length -le 1048576) { throw 'Select the completed portable application.' }
$hash = (Get-FileHash -LiteralPath $appFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$version = $appFile.VersionInfo.FileVersion
if ($version -notmatch '^(\d+\.\d+\.\d+)\.0$') { throw 'Invalid version.' }
$short = $Matches[1]
$projectVersion = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'app/CarrierSelector.csproj'))).Project.PropertyGroup.Version
if (-not $Lab -and $short -cne $projectVersion) { throw 'Rebuild the portable application first.' }
$target = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $target) { throw 'Use a fresh output directory.' }
[IO.Directory]::CreateDirectory($target) | Out-Null
$versionFile = Join-Path $target 'Pinned.cs'
$program = Join-Path $target 'CarrierPrism.StartCheck.exe'
$dotnet = (Get-Command dotnet.exe).Source
Push-Location -LiteralPath $root
try {
    $sdk = (& $dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^\d+\.\d+\.\d+$') { throw 'Use the SDK from global.json.' }
    $compiler = Join-Path (Split-Path -Parent $dotnet) "sdk/$sdk/Roslyn/bincore/csc.dll"
    $fx = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319'
    $ref = @('mscorlib','System','System.Core','System.Xml','System.Xaml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework')
    $arguments = @($compiler,'/noconfig','/nostdlib+','/nologo','/langversion:15','/utf8output','/codepage:65001','/deterministic+','/checked+','/optimize+','/platform:x64','/target:winexe','/warnaserror+','/win32icon:app/Assets/Brand.ico','/win32manifest:startup/start.manifest',"/out:$program")
    foreach ($assembly in $ref) { $arguments += '/reference:' + (Join-Path $fx "$assembly.dll") }
    @"
using System.Reflection;
[assembly: AssemblyTitle("CarrierPrism · Проверка запуска")]
[assembly: AssemblyProduct("CarrierPrism")]
[assembly: AssemblyFileVersion("$version")]
[assembly: AssemblyVersion("$version")]
namespace PrismCheck {
    internal static class Pinned {
        internal const string Version = "$short";
        internal const string Hash = "$hash";
    }
}
"@ | Set-Content -LiteralPath $versionFile -Encoding utf8NoBOM
    $arguments += @($versionFile,'startup/Check.cs','startup/Window.cs')
    if ($Lab) { $arguments += @('/define:QA','startup/Tests.cs') }
    & $dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Cannot build StartCheck.' }
    Write-Output "CarrierPrism.StartCheck.exe · $short · $hash"
} finally { Pop-Location }
