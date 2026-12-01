param(
    [ValidateSet('Pro', 'FinOffice')][string]$ProductLine,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest

if (-not $IsWindows -or -not [Environment]::Is64BitOperatingSystem) {
    throw 'Die COM-Tests benötigen Windows x64 mit den nativen x86- und x64-Clients.'
}

$repository = Split-Path -Parent $PSScriptRoot
$appOutput = Join-Path $repository 'WawiCallPro.App/bin/Debug/net11.0-windows10.0.19041.0'
$consoleOutput = Join-Path $repository 'WawiCallPro.Console/bin/Debug/net11.0-windows10.0.19041.0'
if (-not $ProductLine) {
    $available = @(@('Pro', 'FinOffice') | Where-Object {
        Test-Path -LiteralPath (Join-Path $appOutput "WawiCallPro.App.$_.exe") -PathType Leaf
    })
    if ($available.Count -ne 1) {
        throw 'Genau einen regulären Debug-Build bereitstellen oder -ProductLine Pro beziehungsweise FinOffice angeben.'
    }
    $ProductLine = $available[0]
}

$executable = Join-Path $appOutput "WawiCallPro.App.$ProductLine.exe"
$dll = [IO.Path]::ChangeExtension($executable, '.dll')
$console = Join-Path $consoleOutput "WawiCallPro.Console.$ProductLine.exe"
foreach ($file in @($executable, $dll, $console)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "App und Konsole zuerst regulär als Debug/$ProductLine bauen. Es fehlt $file."
    }
}
$buildHash = (Get-FileHash -LiteralPath $dll).Hash
if (-not $OutputDirectory) {
    $runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    $OutputDirectory = Join-Path $repository "artifacts/com-feature-suite/$ProductLine/$runId"
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ((Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count -gt 0) {
    throw "Für den Testlauf ist ein neues oder leeres Ergebnisverzeichnis nötig. $output"
}
$null = [IO.Directory]::CreateDirectory($output)

$scenarios = [ordered]@{
    'sip-readiness-and-catalog' = @('-CallCatalog', '-VerifySipReadiness')
    'incoming-call-control' = @('-IncomingControl', '-VerifyDtmf', '-VerifyMicrophone', '-VerifyHold', '-VerifyResume', '-VerifyTransfer', '-VerifyDisconnect')
    'call-history' = @('-History')
}
foreach ($view in 'orders', 'purchases', 'master-data', 'top-items', 'projects', 'open-items', 'payment-behavior', 'revenue-trend') {
    $scenarios.Add("party-$view", @('-PartyView', $view))
}

$suite = [ordered]@{
    Edition = $ProductLine
    Executable = $executable
    DllSha256 = $buildHash
    StartedAtUtc = [DateTimeOffset]::UtcNow
    FinishedAtUtc = $null
    Completed = $false
    PassedChecks = 0
    Scenarios = @()
}
$summary = Join-Path $output 'suite-results.json'
$harness = Join-Path $PSScriptRoot 'test-com-app.ps1'
$powerShell = Join-Path $PSHOME 'pwsh.exe'
Write-Host "COM-Hintergrundtests für Debug/$ProductLine. Ergebnisse unter $output"
foreach ($scenario in $scenarios.GetEnumerator()) {
    $name = $scenario.Key
    $directory = Join-Path $output $name
    $proofPath = Join-Path $directory 'results.json'
    $logPath = Join-Path $output "$name.log"
    $arguments = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $harness, '-ProductLine', $ProductLine,
        '-OutputDirectory', $directory) + $scenario.Value
    $result = [ordered]@{ Name = $name; Passed = $false; Checks = 0; Proof = "$name/results.json"; Log = "$name.log"; Error = $null }
    Write-Host ''
    Write-Host "[$name]"
    try {
        & $powerShell @arguments 2>&1 | ForEach-Object { [string]$_ } | Tee-Object -FilePath $logPath
        $code = $LASTEXITCODE
        if (-not (Test-Path -LiteralPath $proofPath -PathType Leaf)) { throw "Kein Einzelbericht. Prozess-Exitcode $code." }
        $proof = Get-Content -LiteralPath $proofPath -Raw | ConvertFrom-Json
        if ($code -ne 0 -or -not $proof.Completed -or -not $proof.RegistryCleanupConfirmed -or $proof.ForcedServerCleanup -ne 0) {
            throw "Einzeltest oder Bereinigung fehlgeschlagen. Prozess-Exitcode $code. $($proof.Error)"
        }
        if ($proof.Edition -ne $ProductLine -or $proof.DllSha256 -ne $buildHash -or $proof.Executable -ne $executable) {
            throw 'Der Einzelbericht gehört zu einem anderen Build.'
        }
        $result.Checks = @($proof.Checks).Count
        if ($result.Checks -lt 1) { throw 'Der Einzelbericht belegt keine Prüfungen.' }
        $result.Passed = $true
        $suite.PassedChecks += $result.Checks
        $status = "Bestanden ($($result.Checks) Prüfungen)."
    } catch {
        $result.Error = $_.Exception.Message
        $status = "Fehlgeschlagen. $($result.Error) Details in $logPath"
    }
    Add-Content -LiteralPath $logPath -Value $status -Encoding utf8
    Write-Host $status
    $suite.Scenarios += $result
    $suite | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $summary -Encoding utf8
}

$failed = @($suite.Scenarios | Where-Object { -not $_.Passed }).Count
$suite.Completed = $failed -eq 0
$suite.FinishedAtUtc = [DateTimeOffset]::UtcNow
$suite | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $summary -Encoding utf8
Write-Host "$($suite.Scenarios.Count - $failed)/$($suite.Scenarios.Count) Testgruppen bestanden. $($suite.PassedChecks) Prüfungen. Bericht $summary"
if ($failed) { exit 1 }
