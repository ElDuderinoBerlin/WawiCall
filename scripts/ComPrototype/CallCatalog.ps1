function Start-CallCatalogClient([string]$Script, [string[]]$Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', $Script) + $Arguments) {
        $start.ArgumentList.Add($argument)
    }
    $process = [Diagnostics.Process]::Start($start)
    [pscustomobject]@{
        Process = $process
        Output = $process.StandardOutput.ReadToEndAsync()
        ErrorOutput = $process.StandardError.ReadToEndAsync()
    }
}

function Complete-CallCatalogClient($Client, [string]$LogPath, [switch]$AllowFailure) {
    if (-not $Client.Process.WaitForExit(30000)) { throw 'Call catalog client timed out.' }
    $stdout = $Client.Output.GetAwaiter().GetResult()
    $stderr = $Client.ErrorOutput.GetAwaiter().GetResult()
    [IO.File]::WriteAllText($LogPath, $stdout + $stderr)
    if ($Client.Process.ExitCode -ne 0 -and -not $AllowFailure) { throw "Call catalog client failed. See $LogPath" }
    return $stdout
}

function Stop-CallCatalogClient($Client) {
    if (-not $Client) { return }
    if (-not $Client.Process.HasExited) { $Client.Process.Kill($true); $Client.Process.WaitForExit() }
    $Client.Process.Dispose()
}

function Set-CallCatalogProfile($Fixture, [int]$RegistrarPort, [int]$LocalPort, [switch]$ExerciseIncomingControl, [switch]$SkipDatabase, [switch]$WithoutSip) {
    $settings = @{
        formatVersion = 28
        settings = @{
            user = @{ activePluginId = 'WawiCallPro.Plugins.JtlWawi'; allowComTelephony = -not $WithoutSip }
            devices = @{ ringVolumePercent = 0 }
        }
    }
    if (-not $WithoutSip) {
        $entropy = [Text.Encoding]::UTF8.GetBytes('WawiCallPro/credentials/v1/sip-account-password')
        $secret = [Text.Encoding]::UTF8.GetBytes([guid]::NewGuid().ToString('N'))
        try {
            $protected = [Security.Cryptography.ProtectedData]::Protect($secret, $entropy, 'CurrentUser')
        } finally { [Array]::Clear($secret) }
        $settings.settings.sipAccount = @{
            server = '127.0.0.1'; port = $RegistrarPort; username = 'workstation'
            password = 'dpapi-user-v1:' + [Convert]::ToBase64String($protected)
            connection = @{ bindAddress = '127.0.0.1'; localPort = $LocalPort; ringTimeoutSeconds = 6 }
        }
    }
    if ($ExerciseIncomingControl) {
        $settings.settings.user.allowComIncomingCalls = $true
        $settings.settings.sipAccount.connection.ringTimeoutSeconds = 30
        [IO.File]::WriteAllText((Join-Path $Fixture.Profile 'loopback-media.fixture'), '')
    }
    $settings | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $Fixture.Profile 'appsettings.json')
    $console = Join-Path $repository "WawiCallPro.Console/bin/$Configuration/net11.0-windows10.0.19041.0/WawiCallPro.Console.$ProductLine.exe"
    $priorProfile = $env:WAWICALLPRO_CONFIG_DIR
    try {
        $env:WAWICALLPRO_CONFIG_DIR = $Fixture.Profile
        & $console --workstation-init *> (Join-Path $Fixture.Profile 'workstation.log')
        if ($LASTEXITCODE -ne 0) { throw 'Isolated workstation setup failed.' }
        if (-not $SkipDatabase) {
            & $console --db-init *> (Join-Path $Fixture.Profile 'database.log')
            if ($LASTEXITCODE -ne 0) { throw 'Isolated database setup failed.' }
        }
    }
    finally { $env:WAWICALLPRO_CONFIG_DIR = $priorProfile }
}

function Test-SipReadiness($Fixture, [string]$SipState, [string]$Reason, [string]$Bits) {
    $script = Join-Path $repository 'scripts/ComExamples/automation.ps1'
    $arguments = @('-ProductLine',$ProductLine,'-FixtureClassId',$Fixture.ClassId.ToString('D'),'-ClientBitness',$Bits,'-Action','sip-readiness')
    $client = Start-CallCatalogClient $script $arguments
    try {
        $json = Complete-CallCatalogClient $client (Join-Path $Fixture.Profile "sip-readiness-$Reason.json")
        $value = $json | ConvertFrom-Json
        Check ($value.SchemaVersion -eq 1 -and $value.SipState -eq $SipState -and $value.Reason -eq $Reason) "Native x$Bits readiness reports $Reason with SIP state $SipState"
        Check ($value.PSObject.Properties.Name.Count -eq 3) "Readiness for $Reason exposes only the three documented fields"
    }
    finally { Stop-CallCatalogClient $client }
}

function Test-SipReadinessWithoutDatabase($Fixture) {
    $socket = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 0))
    try {
        $port = $socket.Client.LocalEndPoint.Port
        $reservation = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 0))
        try { $localPort = $reservation.Client.LocalEndPoint.Port } finally { $reservation.Dispose() }
        Set-CallCatalogProfile $Fixture $port $localPort -SkipDatabase
        $script = Join-Path $repository 'scripts/ComExamples/automation.ps1'
        $arguments = @('-ProductLine',$ProductLine,'-FixtureClassId',$Fixture.ClassId.ToString('D'),'-Action','connect')
        $client = Start-CallCatalogClient $script $arguments
        try {
            $result = Complete-CallCatalogClient $client (Join-Path $Fixture.Profile 'connect-no-database.log') -AllowFailure
            Check ($result -match 'Result=Failed; ErrorCode=NotReady') 'The existing COM connect operation still reports NotReady for a missing database'
        }
        finally { Stop-CallCatalogClient $client }
        Test-SipReadiness $Fixture 'Failed' 'DatabaseNotReady' '64'
    }
    finally { $socket.Dispose() }
}

function Read-CallCatalogSip($Socket) {
    $peer = [Net.IPEndPoint]::new([Net.IPAddress]::Any, 0)
    try { $bytes = $Socket.Receive([ref]$peer) }
    catch [Net.Sockets.SocketException] {
        if ($_.Exception.SocketErrorCode -eq [Net.Sockets.SocketError]::TimedOut) { return $null }
        throw
    }
    [pscustomobject]@{ Text = [Text.Encoding]::ASCII.GetString($bytes); Peer = $peer }
}

function Send-CallCatalogSip($Socket, $Peer, [string[]]$Lines) {
    $bytes = [Text.Encoding]::ASCII.GetBytes(($Lines + '', '') -join "`r`n")
    $null = $Socket.Send($bytes, $bytes.Length, $Peer)
}

function Test-CallCatalog($Fixture, [switch]$ExerciseIncomingControl) {
    $observer64 = $null; $observer32 = $null; $connection = $null; $terminal = $null
    $socket = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 0))
    $socket.Client.ReceiveTimeout = 200
    try {
        $port = $socket.Client.LocalEndPoint.Port
        $reservation = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 0))
        try { $localPort = $reservation.Client.LocalEndPoint.Port } finally { $reservation.Dispose() }
        Set-CallCatalogProfile $Fixture $port $localPort -ExerciseIncomingControl:$ExerciseIncomingControl
        if ($VerifySipReadiness) { Test-SipReadiness $Fixture 'Stopped' 'NotRegistered' '64' }
        $exampleDir = Join-Path $repository 'scripts/ComExamples'
        $watch = Join-Path $exampleDir 'Watch-WawiCallPro.ps1'
        $parameters = @('-ProductLine', $ProductLine, '-FixtureClassId', $Fixture.ClassId.ToString('D'))
        $connection = Start-CallCatalogClient (Join-Path $exampleDir 'automation.ps1') ($parameters + @('-Action', 'connect'))
        Wait-Until {
            if ($connection.Process.HasExited) {
                $null = Complete-CallCatalogClient $connection (Join-Path $Fixture.Profile 'connect.log')
                throw 'The connection exited before registering.'
            }
            $message = Read-CallCatalogSip $socket
            if (-not $message -or $message.Text -notmatch '^REGISTER ') { return $false }
            $headers = [regex]::Matches($message.Text, '(?im)^(Via|From|To|Call-ID|CSeq|Contact):[^\r\n]*') |
                ForEach-Object Value
            Send-CallCatalogSip $socket $message.Peer (@('SIP/2.0 200 OK') + $headers + 'Expires: 120', 'Content-Length: 0')
            return $true
        } 'local SIP registration'
        $connectLog = Complete-CallCatalogClient $connection (Join-Path $Fixture.Profile 'connect.log')
        Check ($connectLog -match 'Result=Succeeded') 'Regular Pro host registers with the loopback SIP peer'
        if ($VerifySipReadiness) { Test-SipReadiness $Fixture 'Registered' 'Ready' '32' }
        if ($ExerciseIncomingControl) {
            Test-IncomingCallControl $Fixture $socket $localPort $parameters
            return
        }
        $arguments = $parameters + @('-Incoming', '-Samples', '35', '-IntervalMilliseconds', '300')
        $observer64 = Start-CallCatalogClient $watch ($arguments + @('-ClientBitness', '64'))
        $observer32 = Start-CallCatalogClient $watch ($arguments + @('-ClientBitness', '32'))
        $target = "sip:workstation@127.0.0.1:$localPort"
        $branch = 'z9hG4bK' + [guid]::NewGuid().ToString('N')
        $packetId = [guid]::NewGuid().ToString('N') + '@127.0.0.1'
        $fromHeader = "From: <sip:fixture@127.0.0.1:${port}>;tag=loopback"
        Send-CallCatalogSip $socket ([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, $localPort)) @(
            "INVITE $target SIP/2.0"
            "Via: SIP/2.0/UDP 127.0.0.1:${port};branch=$branch;rport"
            'Max-Forwards: 70'
            $fromHeader
            "To: <$target>"
            "Call-ID: $packetId"
            'CSeq: 1 INVITE'
            "Contact: <sip:fixture@127.0.0.1:$port>"
            'Content-Length: 0'
        )
        $confirmation = @{ Ringing = $false }
        Wait-Until {
            $message = Read-CallCatalogSip $socket
            if (-not $message) { return $false }
            if ($message.Text -match '^SIP/2\.0 180 ') { $confirmation.Ringing = $true }
            if ($message.Text -notmatch '^SIP/2\.0 480 ') { return $false }
            $toHeader = [regex]::Match($message.Text, '(?im)^To:[^\r\n]+').Value
            Send-CallCatalogSip $socket $message.Peer @(
                "ACK $target SIP/2.0"
                "Via: SIP/2.0/UDP 127.0.0.1:${port};branch=$branch;rport"
                'Max-Forwards: 70'
                $fromHeader
                $toHeader
                "Call-ID: $packetId"
                'CSeq: 1 ACK'
                'Content-Length: 0'
            )
            return $true
        } 'incoming SIP call reaches its ring timeout'
        Check $confirmation.Ringing 'Loopback caller receives SIP 180 Ringing before the timeout'
        $callIds = foreach ($observer in @(@{ Bits = 64; Client = $observer64 }, @{ Bits = 32; Client = $observer32 })) {
            $trace = Complete-CallCatalogClient $observer.Client (Join-Path $Fixture.Profile "watch-x$($observer.Bits).log")
            $observed = [regex]::Match($trace, '(?m)^Sample=\d+; Call=([0-9a-f-]{36}); Direction=Incoming; CallState=Ringing')
            Check $observed.Success "x$($observer.Bits) PowerShell discovers the ringing incoming call without a CallId"
            $id = $observed.Groups[1].Value
            Check ($trace.Substring($observed.Index) -match "Call=$id; Direction=Incoming; CallState=LeftCatalog") "x$($observer.Bits) PowerShell sees the same call leave the active catalog"
            $id
        }
        Check ($callIds[0] -eq $callIds[1]) 'Both client architectures discover the same call'
        $terminal = Start-CallCatalogClient $watch ($parameters + @('-CallId', $callIds[0], '-Samples', '1'))
        $final = Complete-CallCatalogClient $terminal (Join-Path $Fixture.Profile 'watch-ended.log')
        Check ($final -match "Call=$($callIds[0]); CallState=Ended") 'GetCall confirms the observed call ended'
        $runtime = Runtime $Fixture
        Check (-not $runtime.FormCreated -and $runtime.Forms -eq 0) 'The SIP call and polling did not open an app window'
    }
    finally {
        foreach ($client in @($connection, $observer64, $observer32, $terminal)) { Stop-CallCatalogClient $client }
        $socket.Dispose()
    }
}
