#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug',
    [string]$Platform = 'AnyCPU',
    [switch]$VerifyPublish
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $root '.artifacts/build-layout'
New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
$publishRoot = Join-Path $artifacts ("publish-" + [guid]::NewGuid().ToString('N'))

function Add-StalePluginFixtures([string]$Output, [string]$Edition, [string]$Other) {
    [IO.Directory]::CreateDirectory((Join-Path $Output "plugins/WawiCallPro.Plugins.Lexware.$Other/runtimes/x86")) | Out-Null
    [IO.Directory]::CreateDirectory((Join-Path $Output 'plugins/WawiCallPro.Plugins.Dummy')) | Out-Null
    if ($Edition -eq 'Pro') {
        foreach ($relative in @('System.Data.SQLite.dll.config', 'runtimes/win-x64/native/System.Data.SQLite.dll.config')) {
            $file = Join-Path $Output $relative
            if (!(Test-Path -LiteralPath $file)) {
                [IO.Directory]::CreateDirectory((Split-Path -Parent $file)) | Out-Null
                [IO.File]::WriteAllText($file, 'obsolete SQLite configuration')
            }
        }
    }
}

function Assert-EditionOutput([string]$Output, [string]$HostName, [string]$Edition, [string]$Other) {
    if (!(Test-Path -LiteralPath (Join-Path $Output "WawiCallPro.$HostName.$Edition.dll"))) { throw 'Selected host missing.' }
    foreach ($extension in @('exe', 'dll', 'pdb', 'deps.json', 'runtimeconfig.json')) {
        if (Test-Path -LiteralPath (Join-Path $Output "WawiCallPro.$HostName.$Other.$extension")) {
            throw "Stale edition host file: $Output/WawiCallPro.$HostName.$Other.$extension"
        }
    }
    if (!(Get-ChildItem -LiteralPath $Output -Filter 'e_sqlite3.dll' -File -Recurse)) {
        throw "Communications database SQLite runtime missing: $Output"
    }
    $architecture = if ($Platform -in @('x86', 'x64')) { $Platform } else { 'AnyCPU' }
    & (Join-Path $PSScriptRoot 'test-lexware-output.ps1') -OutputDirectory $Output -ProductLine $Edition -Configuration $Configuration -Architecture $architecture
}

$previousConfigDirectory = $env:WAWICALLPRO_CONFIG_DIR
try {
    foreach ($edition in @('Pro','FinOffice','Pro')) {
        $other = if ($edition -eq 'Pro') { 'FinOffice' } else { 'Pro' }
        foreach ($hostName in @('App','Console')) {
            $project = Join-Path $root "WawiCallPro.$hostName/WawiCallPro.$hostName.csproj"
            $legacyFrameworks = @('net10.0-windows10.0.19041.0', 'net10.0-windows', 'net11.0-windows')
            if ($hostName -eq 'Console') { $legacyFrameworks += 'net10.0' }
            foreach ($framework in $legacyFrameworks) {
                $legacyOutput = Join-Path $root "WawiCallPro.$hostName/bin/$Configuration/$framework"
                New-Item -ItemType Directory -Path $legacyOutput -Force | Out-Null
                foreach ($extension in @('exe','dll','pdb','deps.json','runtimeconfig.json')) {
                    Set-Content -LiteralPath (Join-Path $legacyOutput "WawiCallPro.$hostName.legacy-build-layout-fixture.$extension") -Value 'obsolete build output'
                }
            }
            $output = Join-Path $root "WawiCallPro.$hostName/bin/$Configuration/net11.0-windows10.0.19041.0"
            Add-StalePluginFixtures $output $edition $other
            & dotnet build $project -c $Configuration "-p:Platform=$Platform" "-p:LexwareProductLine=$edition" -p:WawiRegisterDebugCom=false --nologo --verbosity minimal |
                Set-Content -LiteralPath (Join-Path $artifacts "$hostName-$edition-build.log") -Encoding utf8
            if ($LASTEXITCODE -ne 0) { throw "Build failed: $hostName/$edition" }
            foreach ($framework in $legacyFrameworks) {
                $legacyOutput = Join-Path $root "WawiCallPro.$hostName/bin/$Configuration/$framework"
                foreach ($extension in @('exe','dll','pdb','deps.json','runtimeconfig.json')) {
                    if (Get-ChildItem -LiteralPath $legacyOutput -Filter "WawiCallPro.$hostName*.$extension") {
                        throw "Legacy host entry point remains: $hostName/$framework"
                    }
                }
            }
            Assert-EditionOutput $output $hostName $edition $other
            $plugins = @(Get-ChildItem -LiteralPath (Join-Path $output 'plugins') -Directory |
                Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName ($_.Name + '.dll')) })
            $expectedPlugins = @("WawiCallPro.Plugins.Lexware.$edition")
            if ($Configuration -eq 'Debug') { $expectedPlugins += 'WawiCallPro.Plugins.JtlWawi' }
            if (Compare-Object $expectedPlugins @($plugins.Name)) {
                throw "Unexpected product plugins: $($plugins.Name -join ', ')"
            }
            $env:WAWICALLPRO_CONFIG_DIR = Join-Path $artifacts "diagnostic-config/$hostName-$edition"
            $diagnosticText = & dotnet (Join-Path $output "WawiCallPro.$hostName.$edition.dll") --diagnostics
            if ($LASTEXITCODE -ne 0) { throw 'Host diagnostic failed.' }
            $diagnosticText | Set-Content -LiteralPath (Join-Path $artifacts "$hostName-$edition-diagnostics.json") -Encoding utf8
            $diagnostic = $diagnosticText | ConvertFrom-Json
            if (!$diagnostic.HostStarted -or !$diagnostic.PluginLoaded -or $diagnostic.ProductLine -ne $edition) { throw 'Wrong edition runtime graph.' }
        }
        & (Join-Path $PSScriptRoot 'test-plugin-deployment.ps1') -ProductLine $edition -Configuration $Configuration |
            Set-Content -LiteralPath (Join-Path $artifacts "deployment-$edition.log") -Encoding utf8
        Write-Output "Shared output and edition replacement passed: $edition/$Configuration"
    }
    if ($VerifyPublish) {
        foreach ($edition in @('Pro','FinOffice','Pro')) {
            $other = if ($edition -eq 'Pro') { 'FinOffice' } else { 'Pro' }
            foreach ($hostName in @('App','Console')) {
                $project = Join-Path $root "WawiCallPro.$hostName/WawiCallPro.$hostName.csproj"
                $output = Join-Path $publishRoot $hostName
                Add-StalePluginFixtures $output $edition $other
                & dotnet publish $project -c $Configuration "-p:Platform=$Platform" "-p:LexwareProductLine=$edition" -p:WawiUseVelopackAppSettings=true -p:WawiRegisterDebugCom=false --self-contained false --nologo --verbosity minimal -o $output |
                    Set-Content -LiteralPath (Join-Path $artifacts "$hostName-$edition-publish.log") -Encoding utf8
                if ($LASTEXITCODE -ne 0) { throw "Publish failed: $hostName/$edition" }
                Assert-EditionOutput $output $hostName $edition $other
            }
            & (Join-Path $PSScriptRoot 'test-plugin-deployment.ps1') -ProductLine $edition -Configuration $Configuration -HostOutputRoot $publishRoot |
                Set-Content -LiteralPath (Join-Path $artifacts "publish-deployment-$edition.log") -Encoding utf8
            Write-Output "Shared publish output and edition replacement passed: $edition/$Configuration"
        }
    }
} finally { $env:WAWICALLPRO_CONFIG_DIR = $previousConfigDirectory }
