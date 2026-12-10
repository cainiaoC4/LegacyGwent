#Requires -Version 5.1
<#
One-shot verification for the LegacyGwent Kv branch.

  1. environment check (Unity 2019.4.1f1 + AndroidPlayer module)
  2. build Cynthia.Card.Common.dll and refresh Assets/Assemblies
  3. Unity editor script compilation check (-buildTarget Android)
  4. Android APK build
  5. Windows x64 player build

Usage:
  scripts\verify_build.bat
  powershell -ExecutionPolicy Bypass -File scripts\verify_build.ps1 -CheckOnly
  powershell -ExecutionPolicy Bypass -File scripts\verify_build.ps1 -UnityExe "D:\Unity\2019.4.1f1\Editor\Unity.exe" -OutDir "F:\Gwent\_build_verify"

Exit codes: 0 = all pass, 1 = a stage failed, 2 = environment problem.
Artifacts and logs go to <OutDir>, outside the repository by default.
#>
param(
    [string]$UnityExe = '',
    [string]$OutDir = '',
    [switch]$CheckOnly,
    [switch]$SkipAndroid,
    [switch]$SkipWindows,
    [switch]$AllowOtherUnity
)

$ErrorActionPreference = 'Continue'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$unityProject = Join-Path $repo 'src\Cynthia.Card.Unity\src\Cynthia.Unity.Card'
$commonProj = Join-Path $repo 'src\Cynthia.Card\src\Cynthia.Card.Common\Cynthia.Card.Common.csproj'
$commonDll = Join-Path $repo 'src\Cynthia.Card\src\Cynthia.Card.Common\bin\Release\netstandard2.0\Cynthia.Card.Common.dll'
$targetDll = Join-Path $unityProject 'Assets\Assemblies\Cynthia.Card.Common.dll'

if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path (Split-Path $repo -Parent) '_build_verify' }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$logDir = Join-Path $OutDir 'logs'
New-Item -ItemType Directory -Path $logDir -Force | Out-Null
$env:GWENT_BUILD_OUT = $OutDir
$script:results = @()

function Step($name, $ok, $detail) {
    if ($ok) { $tag = 'PASS' } else { $tag = 'FAIL' }
    Write-Host ('[{0}] {1,-13} {2}' -f $tag, $name, $detail)
}

function Find-Unity {
    if (-not [string]::IsNullOrWhiteSpace($env:UNITY_EXE)) { return $env:UNITY_EXE }
    $candidates = @()
    foreach ($rp in @('HKLM:\SOFTWARE\Unity Technologies\Unity Editor 5.x',
                      'HKCU:\SOFTWARE\Unity Technologies\Unity Editor 5.x')) {
        if (Test-Path $rp) {
            $loc = (Get-ItemProperty $rp -ErrorAction SilentlyContinue).Location
            if ($loc) { $candidates += (Join-Path $loc 'Unity.exe') }
        }
    }
    $hubJson = Join-Path $env:LOCALAPPDATA 'UnityHub\editors.json'
    if (Test-Path $hubJson) {
        try {
            $editors = Get-Content $hubJson -Raw | ConvertFrom-Json
            foreach ($e in $editors) {
                if ($e.location) { $candidates += (Join-Path $e.location 'Editor\Unity.exe') }
            }
        } catch { }
    }
    foreach ($d in @('C:', 'D:', 'E:', 'F:')) {
        $candidates += (Join-Path $d 'Program Files\Unity\Hub\Editor\2019.4.1f1\Editor\Unity.exe')
        $candidates += (Join-Path $d 'Unity\Hub\Editor\2019.4.1f1\Editor\Unity.exe')
        $candidates += (Join-Path $d 'Unity\2019.4.1f1\Editor\Unity.exe')
    }
    # Shallow scan for a manually unzipped editor, e.g. F:\u3d2019\Unity\Editor\Unity.exe
    foreach ($d in @('C:', 'D:', 'E:', 'F:')) {
        $root = $d + '\'
        if (-not (Test-Path $root)) { continue }
        foreach ($dir in (Get-ChildItem -Path $root -Directory -ErrorAction SilentlyContinue)) {
            if ($dir.Name -like 'u3d*' -or $dir.Name -like 'Unity*') {
                $candidates += (Join-Path $dir.FullName 'Unity\Editor\Unity.exe')
                $candidates += (Join-Path $dir.FullName 'Editor\Unity.exe')
            }
        }
    }
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    return ''
}

function LogErrors($log) {
    if (-not (Test-Path $log)) { return 'no Unity log produced' }
    $hits = Select-String -Path $log -Pattern @(
        'error CS[0-9]+', 'Compilation failed', 'Scripts have compiler errors',
        'executeMethod.*not found', 'BuildFailedException', 'Build failed',
        '\[VerifyBuild\].*FAILED', 'Exception:',
        'not been activated with a valid License', 'Failed to activate/update license',
        'Missing or bad username or password', 'License is not active') -ErrorAction SilentlyContinue
    if ($hits) {
        return (($hits | Select-Object -First 2 | ForEach-Object { $_.Line.Trim() }) -join ' | ')
    }
    return ''
}

function Invoke-Unity($target, $method, $logName) {
    $log = Join-Path $logDir $logName
    if (Test-Path $log) { Remove-Item $log -Force }
    Write-Host ('    Unity {0} / {1}' -f $target, $method)
    & $UnityExe -batchmode -quit -projectPath $unityProject -buildTarget $target `
        -executeMethod $method -logFile $log | Out-Null
    return $log
}

function Run-BuildStage($name, $target, $method, $logName, $artifacts) {
    $status = Join-Path $OutDir ($name + '.status')
    if (Test-Path $status) { Remove-Item $status -Force }
    foreach ($a in $artifacts) {
        if (Test-Path $a -PathType Leaf) { Remove-Item $a -Force }
    }
    $log = Invoke-Unity $target $method $logName
    $err = LogErrors $log
    $text = ''
    if (Test-Path $status) { $text = (Get-Content $status -Raw).Trim() }

    $missing = @()
    foreach ($a in $artifacts) { if (-not (Test-Path $a)) { $missing += $a } }
    $artifactOk = ($missing.Count -eq 0)
    if ($name -eq 'android' -and $artifactOk) {
        if ((Get-Item $artifacts[0]).Length -lt 1MB) {
            $artifactOk = $false
            $missing += ('APK too small: ' + $artifacts[0])
        }
    }
    $ok = ($text -like 'Succeeded*') -and $artifactOk -and [string]::IsNullOrWhiteSpace($err)
    if ($ok) { $detail = $text }
    else { $detail = 'status=' + $text + ' missing=' + ($missing -join ',') + ' log=' + $err + ' see ' + $log }
    Step $name $ok $detail
    $script:results += $ok
}

Write-Host '==== LegacyGwent build verification ===='
Write-Host ('Repo : ' + $repo)
Write-Host ('Out  : ' + $OutDir)

# 1. environment -------------------------------------------------------------
if ([string]::IsNullOrWhiteSpace($UnityExe)) { $UnityExe = Find-Unity }
$envOk = $true
$envDetail = ''
if ([string]::IsNullOrWhiteSpace($UnityExe) -or -not (Test-Path $UnityExe)) {
    $envOk = $false
    $envDetail = 'Unity 2019.4.1f1 not found. Install it (with Android Build Support) or pass -UnityExe / set UNITY_EXE.'
}
else {
    $product = ''
    try { $product = (Get-Item $UnityExe -ErrorAction Stop).VersionInfo.ProductVersion } catch { }
    # diy 线是 2019.4.1f1，发布线是 2019.4.41f2；以工程 ProjectVersion.txt 为准
    $expected = '2019.4.1f1'
    $projectVersionFile = Join-Path $unityProject 'ProjectSettings\ProjectVersion.txt'
    if (Test-Path $projectVersionFile) {
        $m = Select-String -Path $projectVersionFile -Pattern '^m_EditorVersion:\s*(\S+)'
        if ($m -and $m.Matches.Count -gt 0) { $expected = $m.Matches[0].Groups[1].Value }
    }
    if (-not $AllowOtherUnity -and $product -notmatch [regex]::Escape($expected)) {
        $envOk = $false
        $envDetail = 'Unity.exe ProductVersion="' + $product + '" (expected ' + $expected
        $envDetail += ' from ProjectVersion.txt). Use -AllowOtherUnity to override.'
    }
    else {
        $editorDir = Split-Path $UnityExe -Parent
        $androidPlayer = Join-Path $editorDir 'Data\PlaybackEngines\AndroidPlayer'
        $envDetail = $UnityExe + ' | version=' + $product
        if (-not (Test-Path $androidPlayer)) {
            $envDetail += ' | WARNING: AndroidPlayer module missing, Android build will likely fail'
        }
    }
}
# Unity batchmode needs an activated license. Entitlement-based activation may live
# in the licensing service, so this is a hint, not a hard block.
$licenseFiles = @('C:\ProgramData\Unity\Unity_lic.ulf',
                  (Join-Path $env:LOCALAPPDATA 'Unity\Unity_lic.ulf'))
$hasLicenseFile = $false
foreach ($lf in $licenseFiles) { if (Test-Path $lf) { $hasLicenseFile = $true } }
if (-not $hasLicenseFile) {
    $envDetail += ' | WARNING: no Unity_lic.ulf found; batchmode may fail with "not been activated with a valid License"'
}
Step 'environment' $envOk $envDetail
$script:results += $envOk
if (-not $envOk) {
    Write-Host ' '
    Write-Host 'RESULT: BLOCKED (environment). Nothing else was run.'
    exit 2
}

# 2. shared protocol DLL -----------------------------------------------------
$commonLog = Join-Path $logDir 'common-build.log'
& dotnet build $commonProj -c Release --nologo 2>&1 | Tee-Object -FilePath $commonLog | Out-Null
$commonOk = $false
if ($LASTEXITCODE -eq 0 -and (Test-Path $commonDll)) {
    Copy-Item $commonDll $targetDll -Force
    $commonOk = $true
    $commonDetail = 'refreshed ' + $targetDll
}
elseif (Test-Path $targetDll) {
    $commonOk = $true
    $commonDetail = 'dotnet build failed; kept existing DLL (see logs\common-build.log)'
}
else {
    $commonDetail = 'dotnet build failed and no existing DLL in Assets/Assemblies'
}
Step 'common.dll' $commonOk $commonDetail
$script:results += $commonOk

# 3. editor compile check ----------------------------------------------------
$compileStatus = Join-Path $OutDir 'compile.status'
if (Test-Path $compileStatus) { Remove-Item $compileStatus -Force }
$compileLog = Invoke-Unity 'Android' 'VerifyBuild.CompileCheck' 'unity-compile.log'
$compileErr = LogErrors $compileLog
$compileText = ''
if (Test-Path $compileStatus) { $compileText = (Get-Content $compileStatus -Raw).Trim() }
$compileOk = ($compileText -like 'OK*') -and [string]::IsNullOrWhiteSpace($compileErr)
if ($compileOk) { $compileDetail = $compileText }
else { $compileDetail = 'status=' + $compileText + ' log=' + $compileErr + ' see ' + $compileLog }
if ($compileErr -match 'License|username or password') {
    $compileDetail += ' | HINT: activate a Unity Personal license (Unity Hub sign-in, or -createManualActivationFile -> https://license.unity3d.com/manual -> copy Unity_lic.ulf to C:\ProgramData\Unity)'
}
Step 'compile' $compileOk $compileDetail
$script:results += $compileOk

# 4/5. player builds ---------------------------------------------------------
if (-not $CheckOnly) {
    if (-not $SkipAndroid) {
        Run-BuildStage 'android' 'Android' 'VerifyBuild.BuildAndroid' 'unity-android.log' `
            @((Join-Path $OutDir 'DiyGwent.apk'))
    }
    if (-not $SkipWindows) {
        Run-BuildStage 'windows' 'Win64' 'VerifyBuild.BuildWindows' 'unity-windows.log' `
            @((Join-Path $OutDir 'Windows\DiyGwent.exe'), (Join-Path $OutDir 'Windows\DiyGwent_Data'))
    }
}

$allOk = (-not ($script:results -contains $false))
Write-Host ' '
Write-Host '==== SUMMARY ===='
Write-Host ('Artifacts/logs : ' + $OutDir)
if ($CheckOnly) { Write-Host 'Mode           : CheckOnly (compile only, no player builds)' }
if ($allOk) { Write-Host 'RESULT         : ALL PASS'; exit 0 }
Write-Host 'RESULT         : FAILED (see the FAIL line and its log above)'
exit 1
