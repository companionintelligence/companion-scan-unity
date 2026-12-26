#Requires -Version 7.2
# Exercise the launcher and report checks in isolation. No Unity installation is needed.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../run-unity-tests.ps1"
Write-Host 'Checking PowerShell with synthetic report fixtures only. No Unity tests run in this job.'

function Assert-Rejected([string] $Reason, [scriptblock] $Test) {
    try { & $Test } catch {
        if ($_.Exception.Message -notmatch $Reason) { throw }
        return
    }
    throw "Expected failure matching '$Reason'."
}

$fixture = Join-Path ([IO.Path]::GetTempPath()) "Unity fixtures $([Guid]::NewGuid())"
$null = New-Item -ItemType Directory -Path $fixture
try {
    foreach ($mode in 'EditMode', 'PlayMode') {
        $start = New-UnityStartInfo 'Unity.exe' $fixture $mode $fixture
        $argsList = $start.ArgumentList
        if ($argsList -notcontains '-runTests' -or $argsList -notcontains '-batchmode' -or
            $argsList -notcontains '-force-d3d11' -or $argsList -match '^-(nographics|quit|testFilter|testCategory|assemblyNames)$' -or
            $argsList[$argsList.IndexOf('-projectPath') + 1] -ne $fixture -or
            $argsList[$argsList.IndexOf('-testPlatform') + 1] -ne $mode -or
            $argsList[$argsList.IndexOf('-testResults') + 1] -ne (Join-Path $fixture "$mode.xml") -or
            $start.Environment['CompanionScan_TEST_ARTIFACTS'] -ne $fixture) {
            throw "Unexpected native $mode invocation."
        }
    }
    $failed = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $failed.Arguments = '-NoProfile -NonInteractive -Command "exit 2"'
    Assert-Rejected 'exited with code 2' { Invoke-UnitySuite $failed 'EditMode' }

    $revision = '6000.0.0f1 (123456789abc)'
    $log = Join-Path $fixture 'PlayMode.log'
    $xml = Join-Path $fixture 'PlayMode.xml'
    $screenshot = Join-Path $fixture 'qa_xr_scene.png'
    $rendered = "Unity Editor version:    $revision`n    Renderer: Example GPU"
    $report = @'
<test-run result="Passed" total="3" passed="2" failed="0" skipped="1" inconclusive="0">
  <test-suite>
    <properties><property name="platform" value="PlayMode"/></properties>
    <test-suite type="Assembly" name="CompanionScan.Replay.Tests.PlayMode.dll">
      <test-case name="Replay" result="Passed"/>
    </test-suite>
    <test-suite type="Assembly" name="CompanionScan.Tests.dll">
      <test-case name="QaXrScene_CapturesControllersAndAnchors" result="Passed"/>
      <test-case name="Optional" result="Skipped"/>
    </test-suite>
  </test-suite>
</test-run>
'@
    function Check-Report { Assert-UnityReport 'PlayMode' $fixture $revision }
    Set-Content -LiteralPath $log -Value $rendered
    Set-Content -LiteralPath $xml -Value $report
    Assert-Rejected 'XR scene screenshot' { Check-Report }
    Set-Content -LiteralPath $screenshot -Value 'fixture'
    Check-Report
    foreach ($renderer in 'Null Device', 'Microsoft Basic Render Driver', 'WARP') {
        Set-Content -LiteralPath $log -Value $rendered.Replace('Example GPU', $renderer)
        Assert-Rejected 'hardware graphics' { Check-Report }
    }
    Set-Content -LiteralPath $log -Value $rendered
    Assert-Rejected 'exact editor revision' { Assert-UnityReport 'PlayMode' $fixture 'wrong' }
    Set-Content -LiteralPath $xml -Value $report.Replace('value="PlayMode"', 'value="EditMode"')
    Assert-Rejected 'Wrong test platform' { Check-Report }
    Set-Content -LiteralPath $xml -Value $report.Replace('CompanionScan.Replay', 'Other')
    Assert-Rejected 'missing passing tests' { Check-Report }
    foreach ($bad in $report.Replace('total="3"', 'total="4"'), $report.Replace('failed="0"', 'failed="1"'),
             $report.Replace('result="Skipped"', 'result="Failed"'), $report.Replace('inconclusive="0"', 'inconclusive="1"')) {
        Set-Content -LiteralPath $xml -Value $bad
        Assert-Rejected 'complete passing' { Check-Report }
    }
    Write-Host 'Native Unity launcher and result checks passed.'
} finally {
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
