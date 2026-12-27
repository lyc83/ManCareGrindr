Imports Google.Apis.Auth.OAuth2
Imports Google.Apis.Gmail.v1
Imports Google.Apis.Services
Imports GmailData = Google.Apis.Gmail.v1.Data

Imports ManCareGrindr.AspenChrome
Imports System.Diagnostics
Imports System.Text
Imports System.Threading

' One Gmail client for every OTP scheme. CLAIMS start creates it once.
' CHECKING lists mail once a second only while a worker is waiting for a code, then stays off.
Public Class OTPService
    Private Shared ReadOnly Gate As New Object
    Private Shared _service As OTPService

    Private Const NAME_OTPINPUTELEMENT_FHN As String = "user.otp"
    Private Const NAME_OTPSUBMITBUTTON_FHN As String = "btnSubmit"
    Private Const NAME_OTPINPUTELEMENT_IHP As String = "txtOTP"
    Private Const NAME_OTPSUBMITBUTTON_IHP As String = "btnOTP"
    Private Const WaitSeconds As Integer = 60

    Private Shared ReadOnly EMAIL_DIRECTORY As New Dictionary(Of Integer, String) From {
        {1, "heartlandhealth.nc@gmail.com"},
        {2, "heartlandhealth.cr@gmail.com"},
        {3, "heartlandhealth.wp@gmail.com"},
        {4, "heartlandhealth.bs@gmail.com"},
        {7, "heartlandhealth.tp@gmail.com"},
        {8, "heartlandhealth.kk@gmail.com"},
        {9, "heartlandhealth.jw@gmail.com"},
        {10, "heartlandhealth.bb@gmail.com"},
        {11, "heartlandhealth.rc@gmail.com"},
        {12, "heartlandhealth.ts@gmail.com"},
        {13, "teckgheefrontdesk@gmail.com"},
        {14, "braddellfrontdesk@gmail.com"},
        {17, "heartlandhealth.td@gmail.com"},
        {18, "heartlandhealth.bc@gmail.com"},
        {19, "heartlandhealth.te@gmail.com"},
        {20, "heartlandhealth.yj@gmail.com"},
        {21, "57medicalgb@gmail.com"},
        {22, "57medicalyis@gmail.com"},
        {23, "57medicalpw@gmail.com"},
        {24, "57medicalka@gmail.com"},
        {25, "57medicalpk@gmail.com"},
        {26, "57medicalwl@gmail.com"}
    }

    Private ReadOnly _attemptCounts As New Dictionary(Of String, Integer)
    Private ReadOnly _attemptMeta As New Dictionary(Of String, LoginAttempt)
    Private ReadOnly _codes As New Dictionary(Of String, CachedCode)
    Private ReadOnly _parsed As New Dictionary(Of String, MessageInfo)

    Private ReadOnly _idle As New ManualResetEvent(True)
    Private _gmail As GmailService
    Private _authError As Exception
    Private _polling As Boolean
    Private _pollGeneration As Integer
    Private _attemptTotal As Integer

    Private Sub New()
        Dim t As New Thread(AddressOf Authenticate)
        t.IsBackground = True
        t.Name = "OTPServiceAuth"
        t.Start()
    End Sub

    Public Shared Function UsesOtp(schemeNumber As String) As Boolean
        If String.IsNullOrEmpty(schemeNumber) Then Return False
        Return schemeNumber.StartsWith("03") OrElse schemeNumber.StartsWith("04") OrElse schemeNumber.StartsWith("05")
    End Function

    Public Shared Sub StartForClaims(schemeNumber As String)
        If Not UsesOtp(schemeNumber) Then Return
        Ensure()
    End Sub

    ' A worker waiting for a code. CHECKING runs only while this count is above zero.
    ' Each Begin needs one End.
    Public Shared Function BeginLoginAttempt(schemeNumber As String, storeId As Integer) As Boolean
        If Not UsesOtp(schemeNumber) Then Return False
        Return Ensure().AddAttempt(schemeNumber, storeId)
    End Function

    Public Shared Sub EndLoginAttempt(schemeNumber As String, storeId As Integer)
        Dim svc As OTPService = Nothing
        SyncLock Gate
            svc = _service
        End SyncLock
        If svc Is Nothing Then Return
        svc.RemoveAttempt(schemeNumber, storeId)
    End Sub

    Public Shared Function SubmitLoginOtp(ac As AspenChrome, managedCareNumber As String, storeId As Integer) As Boolean
        If ac Is Nothing OrElse Not UsesOtp(managedCareNumber) Then Return False
        Dim header = ac.getText(iType.XPath, "//*[@id='headerBar']/table/tbody/tr/td[2]")
        If header IsNot Nothing AndAlso header.Contains("Welcome") Then
            If managedCareNumber IsNot Nothing AndAlso managedCareNumber.StartsWith("03") Then FhnPwTrace.Step(ac, Nothing, "otp-skip", "welcome already present", storeId, managedCareNumber)
            Return True
        End If

        Dim armed = BeginLoginAttempt(managedCareNumber, storeId)
        Dim otp As String = ""
        Dim waitSw = Stopwatch.StartNew()
        Try
            If Not armed Then
                If managedCareNumber IsNot Nothing AndAlso managedCareNumber.StartsWith("03") Then FhnPwTrace.Fail(ac, Nothing, "otp", "attempt not armed", storeId, managedCareNumber)
                Return False
            End If
            If managedCareNumber IsNot Nothing AndAlso managedCareNumber.StartsWith("03") Then FhnPwTrace.Step(ac, Nothing, "otp-wait", "waiting for code", storeId, managedCareNumber)
            otp = Ensure().WaitForCode(managedCareNumber, storeId)
        Finally
            If armed Then EndLoginAttempt(managedCareNumber, storeId)
        End Try
        If managedCareNumber IsNot Nothing AndAlso managedCareNumber.StartsWith("03") Then
            FhnPwTrace.Step(ac, Nothing, "otp-wait-done", "gotCode=" & (Not String.IsNullOrEmpty(otp)).ToString() & " ms=" & waitSw.ElapsedMilliseconds.ToString(), storeId, managedCareNumber)
        End If
        If String.IsNullOrEmpty(otp) Then
            If managedCareNumber IsNot Nothing AndAlso managedCareNumber.StartsWith("03") Then FhnPwTrace.Fail(ac, Nothing, "otp", "no code", storeId, managedCareNumber)
            Return False
        End If
        If managedCareNumber.StartsWith("03") Then
            ac.setValue(iType.Name, NAME_OTPINPUTELEMENT_FHN, otp)
            Dim otpSubmit = ac.click(iType.ID, NAME_OTPSUBMITBUTTON_FHN)
            FhnPwTrace.Step(ac, Nothing, "otp-submit", "clicked=" & otpSubmit.ToString(), storeId, managedCareNumber)
        ElseIf managedCareNumber.StartsWith("04") Then
            ac.setValue(iType.ID, "otp-id", otp)
            ac.click(iType.ID, "submit-button-id")
        ElseIf managedCareNumber.StartsWith("05") Then
            ac.setValue(iType.Name, NAME_OTPINPUTELEMENT_IHP, otp)
            ac.click(iType.Name, NAME_OTPSUBMITBUTTON_IHP)
        End If
        Return True
    End Function

    Private Shared Function Ensure() As OTPService
        SyncLock Gate
            If _service Is Nothing Then
                _service = New OTPService()
                Debug.WriteLine("OTP service started")
            End If
            Return _service
        End SyncLock
    End Function

    Private Shared Function AttemptKey(storeId As Integer, schemeNumber As String) As String
        Dim prefix = "03"
        If schemeNumber IsNot Nothing AndAlso schemeNumber.StartsWith("05") Then
            prefix = "05"
        ElseIf schemeNumber IsNot Nothing AndAlso schemeNumber.StartsWith("04") Then
            prefix = "04"
        End If
        Return storeId.ToString() & "|" & prefix
    End Function

    Private Shared Function IsRecentWhen(emailDate As DateTime?) As Boolean
        If Not emailDate.HasValue Then Return False
        Dim seconds = CInt(DateDiff(DateInterval.Second, emailDate.Value, NowSgt()))
        Return seconds <= 45 AndAlso seconds >= -15
    End Function

    Private Shared ReadOnly SgtOffset As TimeSpan = TimeSpan.FromHours(8)

    Private Shared Function NowSgt() As DateTime
        Return DateTimeOffset.UtcNow.ToOffset(SgtOffset).DateTime
    End Function

    Private Sub Authenticate()
        Try
            Dim gmail = InitializeGmailService()
            SyncLock Gate
                _gmail = gmail
            End SyncLock
            Debug.WriteLine("OTP gmail ready")
        Catch ex As Exception
            SyncLock Gate
                _authError = ex
            End SyncLock
            Debug.WriteLine("OTP gmail auth failed " & ex.Message)
        End Try
    End Sub

    Private Function AddAttempt(schemeNumber As String, storeId As Integer) As Boolean
        Dim email As String = Nothing
        If Not EMAIL_DIRECTORY.TryGetValue(storeId, email) Then
            Debug.WriteLine($"OTP no mailbox for store {storeId}")
            Return False
        End If
        Dim key = AttemptKey(storeId, schemeNumber)
        SyncLock Gate
            Dim n As Integer = 0
            _attemptCounts.TryGetValue(key, n)
            _attemptCounts(key) = n + 1
            _attemptTotal += 1
            _attemptMeta(key) = New LoginAttempt With {
                .Key = key,
                .StoreId = storeId,
                .Scheme = schemeNumber,
                .Email = email
            }
            If n = 0 Then Debug.WriteLine($"OTP listen store {storeId:D2} {schemeNumber}")
            _idle.Reset()
            If Not _polling Then StartPollerLocked()
        End SyncLock
        Return True
    End Function

    Private Sub RemoveAttempt(schemeNumber As String, storeId As Integer)
        If Not UsesOtp(schemeNumber) Then Return
        Dim key = AttemptKey(storeId, schemeNumber)
        SyncLock Gate
            Dim n As Integer = 0
            If Not _attemptCounts.TryGetValue(key, n) OrElse n <= 0 Then Return
            If n = 1 Then
                _attemptCounts.Remove(key)
                _attemptMeta.Remove(key)
            Else
                _attemptCounts(key) = n - 1
            End If
            _attemptTotal -= 1
            If n = 1 Then Debug.WriteLine($"OTP idle store {storeId:D2}")
            If _attemptTotal <= 0 Then
                _attemptTotal = 0
                _idle.Set()
            End If
        End SyncLock
    End Sub

    Private Sub StartPollerLocked()
        _pollGeneration += 1
        _polling = True
        Dim gen = _pollGeneration
        Dim t As New Thread(Sub() PollLoop(gen))
        t.IsBackground = True
        t.Name = "OTPService"
        t.Start()
    End Sub

    Private Function CopyAttempts() As List(Of LoginAttempt)
        Return _attemptMeta.Values.ToList()
    End Function

    Private Sub PollLoop(gen As Integer)
        Debug.WriteLine("OTP CHECKING")
        Try
            Do
                Dim pending As List(Of LoginAttempt) = Nothing
                Dim gmail As GmailService = Nothing
                SyncLock Gate
                    If gen <> _pollGeneration OrElse _attemptTotal = 0 Then Return
                    pending = CopyAttempts()
                    gmail = _gmail
                End SyncLock
                Dim started = Environment.TickCount
                If gmail IsNot Nothing AndAlso pending IsNot Nothing AndAlso pending.Count > 0 Then
                    Try
                        PollOnce(gmail, pending)
                    Catch ex As Exception
                        Debug.WriteLine("OTP poll " & ex.Message)
                    End Try
                End If
                Dim elapsed = Environment.TickCount - started
                Dim waitMs = Math.Max(0, 1000 - elapsed)
                If Not _idle.WaitOne(waitMs) Then Continue Do
                SyncLock Gate
                    If gen <> _pollGeneration OrElse _attemptTotal = 0 Then Return
                    _idle.Reset()
                End SyncLock
            Loop
        Finally
            Handoff(gen)
        End Try
    End Sub

    ' Leave CHECKING. If a waiter arrived while this thread was exiting, start the next one before dropping the flag.
    Private Sub Handoff(gen As Integer)
        Dim stayingOff As Boolean = False
        SyncLock Gate
            If gen <> _pollGeneration Then Return
            _polling = False
            If _attemptTotal > 0 Then
                StartPollerLocked()
            Else
                _parsed.Clear()
                _codes.Clear()
                _idle.Set()
                stayingOff = True
            End If
        End SyncLock
        If stayingOff Then Debug.WriteLine("OTP OFF")
    End Sub

    Private Function WaitForCode(schemeNumber As String, storeId As Integer) As String
        Dim key = AttemptKey(storeId, schemeNumber)
        Dim authDeadline = DateTime.UtcNow.AddSeconds(WaitSeconds)
        Do
            Dim ready As Boolean = False
            Dim authFailed As Boolean = False
            SyncLock Gate
                ready = _gmail IsNot Nothing
                authFailed = _authError IsNot Nothing AndAlso Not ready
            End SyncLock
            If ready Then Exit Do
            If authFailed OrElse DateTime.UtcNow >= authDeadline Then Return ""
            Thread.Sleep(250)
        Loop

        Dim deadline = DateTime.UtcNow.AddSeconds(WaitSeconds)
        Do
            Dim code As String = ""
            SyncLock Gate
                Dim cached As CachedCode = Nothing
                If _codes.TryGetValue(key, cached) AndAlso cached IsNot Nothing AndAlso IsRecentWhen(cached.EmailDate) Then
                    code = cached.Code
                End If
            End SyncLock
            If code <> "" Then Return code
            If DateTime.UtcNow >= deadline Then Return ""
            Thread.Sleep(250)
        Loop
    End Function

    Private Sub PollOnce(gmail As GmailService, attempts As List(Of LoginAttempt))
        Dim emails = attempts.
            Select(Function(a) a.Email).
            Where(Function(e) Not String.IsNullOrWhiteSpace(e)).
            Distinct(StringComparer.OrdinalIgnoreCase).
            ToList()
        If emails.Count = 0 Then Return
        Dim messages = ListMessages(gmail, attempts)
        If messages Is Nothing Then Return
        For Each msg In messages
            If msg Is Nothing OrElse String.IsNullOrEmpty(msg.Id) Then Continue For
            Dim info = CachedOrFetch(gmail, msg.Id)
            Publish(info, attempts)
        Next
    End Sub

    Private Function CachedOrFetch(gmail As GmailService, id As String) As MessageInfo
        SyncLock Gate
            Dim existing As MessageInfo = Nothing
            If _parsed.TryGetValue(id, existing) Then Return existing
        End SyncLock
        Dim full = GetFullMessage(gmail, id)
        If full Is Nothing Then Return Nothing
        Dim info As MessageInfo
        Try
            info = New MessageInfo(full)
        Catch ex As Exception
            Debug.WriteLine("OTP parse " & ex.Message)
            Return Nothing
        End Try
        Debug.WriteLine($"OTP {info.SenderDisplay} {info.OTP} {info.EmailDate} {info.SecondsAgo}s {If(info.IsRecent, "*****", "")}")
        SyncLock Gate
            _parsed(id) = info
        End SyncLock
        Return info
    End Function

    Private Sub Publish(info As MessageInfo, attempts As List(Of LoginAttempt))
        If info Is Nothing OrElse String.IsNullOrEmpty(info.OTP) OrElse Not info.IsRecent Then Return
        Dim oneMailbox = attempts.Select(Function(a) a.Email).Distinct(StringComparer.OrdinalIgnoreCase).Count() = 1
        For Each attempt In attempts
            If attempt Is Nothing Then Continue For
            If Not info.AddressedTo(attempt.Email) AndAlso Not oneMailbox Then Continue For
            If attempt.Scheme IsNot Nothing AndAlso attempt.Scheme.StartsWith("05") Then
                If Not info.IsIHP Then Continue For
            ElseIf attempt.Scheme IsNot Nothing AndAlso attempt.Scheme.StartsWith("04") Then
                If Not info.IsPWS Then Continue For
            ElseIf Not info.IsFHN Then
                Continue For
            End If
            If TryStore(attempt, info) Then
                Debug.WriteLine($"OTP cached store {attempt.StoreId:D2} {info.OTP}")
            End If
        Next
    End Sub

    Private Function TryStore(attempt As LoginAttempt, info As MessageInfo) As Boolean
        If attempt Is Nothing OrElse Not info.EmailDate.HasValue OrElse String.IsNullOrEmpty(info.OTP) Then Return False
        SyncLock Gate
            Dim existing As CachedCode = Nothing
            If _codes.TryGetValue(attempt.Key, existing) AndAlso existing IsNot Nothing Then
                If existing.EmailDate >= info.EmailDate.Value Then Return False
            End If
            _codes(attempt.Key) = New CachedCode With {.Code = info.OTP, .EmailDate = info.EmailDate.Value}
        End SyncLock
        Return True
    End Function

    Private Function ListMessages(gmail As GmailService, attempts As List(Of LoginAttempt)) As IList(Of GmailData.Message)
        Dim emails = attempts.
            Select(Function(a) a.Email).
            Where(Function(e) Not String.IsNullOrWhiteSpace(e)).
            Distinct(StringComparer.OrdinalIgnoreCase).
            ToList()
        Dim subjects As New List(Of String)
        If attempts.Any(Function(a) a.Scheme IsNot Nothing AndAlso Not a.Scheme.StartsWith("04")) Then subjects.Add("subject:Notification")
        If attempts.Any(Function(a) a.Scheme IsNot Nothing AndAlso a.Scheme.StartsWith("04")) Then subjects.Add("subject:""OTP Verification""")
        If subjects.Count = 0 Then subjects.Add("subject:Notification")
        Dim subjectQ = If(subjects.Count = 1, subjects(0), "(" & String.Join(" OR ", subjects) & ")")
        Dim request = gmail.Users.Messages.List("me")
        If emails.Count = 1 Then
            request.Q = $"{subjectQ} to:{emails(0)} newer_than:2d"
        Else
            Dim tos = String.Join(" OR ", emails.Select(Function(e) "to:" & e))
            request.Q = $"{subjectQ} ({tos}) newer_than:2d"
        End If
        request.MaxResults = Math.Min(30, Math.Max(5, emails.Count * 3))
        Return request.Execute()?.Messages
    End Function

    Private Function GetFullMessage(gmail As GmailService, msgId As String) As GmailData.Message
        Dim msgRequest = gmail.Users.Messages.Get("me", msgId)
        msgRequest.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Full
        Return msgRequest.Execute()
    End Function

    Private Function InitializeGmailService() As GmailService
        Dim ci As String = "275172784026-b3tda5fp3mt424ekmbtb9fd2fk8o27cs.apps.googleusercontent.com"
        Dim cs As String = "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"
        Dim scopes As String() = {GmailService.Scope.GmailReadonly}
        Dim cred = GoogleWebAuthorizationBroker.AuthorizeAsync(New ClientSecrets With {.ClientId = ci, .ClientSecret = cs}, scopes, "user", CancellationToken.None).Result
        Return New GmailService(New BaseClientService.Initializer() With {.HttpClientInitializer = cred, .ApplicationName = "McGrindr"})
    End Function

    Private Class LoginAttempt
        Public Key As String
        Public StoreId As Integer
        Public Scheme As String
        Public Email As String
    End Class

    Private Class CachedCode
        Public Code As String
        Public EmailDate As DateTime
    End Class

    Private Class MessageInfo
        Private Const REGEX_OTP_FHN = "Your Online OTP \(One Time Password\) is (\d+)."
        Private Const REGEX_OTP_IHP = "\b(\d{6})\b"
        Private Const REGEX_OTP_PWS = "Your OTP is (\d+)"

        Private ReadOnly _msg As GmailData.Message
        Private ReadOnly _sender As String
        Private ReadOnly _dateString As String
        Private ReadOnly _emailDate As DateTime?
        Private ReadOnly _otp As String

        Public Sub New(msg As GmailData.Message)
            _msg = msg
            Dim headers = _msg?.Payload?.Headers
            _sender = ""
            _dateString = ""
            If headers IsNot Nothing Then
                _sender = If(headers.FirstOrDefault(Function(x) x.Name = "From")?.Value?.Replace("<", "").Replace(">", ""), "")
                _dateString = If(headers.FirstOrDefault(Function(x) x.Name = "Date")?.Value, "").Trim()
            End If
            _emailDate = ParseEmailDate(_dateString)
            _otp = ExtractOTP()
        End Sub

        Public ReadOnly Property SenderDisplay As String
            Get
                If IsFHN Then Return "FHN"
                If IsIHP Then Return "IHP"
                If IsPWS Then Return "PWS"
                Return "XXX"
            End Get
        End Property

        Public ReadOnly Property IsFHN() As Boolean
            Get
                Return _sender.Contains("fullerton") OrElse _sender.Contains("2xsecure.net")
            End Get
        End Property

        Public ReadOnly Property IsIHP() As Boolean
            Get
                Return _sender.Contains("ihp")
            End Get
        End Property

        Public ReadOnly Property IsPWS() As Boolean
            Get
                Return _sender.IndexOf("ixchange.com.sg", StringComparison.OrdinalIgnoreCase) >= 0
            End Get
        End Property

        Public ReadOnly Property EmailDate As DateTime?
            Get
                Return _emailDate
            End Get
        End Property

        Public ReadOnly Property SecondsAgo As Integer
            Get
                If Not _emailDate.HasValue Then Return -9999
                Return CInt(DateDiff(DateInterval.Second, _emailDate.Value, NowSgt()))
            End Get
        End Property

        Public ReadOnly Property IsRecent As Boolean
            Get
                Return IsRecentWhen(_emailDate)
            End Get
        End Property

        Public ReadOnly Property OTP As String
            Get
                Return _otp
            End Get
        End Property

        Public Function AddressedTo(email As String) As Boolean
            If String.IsNullOrEmpty(email) OrElse _msg?.Payload?.Headers Is Nothing Then Return False
            For Each h In _msg.Payload.Headers
                If h Is Nothing OrElse h.Name Is Nothing OrElse h.Value Is Nothing Then Continue For
                If Not h.Name.Equals("To", StringComparison.OrdinalIgnoreCase) AndAlso
                   Not h.Name.Equals("Delivered-To", StringComparison.OrdinalIgnoreCase) AndAlso
                   Not h.Name.Equals("Cc", StringComparison.OrdinalIgnoreCase) Then Continue For
                If h.Value.IndexOf(email, StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
            Next
            Return False
        End Function

        Private ReadOnly Property BodyString As String
            Get
                If _msg Is Nothing Then Return ""
                If IsFHN OrElse IsPWS Then Return If(_msg.Snippet, "")
                If Not IsIHP OrElse _msg.Payload Is Nothing Then Return ""
                Try
                    Dim data As String = MsgNestedParts(_msg.Payload.Parts).Replace("-", "+").Replace("_", "/")
                    Return Encoding.UTF8.GetString(Convert.FromBase64String(data))
                Catch
                    Return ""
                End Try
            End Get
        End Property

        Private Shared Function ParseEmailDate(header As String) As DateTime?
            If String.IsNullOrWhiteSpace(header) Then Return Nothing
            Dim parsed As DateTimeOffset
            If DateTimeOffset.TryParse(header, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AllowWhiteSpaces, parsed) Then
                Return parsed.ToOffset(SgtOffset).DateTime
            End If
            Dim clock As DateTime
            If DateTime.TryParse(header, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AllowWhiteSpaces, clock) Then
                Return clock
            End If
            Return Nothing
        End Function

        Private Function ExtractOTP() As String
            If IsPWS Then
                Dim fromSnippet = RegexFirstCapGrp(If(_msg?.Snippet, ""), REGEX_OTP_PWS)
                If Not String.IsNullOrEmpty(fromSnippet) Then Return fromSnippet
            End If
            Dim body = BodyString
            If String.IsNullOrEmpty(body) Then Return ""
            Dim regex As String = If(IsPWS, REGEX_OTP_PWS, If(IsFHN, REGEX_OTP_FHN, If(IsIHP, REGEX_OTP_IHP, "")))
            If regex = "" Then Return ""
            Dim code = RegexFirstCapGrp(body, regex)
            If code Is Nothing Then Return ""
            Return code
        End Function
    End Class
End Class
