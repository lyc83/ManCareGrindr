Imports System.IO
Imports ManCareGrindr.AspenChrome

' Temporary FHN CLAIMPW trace. Change Level to downmoderate or turn this off.
' Call sites are one-liners named FhnPwTrace.* so they can be found and removed later.
' SUPER EXTREME writes to the local worker log, plus a local HTML snapshot on failure.
Public Module FhnPwTrace
    Public Enum TraceLevel
        Off = 0
        Lax = 1
        Normal = 2
        [Step] = 3
        Detailed = 4
        Meticulous = 5
        SuperExtreme = 6
    End Enum

    Public Const Level As TraceLevel = TraceLevel.SuperExtreme

    Public Sub [Step](ac As AspenChrome, claim As ManagedCareClaim, phase As String, message As String,
                      Optional storeId As Integer = 0, Optional scheme As String = Nothing)
        Write(TraceLevel.Step, ac, claim, phase, message, False, storeId, scheme)
    End Sub

    Public Sub Detail(ac As AspenChrome, claim As ManagedCareClaim, phase As String, message As String,
                      Optional storeId As Integer = 0, Optional scheme As String = Nothing)
        Write(TraceLevel.Detailed, ac, claim, phase, message, False, storeId, scheme)
    End Sub

    Public Sub Fail(ac As AspenChrome, claim As ManagedCareClaim, phase As String, message As String,
                    Optional storeId As Integer = 0, Optional scheme As String = Nothing)
        Write(TraceLevel.Lax, ac, claim, phase, message, True, storeId, scheme)
    End Sub

    ' Drug-fill lines stay local and skip the wide page-facts dump.
    Public Sub DrugFill(ac As AspenChrome, claim As ManagedCareClaim, phase As String, message As String)
        If Level = TraceLevel.Off OrElse Level < TraceLevel.Detailed Then Return
        Dim storeId = 0
        Dim scheme = "03"
        If claim IsNot Nothing Then
            storeId = claim.StoreID
            If Not String.IsNullOrEmpty(claim.Scheme) Then scheme = claim.Scheme
        End If
        Dim url = ""
        Dim title = ""
        If ac IsNot Nothing Then
            Try
                Dim raw = ac.jsExecute("return (location.pathname+location.search)+'\t'+((document.getElementById('pageTitle')||{}).innerText||document.title||'');")
                Dim bits = If(raw, "").ToString().Split(ControlChars.Tab)
                If bits.Length > 0 Then url = bits(0).Trim()
                If bits.Length > 1 Then title = bits(1).Replace(vbCr, " ").Replace(vbLf, " ").Trim()
            Catch
            End Try
        End If
        Dim line = "PWTRACE " & If(phase, "") & " " & If(message, "")
        If url <> "" Then line &= " url=" & url
        If title <> "" Then line &= " title=" & title
        Logger.Log(scheme, storeId, line)
    End Sub

    Private Sub Write(minLevel As TraceLevel, ac As AspenChrome, claim As ManagedCareClaim, phase As String, message As String,
                      failed As Boolean, storeId As Integer, scheme As String)
        If Level = TraceLevel.Off OrElse Level < minLevel Then Return
        If claim IsNot Nothing Then
            If storeId = 0 Then storeId = claim.StoreID
            If String.IsNullOrEmpty(scheme) Then scheme = claim.Scheme
        End If

        Dim url = ""
        Dim title = ""
        Dim facts = ""
        If Level >= TraceLevel.Step AndAlso ac IsNot Nothing Then
            facts = PageFacts(ac, Level >= TraceLevel.SuperExtreme OrElse failed)
            url = Fact(facts, "url")
            title = Fact(facts, "title")
        End If

        Dim snapPath = ""
        If failed AndAlso Level >= TraceLevel.SuperExtreme AndAlso ac IsNot Nothing Then
            snapPath = SaveSnapshot(ac, claim, phase)
        End If

        Dim line = "PWTRACE " & If(phase, "") & " " & If(message, "")
        If url <> "" Then line &= " url=" & url
        If title <> "" Then line &= " title=" & title
        If snapPath <> "" Then line &= " snapshot=" & snapPath
        Logger.Log(If(scheme, "03"), storeId, line)

        If Level >= TraceLevel.Meticulous AndAlso facts <> "" Then
            Logger.Log(If(scheme, "03"), storeId, "PWTRACE " & If(phase, "") & " facts " & facts)
        End If
    End Sub

    Private Function PageFacts(ac As AspenChrome, wide As Boolean) As String
        Try
            Dim limit = If(wide, 3500, 1200)
            Dim raw = ac.jsExecute(
                "return (function(){" &
                "var t=document.getElementById('pageTitle');" &
                "var h=document.querySelector('#headerBar');" &
                "var err=document.querySelector('.errorMessage,.LastMsg,.noticeMessage');" &
                "var body=(document.body&& (document.body.innerText||''))||'';" &
                "body=body.replace(/\s+/g,' ').trim();" &
                "return JSON.stringify({" &
                "url:(location.pathname+location.search).slice(0,180)," &
                "title:t?(t.innerText||'').replace(/\s+/g,' ').trim().slice(0,80):(document.title||'').slice(0,80)," &
                "welcome:h?(h.innerText||'').replace(/\s+/g,' ').trim().slice(0,80):''," &
                "error:err?(err.innerText||err.textContent||'').replace(/\s+/g,' ').trim().slice(0,160):''," &
                "hasIdn:!!document.getElementsByName('patient.idn')[0]," &
                "hasOtp:!!document.getElementsByName('user.otp')[0]," &
                "hasSave:!!document.getElementById('saveVisitButton')," &
                "hasSubmit:!!document.getElementById('visitActionSubmit')," &
                "text:body.slice(0," & limit.ToString() & ")" &
                "});" &
                "})()")
            If raw Is Nothing Then Return ""
            Return raw.ToString()
        Catch ex As Exception
            Return "facts-error " & ex.Message
        End Try
    End Function

    Private Function Fact(facts As String, key As String) As String
        If String.IsNullOrEmpty(facts) Then Return ""
        Try
            Dim o = Newtonsoft.Json.Linq.JObject.Parse(facts)
            Dim token = o(key)
            If token Is Nothing Then Return ""
            Return token.ToString()
        Catch
            Return ""
        End Try
    End Function

    Private Function SaveSnapshot(ac As AspenChrome, claim As ManagedCareClaim, phase As String) As String
        Try
            Dim dir = Path.Combine(Logger.RunDirectory, "pwtrace")
            Directory.CreateDirectory(dir)
            Dim claimPart = If(claim Is Nothing, "login", claim.ID.ToString())
            Dim fileName = DateTime.Now.ToString("HHmmssfff") & "-" & claimPart & "-" & If(phase, "fail") & ".html"
            Dim snapFile = Path.Combine(dir, fileName)
            Dim html = ""
            Try
                Dim raw = ac.jsExecute("return document.documentElement ? document.documentElement.outerHTML : '';")
                If raw IsNot Nothing Then html = raw.ToString()
            Catch ex As Exception
                html = "snapshot failed " & ex.Message
            End Try
            File.WriteAllText(snapFile, html)
            Return snapFile
        Catch
            Return ""
        End Try
    End Function
End Module
