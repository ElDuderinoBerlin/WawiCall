function Invoke-IncomingClient([string]$Script, [string[]]$Arguments, [string]$LogPath, [switch]$AllowFailure) {
    $client = Start-CallCatalogClient $Script $Arguments
    try { Complete-CallCatalogClient $client $LogPath -AllowFailure:$AllowFailure }
    finally { Stop-CallCatalogClient $client }
}

function Read-IncomingSipResponse($Socket, [string]$PacketId, [string]$Method, [int]$Code) {
    $result = @{ Message = $null }
    Wait-Until {
        $message = Read-CallCatalogSip $Socket
        if (-not $message) { return $false }
        if ($message.Text -notmatch ('(?im)^Call-ID:\s*' + [regex]::Escape($PacketId) + '\s*$') -or
            $message.Text -notmatch "(?im)^CSeq:\s*\d+ $Method\s*$" -or
            $message.Text -notmatch "^SIP/2\.0 $Code ") { return $false }
        $result.Message = $message
        return $true
    } "SIP $Code for $Method"
    return $result.Message
}

function Send-IncomingSipRequest($Socket, $Dialog, [string]$Method, [int]$Sequence, [switch]$OriginalBranch, [string[]]$Body = @()) {
    $port = $Socket.Client.LocalEndPoint.Port
    $branch = if ($OriginalBranch) { $Dialog.Branch } else { 'z9hG4bK' + [guid]::NewGuid().ToString('N') }
    $via = 'Via: SIP/2.0/UDP 127.0.0.1:{0};branch={1};rport' -f $port,$branch
    $lines = @(
        "$Method $($Dialog.Target) SIP/2.0"
        $via
        'Max-Forwards: 70'
        $Dialog.From
        $Dialog.To
        "Call-ID: $($Dialog.PacketId)"
        "CSeq: $Sequence $Method"
        "Contact: <sip:fixture@127.0.0.1:$port>"
    )
    $crlf = [string][char]13 + [char]10
    $content = ''
    if ($Body.Count -gt 0) {
        $content = ($Body -join $crlf) + $crlf
        $lines += 'Content-Type: application/sdp'
    }
    $lines += "Content-Length: $([Text.Encoding]::ASCII.GetByteCount($content))"
    $bytes = [Text.Encoding]::ASCII.GetBytes(($lines -join $crlf) + $crlf + $crlf + $content)
    $null = $Socket.Send($bytes, $bytes.Length, $Dialog.Peer)
}

function Read-InDialogRequest($Socket, $Dialog, [string]$Method, $Worker) {
    $result = @{ Message = $null }
    Wait-Until {
        if ($Worker.Process.HasExited) { throw "Client exited before sending an in-dialog $Method." }
        $message = Read-CallCatalogSip $Socket
        if (-not $message -or $message.Text -notmatch "^$Method " -or
            $message.Text -notmatch ('(?im)^Call-ID:\s*' + [regex]::Escape($Dialog.PacketId) + '\s*$')) { return $false }
        $result.Message = $message
        return $true
    } "in-dialog SIP $Method"
    return $result.Message
}

function Send-InDialogResponse($Socket, $Request, [string]$Status, [string[]]$Body = @()) {
    $headers = [regex]::Matches($Request.Text, '(?im)^(Via|From|To|Call-ID|CSeq):[^\r\n]*') | ForEach-Object Value
    $lines = @("SIP/2.0 $Status") + $headers
    $crlf = [string][char]13 + [char]10
    $content = ''
    if ($Body.Count -gt 0) {
        $content = ($Body -join $crlf) + $crlf
        $lines += 'Content-Type: application/sdp'
    }
    $lines += "Content-Length: $([Text.Encoding]::ASCII.GetByteCount($content))"
    $bytes = [Text.Encoding]::ASCII.GetBytes(($lines -join $crlf) + $crlf + $crlf + $content)
    $null = $Socket.Send($bytes, $bytes.Length, $Request.Peer)
}

function Test-HoldTransition($Fixture, $Socket, $Dialog, [int]$MediaPort, [string]$Automation, [string]$Watch, [string[]]$Parameters, [string]$CallId, [bool]$Holding) {
    $action = if ($Holding) { 'hold' } else { 'resume' }
    $bits = if ($Holding) { '64' } else { '32' }
    $state = if ($Holding) { 'Held' } else { 'Connected' }
    $arguments = $Parameters + @('-Action',$action,'-CallId',$CallId,'-ClientBitness',$bits)
    $worker = Start-CallCatalogClient $Automation $arguments
    try {
        $invite = Read-InDialogRequest $Socket $Dialog 'INVITE' $worker
        $offerDirection = if ($Holding) { 'sendonly|inactive' } else { 'sendrecv' }
        Check ($invite.Text -match "(?m)^a=($offerDirection)\r?$") "The $action re-INVITE carries the expected media direction in the same SIP dialog"
        $direction = switch ($Matches[1]) { 'sendonly' { 'recvonly' }; default { $Matches[1] } }
        $version = if ($Holding) { 11 } else { 12 }
        Send-InDialogResponse $Socket $invite '200 OK' @(
            'v=0', "o=- 10 $version IN IP4 127.0.0.1", 's=COM test', 'c=IN IP4 127.0.0.1', 't=0 0',
            "m=audio $MediaPort RTP/AVP 0", 'a=rtpmap:0 PCMU/8000', "a=$direction"
        )
        $result = Complete-CallCatalogClient $worker (Join-Path $Fixture.Profile "$action-operation.log")
        Check ($result -match "Result=Succeeded[\s\S]*Call=$CallId") "$action succeeds after SIP confirmation for the selected CallId"
    }
    finally { Stop-CallCatalogClient $worker }
    $observation = Invoke-IncomingClient $Watch ($Parameters + @('-CallId',$CallId,'-Samples','1')) (Join-Path $Fixture.Profile "$action-state.log")
    Check ($observation -match "Call=$CallId; CallState=$state") "PowerShell observes $state after $action for the selected CallId"
    $repeat = Invoke-IncomingClient $Automation $arguments (Join-Path $Fixture.Profile "$action-repeated.log") -AllowFailure
    Check ($repeat -match 'Result=Failed; ErrorCode=CallStateConflict') "A second $action reports CallStateConflict"
}

function Test-ConnectedTransfer($Fixture, $Socket, $Dialog, [string]$Automation, [string]$Watch, [string[]]$Parameters, [string]$CallId) {
    $port = $Socket.Client.LocalEndPoint.Port
    $arguments = $Parameters + @('-Action','transfer','-CallId',$CallId)
    foreach ($invalid in @('invalid-target', 'sip:')) {
        $blocked = Invoke-IncomingClient $Automation ($arguments + @('-Destination',$invalid)) (Join-Path $Fixture.Profile "transfer-invalid-$($invalid.Length).log") -AllowFailure
        Check ($blocked -match 'Result=Failed; ErrorCode=InvalidArgument') 'Malformed transfer destination reports InvalidArgument'
    }

    foreach ($transfer in @(
        @{ Name='rejected'; Destination="sip:handoff@127.0.0.1:$port"; User='handoff'; Status='486 Busy Here'; Bits='32' },
        @{ Name='accepted'; Destination='12345'; User='12345'; Status='202 Accepted'; Bits='64' }
    )) {
        $worker = Start-CallCatalogClient $Automation ($arguments + @('-Destination',$transfer.Destination,'-ClientBitness',$transfer.Bits))
        try {
            $refer = Read-InDialogRequest $Socket $Dialog 'REFER' $worker
            $target = [regex]::Escape("sip:$($transfer.User)@127.0.0.1:$port")
            Check ($refer.Text -match "(?im)^Refer-To:[^\r\n]*$target") "The same SIP dialog receives REFER with the requested $($transfer.Name) target"
            Send-InDialogResponse $Socket $refer $transfer.Status
            $rejected = $transfer.Name -eq 'rejected'
            $reply = Complete-CallCatalogClient $worker (Join-Path $Fixture.Profile "transfer-$($transfer.Name).log") -AllowFailure:$rejected
            if ($rejected) {
                Check ($reply -match 'Result=Failed; ErrorCode=PeerRejected') 'A rejected REFER reports PeerRejected'
            } else {
                Check ($reply -match "Result=Succeeded[\s\S]*Call=$CallId") 'A SIP 202 response completes the transfer request for the selected CallId'
            }
        }
        finally { Stop-CallCatalogClient $worker }
        $current = Invoke-IncomingClient $Watch ($Parameters + @('-CallId',$CallId,'-Samples','1')) (Join-Path $Fixture.Profile "transfer-$($transfer.Name)-state.log")
        Check ($current -match "Call=$CallId; CallState=Connected") "The original SIP call remains connected after the $($transfer.Name) REFER"
    }
}

function Test-ConnectedDtmf($Fixture, $Socket, $Dialog, [string]$Automation, [string[]]$Arguments, [string]$CallId) {
    $worker = Start-CallCatalogClient $Automation ($Arguments + @('-ClientBitness','64'))
    try {
        Wait-Until {
            if ($worker.Process.HasExited) { throw 'DTMF client exited before sending SIP INFO.' }
            $message = Read-CallCatalogSip $Socket
            if (-not $message -or $message.Text -notmatch '^INFO ' -or
                $message.Text -notmatch ('(?im)^Call-ID:\s*' + [regex]::Escape($Dialog.PacketId) + '\s*$')) { return $false }
            Check ($message.Text -match '(?im)^Content-Type:\s*application/dtmf-relay\s*$' -and
                $message.Text -match '(?m)^Signal=#\r?$') 'SIP peer receives exactly the requested # tone in the active dialog'
            $headers = [regex]::Matches($message.Text, '(?im)^(Via|From|To|Call-ID|CSeq):[^\r\n]*') | ForEach-Object Value
            Send-CallCatalogSip $Socket $message.Peer (@('SIP/2.0 200 OK') + $headers + 'Content-Length: 0')
            return $true
        } 'DTMF transmitted via SIP INFO'
        $result = Complete-CallCatalogClient $worker (Join-Path $Fixture.Profile 'dtmf-connected.log')
        Check ($result -match "Result=Succeeded[\s\S]*Call=$CallId") 'DTMF completes after the SIP peer confirms INFO'
    }
    finally { Stop-CallCatalogClient $worker }
}

function Wait-CallMicrophoneState($Fixture, [string]$CallId, [bool]$Muted) {
    Wait-Until {
        $runtime = Runtime $Fixture
        if (-not $runtime) { return $false }
        $call = $runtime.CallAudio | Where-Object { $_ -and $_.Id -eq $CallId }
        return $call -and $call.MicrophoneMuted -is [bool] -and $call.MicrophoneMuted -eq $Muted
    } "microphone muted = $Muted for active CallId"
}

function Test-ConnectedMicrophone($Fixture, [string]$Automation, [string[]]$Arguments, [string]$CallId) {
    Wait-CallMicrophoneState $Fixture $CallId $false
    foreach ($muted in @($true, $false)) {
        $bits = if ($muted) { '64' } else { '32' }
        $logPath = Join-Path $Fixture.Profile "microphone-$muted.log"
        $result = Invoke-IncomingClient $Automation ($Arguments + @('-Muted', [string]$muted, '-ClientBitness', $bits)) $logPath
        Check ($result -match "Result=Succeeded[\s\S]*Call=$CallId") "x$bits microphone command succeeds for the observed CallId"
        Wait-CallMicrophoneState $Fixture $CallId $muted
        Check $true "The shared call audio snapshot reports MicrophoneMuted=$muted for the same CallId"
    }
}

function Test-DisconnectBlocked($Fixture, [string]$Automation, [string]$Watch, [string[]]$Parameters, [string]$CallId, [string]$State) {
    $result = Invoke-IncomingClient $Automation ($Parameters + @('-Action','disconnect','-ClientBitness','32')) (Join-Path $Fixture.Profile "disconnect-$State.log") -AllowFailure
    Check ($result -match 'Result=Failed; ErrorCode=Busy') "SIP disconnect reports Busy when the call is $State"
    $observation = Invoke-IncomingClient $Watch ($Parameters + @('-CallId',$CallId,'-Samples','1')) (Join-Path $Fixture.Profile "disconnect-$State-state.log")
    Check ($observation -match '; SIP=Registered;' -and $observation -match "Call=$CallId; CallState=$State") "Registration and the $State call remain active"
}

function Test-IdleDisconnect($Fixture, $Socket, [string]$Automation, [string]$Watch, [string[]]$Parameters) {
    $arguments = $Parameters + @('-Action','disconnect','-ClientBitness','64')
    $worker = Start-CallCatalogClient $Automation $arguments
    try {
        Wait-Until {
            if ($worker.Process.HasExited) { throw 'Disconnect client exited before sending an unregister request.' }
            $message = Read-CallCatalogSip $Socket
            if (-not $message -or $message.Text -notmatch '^REGISTER ' -or
                $message.Text -notmatch '(?im)^(?:Expires:\s*0\s*$|Contact:[^\r\n]*;expires=0(?:[;,>\s]|$))') { return $false }
            $headers = [regex]::Matches($message.Text, '(?im)^(Via|From|To|Call-ID|CSeq|Contact):[^\r\n]*') | ForEach-Object Value
            Send-CallCatalogSip $Socket $message.Peer (@('SIP/2.0 200 OK') + $headers + 'Expires: 0', 'Content-Length: 0')
            return $true
        } 'SIP REGISTER with Expires 0'
        Check $true 'Loopback SIP peer receives and confirms the unregister request'
        $result = Complete-CallCatalogClient $worker (Join-Path $Fixture.Profile 'disconnect-idle.log')
        Check ($result -match 'Result=Succeeded') 'Disconnect succeeds once all calls have ended'
    }
    finally { Stop-CallCatalogClient $worker }
    $observation = Invoke-IncomingClient $Watch ($Parameters + @('-Samples','1')) (Join-Path $Fixture.Profile 'disconnect-stopped.log')
    Check ($observation -match '; SIP=Stopped;') 'The COM status reports SIP Stopped'
    $again = Invoke-IncomingClient $Automation $arguments (Join-Path $Fixture.Profile 'disconnect-repeated.log')
    Check ($again -match 'Result=Succeeded') 'Disconnect is idempotent when SIP is already stopped'
}

function Test-IncomingCallControl($Fixture, $Socket, [int]$LocalPort, [string[]]$Parameters) {
    $exampleDir = Join-Path $repository 'scripts/ComExamples'
    $automation = Join-Path $exampleDir 'automation.ps1'
    $watch = Join-Path $exampleDir 'Watch-WawiCallPro.ps1'
    $port = $Socket.Client.LocalEndPoint.Port
    $rtp = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 0))
    $mediaPort = $rtp.Client.LocalEndPoint.Port
    try {
        foreach ($action in @('answer', 'reject')) {
            $target = "sip:workstation@127.0.0.1:$LocalPort"
            $dialog = @{
                Target = $target
                Peer = [Net.IPEndPoint]::new([Net.IPAddress]::Loopback, $LocalPort)
                PacketId = [guid]::NewGuid().ToString('N') + '@127.0.0.1'
                Branch = 'z9hG4bK' + [guid]::NewGuid().ToString('N')
                From = 'From: <sip:fixture@127.0.0.1:{0}>;tag=loopback' -f $port
                To = "To: <$target>"
            }
            Send-IncomingSipRequest $Socket $dialog 'INVITE' 1 -OriginalBranch -Body @(
                'v=0', 'o=- 10 10 IN IP4 127.0.0.1', 's=COM test', 'c=IN IP4 127.0.0.1', 't=0 0',
                "m=audio $mediaPort RTP/AVP 0 8", 'a=rtpmap:0 PCMU/8000', 'a=rtpmap:8 PCMA/8000', 'a=sendrecv'
            )
            $null = Read-IncomingSipResponse $Socket $dialog.PacketId 'INVITE' 180
            $logPath = Join-Path $Fixture.Profile "$action-ringing.log"
            $observed = Invoke-IncomingClient $watch ($Parameters + @('-Incoming', '-Samples','3','-IntervalMilliseconds','150')) $logPath
            $match = [regex]::Match($observed, 'Call=([0-9a-f-]{36}); Direction=Incoming; CallState=Ringing')
            Check $match.Success "PowerShell discovers the incoming call for $action"
            $callId = $match.Groups[1].Value
            if ($VerifyDisconnect -and $action -eq 'answer') { Test-DisconnectBlocked $Fixture $automation $watch $Parameters $callId 'Ringing' }
            if ($VerifyDtmf -and $action -eq 'answer') {
                $dtmfArguments = $Parameters + @('-Action','dtmf','-CallId',$callId,'-Digit','#')
                $blocked = Invoke-IncomingClient $automation $dtmfArguments (Join-Path $Fixture.Profile 'dtmf-ringing.log') -AllowFailure
                Check ($blocked -match 'Result=Failed; ErrorCode=CallStateConflict') 'DTMF is rejected while the call is ringing'
            }
            if ($VerifyMicrophone -and $action -eq 'answer') {
                $microphoneArguments = $Parameters + @('-Action','microphone','-CallId',$callId)
                $blocked = Invoke-IncomingClient $automation ($microphoneArguments + @('-Muted','true')) (Join-Path $Fixture.Profile 'microphone-ringing.log') -AllowFailure
                Check ($blocked -match 'Result=Failed; ErrorCode=CallStateConflict') 'Microphone control is rejected while the call is ringing'
            }
            $arguments = $Parameters + @('-Action', $action, '-CallId', $callId)
            $bits = if ($action -eq 'answer') { '64' } else { '32' }
            $worker = $null; $concurrent = $null
            try {
                $worker = Start-CallCatalogClient $automation ($arguments + @('-ClientBitness', $bits))
                if ($action -eq 'answer') {
                    $concurrent = Start-CallCatalogClient $automation ($arguments + @('-ClientBitness', '32'))
                }
                $code = if ($action -eq 'answer') { 200 } else { 603 }
                $response = Read-IncomingSipResponse $Socket $dialog.PacketId 'INVITE' $code
                $dialog.To = [regex]::Match($response.Text, '(?im)^To:[^\r\n]+').Value
                Send-IncomingSipRequest $Socket $dialog 'ACK' 1 -OriginalBranch:($code -ne 200)
                Check $true "Loopback peer receives SIP $code for $action"

                $result = Complete-CallCatalogClient $worker (Join-Path $Fixture.Profile "$action-x$bits.log") -AllowFailure:($null -ne $concurrent)
                if ($concurrent) {
                    $second = Complete-CallCatalogClient $concurrent (Join-Path $Fixture.Profile "$action-x32.log") -AllowFailure
                    $results = @($result, $second)
                    Check (@($results | Where-Object { $_ -match "Result=Succeeded[\s\S]*Call=$callId" }).Count -eq 1) 'Exactly one parallel COM answer succeeds for the observed CallId'
                    Check (@($results | Where-Object { $_ -match 'Result=Failed; ErrorCode=CallStateConflict' }).Count -eq 1) 'The competing answer reports CallStateConflict'
                } else {
                    Check ($result -match "Result=Succeeded[\s\S]*Call=$callId") 'COM reject completes for the observed CallId'
                }
            }
            finally {
                Stop-CallCatalogClient $worker
                Stop-CallCatalogClient $concurrent
            }
            if ($action -eq 'answer') {
                $logPath = Join-Path $Fixture.Profile 'answer-connected.log'
                $connected = Invoke-IncomingClient $watch ($Parameters + @('-CallId', $callId, '-Samples', '2')) $logPath
                Check ($connected -match "Call=$callId; CallState=Connected") 'PowerShell observes Connected after answer'
                if ($VerifyDisconnect) { Test-DisconnectBlocked $Fixture $automation $watch $Parameters $callId 'Connected' }
                if ($VerifyDtmf) { Test-ConnectedDtmf $Fixture $Socket $dialog $automation $dtmfArguments $callId }
                if ($VerifyMicrophone) { Test-ConnectedMicrophone $Fixture $automation $microphoneArguments $callId }
                if ($VerifyHold -or $VerifyResume) { Test-HoldTransition $Fixture $Socket $dialog $mediaPort $automation $watch $Parameters $callId $true }
                if ($VerifyDisconnect -and ($VerifyHold -or $VerifyResume)) { Test-DisconnectBlocked $Fixture $automation $watch $Parameters $callId 'Held' }
                if ($VerifyResume) { Test-HoldTransition $Fixture $Socket $dialog $mediaPort $automation $watch $Parameters $callId $false }
                if ($VerifyTransfer) { Test-ConnectedTransfer $Fixture $Socket $dialog $automation $watch $Parameters $callId }
                Send-IncomingSipRequest $Socket $dialog 'BYE' 2
                $null = Read-IncomingSipResponse $Socket $dialog.PacketId 'BYE' 200
            }
            $logPath = Join-Path $Fixture.Profile "$action-ended.log"
            $terminal = Invoke-IncomingClient $watch ($Parameters + @('-CallId', $callId, '-Samples', '4','-IntervalMilliseconds','200')) $logPath
            Check ($terminal -match "Call=$callId; CallState=Ended") "PowerShell observes Ended after $action and SIP completion"
            if ($VerifyDtmf -and $action -eq 'answer') {
                $blocked = Invoke-IncomingClient $automation $dtmfArguments (Join-Path $Fixture.Profile 'dtmf-ended.log') -AllowFailure
                Check ($blocked -match 'Result=Failed; ErrorCode=NotFound') 'DTMF is rejected after the call ends'
            }
            if ($VerifyMicrophone -and $action -eq 'answer') {
                $blocked = Invoke-IncomingClient $automation ($microphoneArguments + @('-Muted','false')) (Join-Path $Fixture.Profile 'microphone-ended.log') -AllowFailure
                Check ($blocked -match 'Result=Failed; ErrorCode=NotFound') 'Microphone control is rejected after the call ends'
            }
            $result = Invoke-IncomingClient $automation $arguments (Join-Path $Fixture.Profile "$action-after-end.log") -AllowFailure
            Check ($result -match 'Result=Failed; ErrorCode=NotFound') "Repeating $action for an ended CallId reports NotFound"
        }
        $unknown = [guid]::NewGuid().ToString('D')
        foreach ($action in @('answer', 'reject')) {
            $logPath = Join-Path $Fixture.Profile "$action-unknown.log"
            $result = Invoke-IncomingClient $automation ($Parameters + @('-Action', $action, '-CallId', $unknown)) $logPath -AllowFailure
            Check ($result -match 'Result=Failed; ErrorCode=NotFound') "Unknown CallId for $action reports NotFound"
        }
        if ($VerifyDisconnect) { Test-IdleDisconnect $Fixture $Socket $automation $watch $Parameters }
        $runtime = Runtime $Fixture
        Check ($runtime -and -not $runtime.FormCreated -and $runtime.Forms -eq 0) 'Neither COM command opened an app window'
    }
    finally { $rtp.Dispose() }
}
