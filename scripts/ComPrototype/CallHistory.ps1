function Invoke-HistoryFixtureClient($Fixture, [string]$Name, [string]$Bits, [string[]]$Arguments, [switch]$AllowFailure) {
    $script = Join-Path $repository 'scripts/ComExamples/automation.ps1'
    $client = Start-CallCatalogClient $script (@('-ProductLine', $ProductLine, '-FixtureClassId', $Fixture.ClassId.ToString('D'),
        '-ClientBitness', $Bits) + $Arguments)
    $log = Join-Path $Fixture.Profile "$Name.log"
    try {
        $result = Complete-CallCatalogClient $client $log -AllowFailure:$AllowFailure
        if ($AllowFailure) { return Get-Content -LiteralPath $log -Raw }
        return $result
    }
    finally { Stop-CallCatalogClient $client }
}

function Read-HistoryFixturePage([string]$OutputText) {
    $page = $OutputText -split '\r?\n' | Where-Object { $_.StartsWith('History=') }
    if (-not $page) { throw 'The COM client returned no history page.' }
    $page.Substring('History='.Length) | ConvertFrom-Json
}

function Test-CallHistory($Fixture) {
    Set-CallCatalogProfile $Fixture -WithoutSip
    [IO.File]::WriteAllText((Join-Path $Fixture.Profile 'history.fixture'), '')

    $catalog = Invoke-HistoryFixtureClient $Fixture 'company-catalog' '64' @('-Action', 'companies') | ConvertFrom-Json
    Check ($catalog.Items.Count -eq 1 -and $catalog.Items[0].Name -like 'JTL-Wawi*') 'Only the released JTL test company is in the COM catalog'
    $company = $catalog.Items[0].Key
    $manifestPath = Join-Path $Fixture.Profile 'history-seeded.json'
    Wait-Until { Read-Json $manifestPath } 'seeded history in the isolated database'
    $calls = Read-Json $manifestPath
    $query = @('-Action', 'history', '-CompanyKey', $company, '-FromUtc', '2020-06-01T02:00:00+02:00',
        '-ToUtc', '2020-06-02T00:00:00Z')
    $page = Read-HistoryFixturePage (Invoke-HistoryFixtureClient $Fixture 'first-page' '64' ($query + @('-PageSize', '2')))
    Check ($page.SchemaVersion -eq 1 -and $page.HasMore -and $page.NextOffset -eq 2 -and
        ($page.Items.CallId -join ',') -eq "$($calls.Newest),$($calls.Middle)") 'Native x64 reads the first page in descending order, within the authorized company and time range'
    Check (($page.Items[0].PSObject.Properties.Name -join ',') -eq 'CallId,StartedAtUtc,Direction,State,AnsweredAtUtc,EndedAtUtc' -and
        $page.Items[0].Direction -eq 'Incoming' -and $page.Items[0].State -eq 'Ended') 'History exposes only the documented metadata'
    $nextArguments = $query + @('-PageSize', '2', '-Offset', [string]$page.NextOffset)
    $next = Read-HistoryFixturePage (Invoke-HistoryFixtureClient $Fixture 'second-page' '32' $nextArguments)
    Check (-not $next.HasMore -and $null -eq $next.NextOffset -and $next.Items.Count -eq 1 -and
        $next.Items[0].CallId -eq $calls.Oldest) 'Native x86 reads the final page, including the lower UTC bound and excluding the upper bound'
    $empty = Read-HistoryFixturePage (Invoke-HistoryFixtureClient $Fixture 'empty-page' '64' ($query + @('-Offset', '3')))
    Check ($empty.Items.Count -eq 0 -and -not $empty.HasMore) 'An offset beyond matching rows returns an empty final page'

    $invalid = Invoke-HistoryFixtureClient $Fixture 'invalid-size' '64' ($query + @('-PageSize', '101')) -AllowFailure
    $invalidRange = Invoke-HistoryFixtureClient $Fixture 'invalid-range' '32' @('-Action', 'history', '-CompanyKey', $company,
        '-FromUtc', '2020-06-02T00:00:00Z', '-ToUtc', '2020-06-01T00:00:00Z') -AllowFailure
    $missingZone = Invoke-HistoryFixtureClient $Fixture 'missing-zone' '64' @('-Action', 'history', '-CompanyKey', $company,
        '-FromUtc', '2020-06-01T00:00:00', '-ToUtc', '2020-06-02T00:00:00Z') -AllowFailure
    Check ($invalid -match 'HRESULT=0x80070057' -and $invalidRange -match 'HRESULT=0x80070057' -and $missingZone -match 'HRESULT=0x80070057') 'Invalid page size, reversed bounds and missing time zone are refused'
    $denied = Invoke-HistoryFixtureClient $Fixture 'unreleased-company' '64' @('-Action', 'history', '-CompanyKey', 'unreleased',
        '-FromUtc', '2020-06-01T00:00:00Z', '-ToUtc', '2020-06-02T00:00:00Z') -AllowFailure
    Check ($denied -match 'HRESULT=0x80070005') 'A company key outside the released catalog is denied'

    foreach ($id in @($calls.Foreign, $calls.Unassigned, [guid]::NewGuid().ToString('D'))) {
        $rejected = Invoke-HistoryFixtureClient $Fixture "jump-rejected-$id" '32' @('-Action', 'history-call', '-CompanyKey', $company,
            '-CallId', $id) -AllowFailure
        Check ($rejected -match 'Result=Failed; ErrorCode=NotFound') "Foreign, unassigned or unknown call $id is not disclosed"
    }
    Check ((Runtime $Fixture).Forms -eq 0 -and -not (Runtime $Fixture).FormCreated) 'History queries and rejected jumps open no windows'
    $jump = Invoke-HistoryFixtureClient $Fixture 'jump-succeeded' '32' @('-Action', 'history-call', '-CompanyKey', $company, '-CallId', $calls.Middle)
    Check ($jump -match ('Call=' + $calls.Middle)) 'The jump operation returns the requested Call ID'
    Wait-Until {
        $runtime = Runtime $Fixture
        $runtime -and $runtime.Views -and $runtime.Views.FocusedHistoryCall -eq $calls.Middle
    } 'history grid focused on the exact call'
    $runtime = Runtime $Fixture
    Check ($runtime.WindowOpacity -eq 0 -and -not $runtime.WindowInTaskbar) 'The real history grid focuses the requested call in a background window'
}
