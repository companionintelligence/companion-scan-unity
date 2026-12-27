#Requires -Version 7.2
# Run the two full unit suites using the runner account's installed, licensed editor.
[CmdletBinding()]
param(
    [string] $ArtifactsPath = (Join-Path ([IO.Path]::GetTempPath()) "unity-$([Guid]::NewGuid())")
)
$ErrorActionPreference = 'Stop'

function Assert-UnityReport([string] $Mode, [string] $Directory, [string] $Revision) {
    $log = Join-Path $Directory "$Mode.log"
    $editor = Select-String -LiteralPath $log -Pattern '^Unity Editor version:\s*(.+)$' | Select-Object -First 1
    if (!$editor -or $editor.Matches[0].Groups[1].Value.Trim() -ne $Revision) {
        throw "$Mode did not run on the exact editor revision in ProjectVersion.txt."
    }
    $gpu = Select-String -LiteralPath $log -Pattern '^\s*Renderer:\s*(.+)$' | Select-Object -First 1
    if (!$gpu -or $gpu.Line -match 'Null|Microsoft Basic|Remote Display|WARP|Software|SwiftShader|llvmpipe') {
        throw "$Mode did not initialize a hardware graphics device. Check the interactive GPU session."
    }

    # Unity can exit without producing results after an import, licensing or editor failure.
    $reader = [Xml.XmlReader]::Create((Join-Path $Directory "$Mode.xml"))
    try {
        $report = [Xml.XmlDocument]::new()
        $report.Load($reader)
    } finally {
        $reader.Dispose()
    }
    $run = $report.SelectSingleNode('/test-run')
    $platform = $run.SelectSingleNode('test-suite/properties/property[@name="platform"]')
    if (!$platform -or $platform.value -ne $Mode) { throw "Wrong test platform in $Mode.xml." }
    $cases = $run.SelectNodes('.//test-case')
    $passed = $run.SelectNodes('.//test-case[@result="Passed"]').Count
    $skipped = $run.SelectNodes('.//test-case[@result="Skipped"]').Count
    if ($run.result -ne 'Passed' -or $run.failed -ne '0' -or $run.inconclusive -ne '0' -or
        $passed -lt 1 -or $passed -ne [int]$run.passed -or $skipped -ne [int]$run.skipped -or
        $cases.Count -ne [int]$run.total -or $cases.Count -ne ($passed + $skipped)) {
        throw "$Mode did not produce a complete passing test report. Check $Mode.xml."
    }

    # Detect a missing test assembly even when the other assemblies pass.
    $expected = if ($Mode -eq 'EditMode') {
        'Companion.Spatial.Tests', 'CompanionScan.Core.Tests', 'CompanionScan.Replay.Tests.Editor',
        'CompanionScan.Tests.Editor', 'CompanionScan.Tests.Editor.Characterization'
    } else {
        'CompanionScan.Replay.Tests.PlayMode', 'CompanionScan.Tests'
    }
    foreach ($assembly in $expected) {
        if (!$run.SelectSingleNode(".//test-suite[@type='Assembly' and @name='$assembly.dll']//test-case[@result='Passed']")) {
            throw "$Mode is missing passing tests from $assembly.dll."
        }
    }
    if ($Mode -eq 'PlayMode') {
        $screenshot = Join-Path $Directory 'qa_xr_scene.png'
        if (!$run.SelectSingleNode(".//test-case[@name='QaXrScene_CapturesControllersAndAnchors' and @result='Passed']") -or
            !(Test-Path -LiteralPath $screenshot -PathType Leaf) -or (Get-Item -LiteralPath $screenshot).Length -eq 0) {
            throw 'PlayMode did not capture the XR scene screenshot.'
        }
    }
    Write-Host "$Mode passed $passed tests ($skipped skipped by the suite)."
}

function New-UnityStartInfo([string] $Editor, [string] $Project, [string] $Mode, [string] $Directory) {
    $start = [Diagnostics.ProcessStartInfo]::new($Editor)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = $Project
    $start.Environment['CompanionScan_TEST_ARTIFACTS'] = $Directory
    # Keep graphics enabled. -quit would let the editor exit before asynchronous tests finish.
    foreach ($arg in @('-batchmode', '-force-d3d11', '-buildTarget', 'win64', '-projectPath', $Project,
                       '-runTests', '-testPlatform', $Mode, '-testResults', (Join-Path $Directory "$Mode.xml"),
                       '-logFile', (Join-Path $Directory "$Mode.log"))) {
        $start.ArgumentList.Add($arg)
    }
    return $start
}

function Invoke-UnitySuite([Diagnostics.ProcessStartInfo] $Start, [string] $Mode) {
    $process = [Diagnostics.Process]::Start($Start)
    try {
        if (!$process.WaitForExit(45 * 60 * 1000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "$Mode timed out after 45 minutes."
        }
        if ($process.ExitCode -ne 0) {
            throw "Unity exited with code $($process.ExitCode). Inspect $Mode.xml or the runner's private $Mode.log."
        }
    } finally {
        $process.Dispose()
    }
}

# The regression tests dot-source the functions without launching Unity.
if ($MyInvocation.InvocationName -eq '.') { return }
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64' -or
    [Diagnostics.Process]::GetCurrentProcess().SessionId -eq 0) {
    throw 'Run under the licensed runner account in an interactive Windows x64 desktop session with GPU access.'
}
$project = (Resolve-Path "$PSScriptRoot/../..").Path
$versionFile = Get-Content -LiteralPath (Join-Path $project 'ProjectSettings/ProjectVersion.txt') -Raw
if ($versionFile -notmatch '(?m)^m_EditorVersionWithRevision:\s*((\d+\.\d+\.\d+[abfp]\d+) \([a-f0-9]+\))\s*$') {
    throw 'Missing or malformed m_EditorVersionWithRevision.'
}
$revision = $Matches[1]
$version = $Matches[2]
if ($versionFile -notmatch "(?m)^m_EditorVersion:\s*$([Regex]::Escape($version))\s*$") {
    throw 'Inconsistent Unity version in ProjectVersion.txt.'
}
$editor = $env:UNITY_EDITOR_PATH ?? (Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe")
if (!(Test-Path -LiteralPath $editor -PathType Leaf)) {
    throw "Install Unity $revision with Unity Hub or set UNITY_EDITOR_PATH to its Unity.exe."
}
# A reused self-hosted workspace must never supply results or screenshots from an earlier run.
$directory = (New-Item -ItemType Directory -Path $ArtifactsPath).FullName
Write-Host "Unity reports, screenshots and private editor logs in $directory"
$failures = @()
foreach ($mode in 'EditMode', 'PlayMode') {
    try {
        $start = New-UnityStartInfo $editor $project $mode $directory
        Invoke-UnitySuite $start $mode
        Assert-UnityReport $mode $directory $revision
    } catch {
        $failures += "$mode failed. $($_.Exception.Message)"
    }
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
