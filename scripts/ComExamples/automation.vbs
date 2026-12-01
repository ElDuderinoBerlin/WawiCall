Option Explicit
' cscript.exe //nologo automation.vbs Pro|FinOffice action [arguments according to COM-Automation-Anleitung.md]
' Default smoke only reads status/views. Only explicit actions open windows or perform telephony.
Dim args, edition, action, progId, app, status, operation, callInfo, id, exitCode, errorCode, i, ready, count
Set args = WScript.Arguments
Set app = Nothing : Set status = Nothing : Set operation = Nothing : Set callInfo = Nothing
exitCode = 0
If args.Count < 1 Then Usage
edition = CStr(args(0))
Dim fixture : fixture = Split(edition, "@")
If UBound(fixture) > 1 Then Usage
edition = fixture(0)
If edition = "Pro" Then
    progId = "WawiCallPro.Pro.Application.1"
ElseIf edition = "FinOffice" Then
    progId = "WawiCallPro.FinOffice.Application.1"
Else
    Usage
End If
action = "smoke"
If args.Count > 1 Then action = LCase(CStr(args(1)))
If UBound(fixture) = 1 Then
    Dim fixtureId : Set fixtureId = New RegExp
    fixtureId.Pattern = "^WCP\.p[0-9a-f]{32}$"
    If Not fixtureId.Test(fixture(1)) Then Usage
    If action <> "watch" And action <> "watch-calls" And action <> "sip-readiness" And action <> "connect" And action <> "disconnect" And action <> "answer" And action <> "reject" And action <> "dtmf" And action <> "microphone" And action <> "hold" And action <> "resume" And action <> "transfer" And action <> "companies" And action <> "views" And action <> "view" And action <> "history" And action <> "history-call" Then Usage
    progId = fixture(1)
End If
count = args.Count
Select Case action
    Case "smoke": If count > 2 Then Usage
    Case "status", "sip-readiness", "views", "companies", "show", "connect", "disconnect": If count <> 2 Then Usage
    Case "view": If count < 3 Or count > 4 Then Usage
    Case "customer", "supplier": If count <> 4 Then Usage
    Case "history": If count <> 7 Then Usage
    Case "history-call": If count <> 4 Then Usage
    Case "dial": If count <> 5 Then Usage
    Case "hangup", "call", "answer", "reject", "hold", "resume": If count <> 3 Then Usage
    Case "dtmf", "microphone", "transfer": If count <> 4 Then Usage
    Case "watch": If count < 4 Or count > 5 Then Usage
    Case "watch-calls": If count <> 4 Then Usage
    Case Else: Usage
End Select
For i = 0 To count - 1
    If Len(CStr(args(i))) > 2048 Or InStr(CStr(args(i)), vbCr) > 0 Or InStr(CStr(args(i)), vbLf) > 0 Or InStr(CStr(args(i)), Chr(0)) > 0 Then Usage
Next
If action = "microphone" Then
    If LCase(CStr(args(3))) <> "true" And LCase(CStr(args(3))) <> "false" Then Usage
End If
If action = "watch" Or action = "watch-calls" Then
    Dim digits : Set digits = New RegExp
    digits.Pattern = "^[0-9]{1,4}$"
    If Not digits.Test(args(2)) Or Not digits.Test(args(3)) Then Usage
    Dim samples, interval
    samples = CLng(args(2)) : interval = CLng(args(3))
    If samples < 1 Or samples > 60 Or interval < 100 Or interval > 5000 Or (samples - 1) * interval > 60000 Then Usage
End If
On Error Resume Next
Set app = CreateObject(progId)
CheckError "activation"
Set status = app.GetStatus()
CheckError "status"
If status.ProductLine <> edition Then Fail "EditionMismatch", 1
If action <> "status" And action <> "watch" And action <> "watch-calls" Then
    ready = False
    For i = 1 To 400
        If status.State <> "Starting" Then ready = True : Exit For
        Set status = Nothing
        WScript.Sleep 100
        Set status = app.GetStatus()
        CheckError "startup-status"
    Next
    If Not ready Then Fail "StartupTimeout", 1
    If status.State <> "Ready" And action <> "sip-readiness" Then WScript.Echo "State=" & status.State : Fail "NotReady", 1
End If
id = ""
Select Case action
    Case "smoke", "status"
        WScript.Echo "ProductLine=" & status.ProductLine & "; State=" & status.State & "; SIP=" & status.SipState & "; Visible=" & status.IsVisible
        If action = "smoke" Then WScript.Echo app.GetViewsJson()
    Case "views": WScript.Echo app.GetViewsJson()
    Case "sip-readiness": WScript.Echo app.GetSipReadinessJson()
    Case "companies": WScript.Echo app.GetCompaniesJson()
    Case "show": id = app.Show()
    Case "view"
        Dim context : context = ""
        If count = 4 Then context = CStr(args(3))
        If Left(context, 1) = "@" Then
            Dim fileSystem, contextFile
            Set fileSystem = CreateObject("Scripting.FileSystemObject")
            Set contextFile = fileSystem.OpenTextFile(Mid(context, 2), 1, False, -1)
            CheckError "context-open"
            context = contextFile.Read(16385)
            contextFile.Close : Set contextFile = Nothing : Set fileSystem = Nothing
            CheckError "context-read"
        End If
        If Len(context) > 16384 Then Fail "ContextTooLarge", 2
        id = app.ShowView(CStr(args(2)), context)
    Case "customer": id = app.ShowCustomer(CStr(args(2)), CStr(args(3)))
    Case "supplier": id = app.ShowSupplier(CStr(args(2)), CStr(args(3)))
    Case "history"
        Dim historyOffset, historySize
        historyOffset = CLng(args(5)) : historySize = CLng(args(6))
        CheckError "history-arguments"
        id = app.QueryCallHistory(CStr(args(2)), CStr(args(3)), CStr(args(4)), historyOffset, historySize)
    Case "history-call": id = app.ShowHistoryCall(CStr(args(2)), CStr(args(3)))
    Case "connect": id = app.ConnectTelephony()
    Case "disconnect": id = app.DisconnectTelephony()
    Case "dial": id = app.Dial(CStr(args(3)), CStr(args(2)), CStr(args(4)))
    Case "hangup": id = app.HangUp(CStr(args(2)))
    Case "answer": id = app.AnswerCall(CStr(args(2)))
    Case "reject": id = app.RejectCall(CStr(args(2)))
    Case "hold": id = app.HoldCall(CStr(args(2)))
    Case "resume": id = app.ResumeCall(CStr(args(2)))
    Case "transfer": id = app.TransferCall(CStr(args(2)), CStr(args(3)))
    Case "dtmf": id = app.SendDtmf(CStr(args(2)), CStr(args(3)))
    Case "microphone": id = app.SetMicrophoneMuted(CStr(args(2)), LCase(CStr(args(3))) = "true")
    Case "call"
        Set callInfo = app.GetCall(CStr(args(2)))
        CheckError "call"
        WScript.Echo "Call=" & callInfo.Id & "; State=" & callInfo.State
    Case "watch", "watch-calls"
        For i = 1 To samples
            If i > 1 Then
                WScript.Sleep interval
                Set status = app.GetStatus()
                CheckError "watch-status"
            End If
            WScript.Echo "Sample=" & i & "; ProductLine=" & status.ProductLine & "; State=" & status.State & "; SIP=" & status.SipState & "; Visible=" & status.IsVisible & "; ErrorCode=" & status.ErrorCode
            If action = "watch-calls" And status.State = "Ready" Then
                Dim currentCalls : currentCalls = app.GetCurrentCallsJson()
                CheckError "watch-catalog"
                WScript.Echo "Sample=" & i & "; Calls=" & currentCalls
            End If
            If count = 5 And status.State = "Ready" Then
                Set callInfo = app.GetCall(CStr(args(4)))
                CheckError "watch-call"
                WScript.Echo "Sample=" & i & "; Call=" & callInfo.Id & "; CallState=" & callInfo.State
                CheckError "watch-call-result"
                If callInfo.State = "Ended" Or callInfo.State = "Failed" Then Exit For
                Set callInfo = Nothing
            End If
            Set status = Nothing
        Next
End Select
CheckError "invoke"
If Len(id) > 0 Then
    WScript.Echo "Operation=" & id
    ready = False
    For i = 1 To 400
        Set operation = app.GetOperation(id)
        CheckError "operation-status"
        If operation.State = "Succeeded" Or operation.State = "Failed" Or operation.State = "Canceled" Then ready = True : Exit For
        Set operation = Nothing
        WScript.Sleep 100
    Next
    If Not ready Then Fail "OperationTimeout (do not repeat dial; inspect the existing Operation ID)", 1
    WScript.Echo "Result=" & operation.State & "; ErrorCode=" & operation.ErrorCode
    If Len(operation.CallId) > 0 Then WScript.Echo "Call=" & operation.CallId
    If action = "history" And operation.State = "Succeeded" Then WScript.Echo "History=" & app.GetCallHistoryPageJson(id)
    If operation.State <> "Succeeded" Then exitCode = 1
End If
CheckError "result"
ReleaseObjects
WScript.Quit exitCode

Sub Usage
    WScript.StdErr.WriteLine "automation.vbs Pro|FinOffice action [arguments according to COM-Automation-Anleitung.md]"
    WScript.Quit 2
End Sub
Sub CheckError(stage)
    If Err.Number <> 0 Then
        errorCode = Err.Number : Err.Clear
        Fail stage & ": HRESULT=0x" & Right("00000000" & Hex(errorCode), 8), 1
    End If
End Sub
Sub Fail(message, code)
    WScript.StdErr.WriteLine message
    ReleaseObjects
    WScript.Quit code
End Sub
Sub ReleaseObjects
    Set callInfo = Nothing : Set operation = Nothing : Set status = Nothing : Set app = Nothing
End Sub
