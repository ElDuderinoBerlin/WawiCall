function Invoke-PartyViewClient($Fixture, [string]$Name, [string]$Bits, [string[]]$Arguments) {
    $script = Join-Path $repository 'scripts/ComExamples/automation.ps1'
    $client = Start-CallCatalogClient $script (@('-ProductLine', $ProductLine, '-FixtureClassId', $Fixture.ClassId.ToString('D'),
        '-ClientBitness', $Bits) + $Arguments)
    try { Complete-CallCatalogClient $client (Join-Path $Fixture.Profile "$Name.log") }
    finally { Stop-CallCatalogClient $client }
}

function Test-PartyView($Fixture, [string]$View) {
    Set-CallCatalogProfile $Fixture -WithoutSip
    [IO.File]::WriteAllText((Join-Path $Fixture.Profile 'party-views.fixture'), '')
    $companyCatalog = Invoke-PartyViewClient $Fixture 'companies' '64' @('-Action', 'companies') | ConvertFrom-Json
    $companyA = @($companyCatalog.Items | Where-Object Name -eq 'COM-Testmandant A')
    $companyB = @($companyCatalog.Items | Where-Object Name -eq 'COM-Testmandant B')
    Check ($companyA.Count -eq 1 -and $companyB.Count -eq 1 -and $companyA[0].Key -ne $companyB[0].Key) 'The isolated company catalog supplies two distinct authorized keys'
    $viewId = "plugin:$View"
    $catalog = Invoke-PartyViewClient $Fixture 'views' '32' @('-Action', 'views') | ConvertFrom-Json
    Check (@($catalog.Items | Where-Object Id -eq $viewId).Count -eq 1) "$viewId occurs once in the native COM view catalog"
    Wait-Until { $snapshot = Runtime $Fixture; $snapshot -and $snapshot.Forms -eq 0 } 'windowless catalog state'
    Check $true 'Reading both catalogs creates no forms'

    $expectations = @(
        @{ Role = 'Customer'; Company = 'a'; Key = $companyA[0].Key; Field = 'customerNumber'; Bits = '64'; Count = 1 }
        @{ Role = 'Supplier'; Company = 'b'; Key = $companyB[0].Key; Field = 'supplierNumber'; Bits = '32'; Count = 2 }
        @{ Role = 'Customer'; Company = 'a'; Key = $companyA[0].Key; Field = 'customerNumber'; Bits = '32'; Count = 2 }
        @{ Role = 'Supplier'; Company = 'b'; Key = $companyB[0].Key; Field = 'supplierNumber'; Bits = '64'; Count = 2 }
    )
    $orders = $View -eq 'orders'
    $topItems = $View -eq 'top-items'
    $purchases = $View -eq 'purchases'
    $projects = $View -eq 'projects'
    $viewType = if ($View -eq 'master-data') { 'PartySearchPage' } elseif ($orders -or $topItems) { 'PartyOrderPage' }
        elseif ($purchases -or $projects) { 'PartyBusinessListPage' } else { 'PartyBusinessPage' }
    foreach ($case in $expectations) {
        $context = @{ companyKey = $case.Key }
        $context[$case.Field] = '0007'
        $parameters = @('-Action', 'view', '-ViewId', $viewId, '-ContextJson', ($context | ConvertTo-Json -Compress))
        $name = "$($case.Role)-x$($case.Bits)"
        $result = Invoke-PartyViewClient $Fixture $name $case.Bits $parameters
        Check ($result -match '(?m)^Result=Succeeded; ErrorCode=\s*$') "$viewId $name resolves the number 0007 and completes the COM operation"
        Wait-Until {
            $runtime = Runtime $Fixture
            if (-not $runtime -or -not $runtime.Views -or -not $runtime.Views.ActivePartyView) { return $false }
            $active = $runtime.Views.ActivePartyView
            $active.Id -eq $viewId -and $active.Company -eq $case.Company -and $active.Role -eq $case.Role -and
                $active.Type -eq $viewType -and $runtime.Views.PartyViews -eq $case.Count -and
                $runtime.WindowOpacity -eq 0 -and -not $runtime.WindowInTaskbar -and -not $runtime.Views.GlobalCompanySelected -and
                $runtime.Views.VisibleOwnedViews.Count -eq 0 -and
                ($View -ne 'master-data' -or ($active.DisplayedRole -eq $case.Role -and $active.DisplayedCompany -eq $case.Company)) -and
                (-not $orders -or ($runtime.Views.ActiveOrderRows.MasterCount -eq 2 -and
                    $runtime.Views.ActiveOrderRows.FirstMaster -eq "$($case.Company)-$($case.Role)-01" -and
                    $runtime.Views.ActiveOrderRows.DetailCount -eq 1 -and
                    $runtime.Views.ActiveOrderRows.FirstDetail -eq "$($case.Company)-$($case.Role)-Artikel")) -and
                (-not $topItems -or ($runtime.Views.ActiveOrderRows.MasterCount -eq 2 -and
                    $runtime.Views.ActiveOrderRows.FirstMaster -eq "$($case.Company)-$($case.Role)-Artikel" -and
                    $runtime.Views.ActiveOrderRows.FirstArticleQuantity -eq 5 -and $runtime.Views.ActiveOrderRows.DetailCount -eq 2 -and
                    $runtime.Views.ActiveOrderRows.FirstDetail -eq "$($case.Company)-$($case.Role)-01")) -and
                (-not $purchases -or ($case.Role -eq 'Supplier' -and $runtime.Views.ActiveBusinessList.Count -eq 3) -or
                    ($case.Role -eq 'Customer' -and $runtime.Views.ActiveBusinessList.Count -eq 0 -and
                        $runtime.Views.ActiveBusinessList.Status -like '*fehlt die Zuordnung*')) -and
                (-not $projects -or ($case.Role -eq 'Customer' -and $runtime.Views.ActiveBusinessList.Count -eq 1) -or
                    ($case.Role -eq 'Supplier' -and $runtime.Views.ActiveBusinessList.Count -eq 0 -and
                        $runtime.Views.ActiveBusinessList.Status -like '*fehlt eine Projektzuordnung*'))
        } "active $viewId tab for $name with the correct company, role and document count"
        Check $true "$viewId $name activates the expected tab in the background without setting the global company"
    }
}
