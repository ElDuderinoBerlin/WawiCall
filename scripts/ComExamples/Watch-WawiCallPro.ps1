param(
    [ValidateSet('Pro','FinOffice')][string]$ProductLine = 'Pro',
    [ValidateSet('Auto','32','64')][string]$ClientBitness = 'Auto',
    [guid]$CallId,
    [ValidateRange(1,60)][int]$Samples = 10,
    [ValidateRange(100,5000)][int]$IntervalMilliseconds = 500
)

$ErrorActionPreference = 'Stop'
$parameters = @{
    ProductLine = $ProductLine
    ClientBitness = $ClientBitness
    Action = 'watch'
    Samples = $Samples
    IntervalMilliseconds = $IntervalMilliseconds
}
if ($PSBoundParameters.ContainsKey('CallId')) {
    if ($CallId -eq [guid]::Empty) { throw 'CallId must be a non-empty GUID.' }
    $parameters.CallId = $CallId.ToString('D')
}

& (Join-Path $PSScriptRoot 'automation.ps1') @parameters
