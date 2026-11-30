[CmdletBinding()]
param(
    [ValidateSet('Pro', 'FinOffice')]
    [string[]]$ProductLine,
    # Use after scripts/build-debug.ps1 has built the same product line.
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Release.Common.psm1') -Force
$repositoryRoot = Split-Path $PSScriptRoot -Parent
if (!$ProductLine) { $ProductLine = @((Get-SolutionBuildDefaults).ProductLine) }

# Window-free test projects only. WawiCallPro.App.Tests creates forms and remains a separately agreed GUI run.
$commonProjects = @(
    'WawiCallPro.Core.Tests\WawiCallPro.Core.Tests.csproj',
    'WawiCallPro.Interfaces.Tests\WawiCallPro.Interfaces.Tests.csproj',
    'WawiCallPro.Telephony.Tests\WawiCallPro.Telephony.Tests.csproj',
    'WawiCallPro.Utilities.Tests\WawiCallPro.Utilities.Tests.csproj',
    'WawiCallPro.Database.Tests\WawiCallPro.Database.Tests.csproj',
    'WawiCallPro.Office.Tests\WawiCallPro.Office.Tests.csproj',
    'WawiCallPro.Automation.Tests\WawiCallPro.Automation.Tests.csproj',
    'WawiCallPro.Console.Tests\WawiCallPro.Console.Tests.csproj',
    'Tools\StripDxLicenseInformation.Tests\StripDxLicenseInformation.Tests.csproj'
)
$artifactDirectory = Join-Path $repositoryRoot '.artifacts\tests'
New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null

$failures = @()
foreach ($selectedProductLine in $ProductLine) {
    $projects = $commonProjects + "WawiCallPro.Plugins.Lexware.$selectedProductLine.Tests\WawiCallPro.Plugins.Lexware.$selectedProductLine.Tests.csproj"
    foreach ($relativeProject in $projects) {
        $project = Join-Path $repositoryRoot $relativeProject
        $name = [IO.Path]::GetFileNameWithoutExtension($project)
        $arguments = @('test', $project, '-c', 'Debug', "-p:LexwareProductLine=$selectedProductLine",
            '-p:WawiRegisterDebugCom=false', '--nologo', '--no-progress')
        if ($NoBuild) { $arguments += '--no-build' }
        & dotnet @arguments | Tee-Object -FilePath (Join-Path $artifactDirectory "$selectedProductLine-$name.log")
        if ($LASTEXITCODE -ne 0) { $failures += "$selectedProductLine/$name" }
    }
}

if ($failures.Count -ne 0) { throw "Fehlgeschlagene Testprojekte: $($failures -join ', ')" }
Write-Output "Alle fensterlosen Testprojekte bestanden: $($ProductLine -join ', ')"
