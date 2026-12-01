param(
    [ValidateSet('Pro','FinOffice')][string]$ProductLine = 'Pro',
    [ValidateSet('Auto','32','64')][string]$ClientBitness = 'Auto',
    [guid]$CallId,
    [switch]$Incoming,
    [ValidateRange(1,60)][int]$Samples = 10,
    [ValidateRange(100,5000)][int]$IntervalMilliseconds = 500,
    [Parameter(DontShow)][guid]$FixtureClassId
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
    if ($Incoming) { throw 'Choose Incoming or CallId.' }
    if ($CallId -eq [guid]::Empty) { throw 'CallId must be a non-empty GUID.' }
    $parameters.CallId = $CallId.ToString('D')
}
if ($Incoming) { $parameters.Action = 'watch-calls' }
if ($PSBoundParameters.ContainsKey('FixtureClassId')) { $parameters.FixtureClassId = $FixtureClassId }

$active = @{}
& (Join-Path $PSScriptRoot 'automation.ps1') @parameters | ForEach-Object {
    if ($Incoming -and $_ -match '^Sample=(\d+); Calls=(.+)$') {
        $sample = $Matches[1]
        $catalog = $Matches[2] | ConvertFrom-Json
        if ($catalog.SchemaVersion -ne 1) { throw 'Unknown call catalog schema.' }
        $current = @{}
        foreach ($call in $catalog.Items) {
            if ($call.Direction -ne 'Incoming') { continue }
            $current[$call.Id] = $call.State
            if ($active[$call.Id] -ne $call.State) {
                "Sample=$sample; Call=$($call.Id); Direction=Incoming; CallState=$($call.State)"
            }
        }
        foreach ($id in $active.Keys) {
            if (-not $current.ContainsKey($id)) { "Sample=$sample; Call=$id; Direction=Incoming; CallState=LeftCatalog" }
        }
        $active = $current
    } else { $_ }
}
