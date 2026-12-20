#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaseZip,
    [string]$PythonPackage="",
    [string]$WheelDirectory="",
    [switch]$VerifySource,
    [switch]$SkipPortableCheck
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$here = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -ne 'X64') {throw 'Use Windows x64.'}
$env:CS_ORIGIN=(Get-Item -LiteralPath $BaseZip).FullName
if ((Get-FileHash -LiteralPath $env:CS_ORIGIN -Algorithm SHA256).Hash -ne '7fbae4b4428484866701b15244394f0056943c43825158255731bafe60efb880') {
    throw 'CarrierSelector-v7.0.1-Windows-x64.zip does not match the stock release.'
}
if ($PythonPackage) {$PythonPackage=(Get-Item -LiteralPath $PythonPackage).FullName}
if ($WheelDirectory) {$WheelDirectory=(Get-Item -LiteralPath $WheelDirectory).FullName}
function Invoke-VerifiedTool([string]$Command,[string[]]$ToolArguments) {
    & $Command @ToolArguments
    if($LASTEXITCODE -ne 0){throw "Tool failed ($LASTEXITCODE) $Command"}
}
Push-Location -LiteralPath $here
try {
    foreach ($relative in @('artifacts/rebuilt','artifacts/package','tmp/kit315','app/bin','app/obj')) {
        if(Test-Path -LiteralPath $relative) {throw "Expected a new source folder. Already exists $relative"}
    }
    if ($VerifySource) {
        # Verify the exact clean release tree. Manifest entries are never used as paths.
        $digests=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        foreach($line in Get-Content -LiteralPath 'Source.sha256' -Encoding utf8) {
            if($line -cnotmatch '^([a-f0-9]{64})  (.+)$'){throw 'Invalid Source.sha256 record.'}
            $digests.Add($Matches[2],$Matches[1])
        }
        foreach($file in Get-ChildItem -LiteralPath $here -Recurse -File -Force) {
            $name=[IO.Path]::GetRelativePath($here,$file.FullName).Replace('\','/')
            if($name -ceq 'Source.sha256'){continue}
            if(-not $digests.ContainsKey($name)){throw "Unexpected file in source tree $name"}
            if((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $digests[$name]){
                throw "Source hash mismatch $name"
            }
            [void]$digests.Remove($name)
        }
        if($digests.Count){throw "Missing source files $($digests.Keys -join ', ')"}
        Write-Output 'Source.sha256 verified'
    }
    $work=Join-Path $here 'tmp'
    foreach ($dir in @('tmp','tmp/run','tmp/dotnet-home','tmp/pyinstaller','tmp/bundles')) {
        [void][IO.Directory]::CreateDirectory((Join-Path $here $dir))
    }
    $env:TMP=Join-Path $work 'run'
    $env:TEMP=$env:TMP
    $env:DOTNET_NOLOGO='1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    $env:DOTNET_CLI_HOME=Join-Path $work 'dotnet-home'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $work 'bundles'
    $env:PYTHONDONTWRITEBYTECODE='1'
    $env:PYTHONHASHSEED='0'
    $env:PYTHONNOUSERSITE='1'
    $env:PYTHONUTF8='1'
    $env:PYTHONIOENCODING='utf-8'
    $env:PYTHONPATH=$null
    $env:PYTHONHOME=$null
    $env:PYINSTALLER_CONFIG_DIR=Join-Path $work 'pyinstaller'
    $env:USBMUXD_SOCKET_ADDRESS='127.0.0.1:0'
    $env:CARRIER_CDN_OFFLINE='1'
    $env:CS_N=$here
    $env:CS_W=(Get-Item -LiteralPath '..').FullName
    $env:CS_SOURCE='build/forum801/source'
    $sdk=(Get-Command dotnet -CommandType Application |Select-Object -First 1).Source
    $version=(& $sdk --version)
    if($LASTEXITCODE -ne 0 -or $version -notmatch '^11\.0\.1\d\d$'){throw 'Install .NET SDK 11.0.101 x64.'}
    if(-not $PythonPackage){
        $PythonPackage=Join-Path $work 'python.3.15.3.nupkg'
        Invoke-WebRequest -Uri 'https://api.nuget.org/v3-flatcontainer/python/3.15.3/python.3.15.3.nupkg' -OutFile $PythonPackage
    }
    if ((Get-FileHash -LiteralPath $PythonPackage -Algorithm SHA256).Hash -ne 'eab0df8436d8edef599d8fabdc24364698441c26e066aa8428d29dba0c6de7b4') {
        throw 'Unexpected CPython 3.15.3 NuGet package'
    }
    Invoke-VerifiedTool $sdk @('nuget','verify',$PythonPackage,'--all')
    $kit=Join-Path $work 'kit315'
    [void][IO.Directory]::CreateDirectory($kit)
    $archive=[IO.Compression.ZipFile]::OpenRead($PythonPackage)
    try{
        foreach($item in $archive.Entries) {
            if(-not $item.FullName.StartsWith('tools/',[StringComparison]::Ordinal) -or $item.Name.Length -eq 0){continue}
            $relative=$item.FullName.Substring(6)
            $out=[IO.Path]::GetFullPath([IO.Path]::Combine($kit,$relative))
            if($relative.Contains(':') -or -not $out.StartsWith($kit+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid kit path'}
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($item,$out,$false)
        }
    } finally {$archive.Dispose()}
    $py=Join-Path $kit 'python.exe'
    $env:CS_PY=$py
    $pip=@('-B','-m','pip','--isolated','--disable-pip-version-check','install','--only-binary=:all:','--no-compile','--require-hashes','--no-warn-script-location','-r','dev/requirements-315.lock')
    if($WheelDirectory){$pip+=@('--no-index','--find-links',$WheelDirectory)}
    else{$pip+=@('--index-url','https://pypi.org/simple')}
    Invoke-VerifiedTool $py $pip
    Invoke-VerifiedTool $py @('-B','-m','pip','--isolated','check')
    Invoke-VerifiedTool $py @('-B','-u','qa/release_info.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/edge81.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/privacy_checks.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/service_host.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/pipeline.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/bundle_paths.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/reconnect.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/signatures.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/future_releases.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/reference_checks.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/reference_flow.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/companion.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/update_bindings.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/guide82.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/sample_checks.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/tablets.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/versions_cache.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/ota_source.py')
    Invoke-VerifiedTool $py @('-B','-u','qa/ios_menu.py')
    Invoke-VerifiedTool $py @('-B','-u','-m','PyInstaller','--clean','--noconfirm','--distpath','tmp/pi315-dist','--workpath','tmp/pi315a','dev/adapter.spec')
    Invoke-VerifiedTool $py @('-B','-u','dev/bundle315.py')
    Invoke-VerifiedTool $sdk @('restore','app/CarrierSelector.csproj','-r','win-x64','--configfile','NuGet.Config')
    Invoke-VerifiedTool $sdk @('publish','app/CarrierSelector.csproj','-c','Release','-r','win-x64','--no-restore','-o','artifacts/rebuilt')
    Invoke-VerifiedTool $py @('-B','-u','qa/release_info.py','--exe','artifacts/rebuilt/CarrierPrism.exe')
    Invoke-VerifiedTool $py @('-B','-u','dev/portable82.py','artifacts/rebuilt/CarrierPrism.exe','artifacts/package')
    if(-not $SkipPortableCheck){
        Invoke-VerifiedTool $py @('-B','-u','qa/portable.py','portable_test','artifacts/package/CarrierPrism-8.9.0-Portable-Windows-x64.zip')
    }
    Write-Output 'Ready in artifacts\package'
} finally {Pop-Location}
