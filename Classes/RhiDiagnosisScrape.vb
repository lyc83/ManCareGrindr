Imports System.Data.SqlClient
Imports Newtonsoft.Json.Linq
Imports ManCareGrindr.AspenChrome

Public Class RhiDiagnosisScrape
    Private Const SearchUrl As String = "https://rafflesone.rafflesmedical.com/ACBilling/TPA/OutpatientClaim/SearchDiagnosis"
    Private ReadOnly _progress As Action(Of String)

    Public Sub New(progress As Action(Of String))
        _progress = progress
    End Sub

    Public Function Run(ac As AspenChrome) As String
        If ac Is Nothing Then Return "No browser."
        Dim visitDate = ReadVisitDate(ac)
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim saved = 0
        Dim skipped = 0
        Dim searches = 0
        Dim clock As Stopwatch = Stopwatch.StartNew()
        For Each letter In "ABCDEFGHIJKLMNOPQRSTUVWXYZ"
            For num = 0 To 99
                searches += 1
                Dim probe = letter.ToString() & num.ToString("00")
                Dim one As Stopwatch = Stopwatch.StartNew()
                Report(probe & "  " & saved.ToString())
                Dim body = "parameter=" & probe & "&visitDate=" & Uri.EscapeDataString(visitDate)
                Dim text = ac.FetchPost(SearchUrl, body)
                If text.IndexOf("An error has occurred", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                   text.IndexOf("ErrorRedirect", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    one.Stop()
                    Debug.WriteLine("RHIDx " & probe & " error page ms=" & one.ElapsedMilliseconds.ToString() & " elapsed=" & Elapsed(clock))
                    Return "SearchDiagnosis returned the site error page at " & probe & ". Saved " & saved.ToString() & ". visit=" & visitDate
                End If
                Dim list As JArray = Nothing
                Dim parsed = False
                Try
                    list = TryCast(JObject.Parse(text)("diagnosisList"), JArray)
                    parsed = True
                Catch
                End Try
                If Not parsed Then
                    one.Stop()
                    Debug.WriteLine("RHIDx " & probe & " not json ms=" & one.ElapsedMilliseconds.ToString() & " " & Left(text, 120).Replace(vbCr, " ").Replace(vbLf, " "))
                    Return "SearchDiagnosis was not JSON at " & probe & ". Saved " & saved.ToString() & ". " & Left(text, 180)
                End If
                Dim rows = 0
                Dim wrote = 0
                If list IsNot Nothing Then
                    For Each item As JObject In list
                        rows += 1
                        Dim code = If(item.Value(Of String)("DiagnosisCode"), "").Trim()
                        If code = "" OrElse Not seen.Add(code) Then
                            skipped += 1
                            Continue For
                        End If
                        If Upsert(code, item.Value(Of String)("Description"), item.Value(Of String)("DiagnosisSeverity")) Then
                            saved += 1
                            wrote += 1
                        Else
                            skipped += 1
                        End If
                    Next
                End If
                one.Stop()
                Debug.WriteLine("RHIDx " & probe & " rows=" & rows.ToString() & " new=" & wrote.ToString() & " ms=" & one.ElapsedMilliseconds.ToString() & " saved=" & saved.ToString() & " elapsed=" & Elapsed(clock))
                If searches Mod 10 = 0 Then Debug.WriteLine("RHIDx 10 searches=" & searches.ToString() & " at " & probe & " saved=" & saved.ToString() & " elapsed=" & Elapsed(clock))
                If searches Mod 100 = 0 Then Debug.WriteLine("RHIDx 100 searches=" & searches.ToString() & " at " & probe & " saved=" & saved.ToString() & " elapsed=" & Elapsed(clock))
                'If searches < 2600 Then Threading.Thread.Sleep(200)
            Next
        Next
        clock.Stop()
        Debug.WriteLine("RHIDx done searches=" & searches.ToString() & " saved=" & saved.ToString() & " skipped=" & skipped.ToString() & " elapsed=" & Elapsed(clock))
        Return "Saved " & saved.ToString() & " diagnoses across " & searches.ToString() & " categories. Skipped " & skipped.ToString() & ". " & Elapsed(clock) & ". visit=" & visitDate
    End Function

    Private Shared Function Elapsed(clock As Stopwatch) As String
        Return clock.Elapsed.ToString("hh\:mm\:ss\.fff")
    End Function

    Private Sub Report(text As String)
        If _progress IsNot Nothing Then _progress(text)
    End Sub

    Private Shared Function ReadVisitDate(ac As AspenChrome) As String
        Dim raw = ""
        Try
            raw = Convert.ToString(ac.jsExecute(
                "var m=location.search.match(/[?&]SearchVisitDate=([^&]*)/);" &
                "if(!m) return '';" &
                "var visit=decodeURIComponent(m[1].replace(/\+/g,' '));" &
                "if(/^\d{4}-\d{2}-\d{2}$/.test(visit)){var p=visit.split('-'); return p[2]+'/'+p[1]+'/'+p[0];}" &
                "return visit;"))
        Catch
        End Try
        If String.IsNullOrWhiteSpace(raw) Then Return Date.Today.ToString("dd/MM/yyyy")
        Return raw.Trim()
    End Function

    Private Shared Function Upsert(code As String, description As String, severity As String) As Boolean
        Const sql =
            "IF EXISTS (SELECT 1 FROM mnc.DiagnosisRHI WHERE DiagnosisCode=@code) " &
            "UPDATE mnc.DiagnosisRHI SET Description=@descr, DiagnosisSeverity=@sev, ScrapedAt=SYSDATETIME() WHERE DiagnosisCode=@code " &
            "ELSE " &
            "INSERT INTO mnc.DiagnosisRHI (DiagnosisCode, Description, DiagnosisSeverity) VALUES (@code, @descr, @sev)"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@code", SqlDbType.NVarChar, 20).Value = Clip(code, 20)
                cm.Parameters.Add("@descr", SqlDbType.NVarChar, 400).Value = Clip(If(description, ""), 400)
                cm.Parameters.Add("@sev", SqlDbType.NVarChar, 120).Value = DbStr(Clip(severity, 120))
                cn.Open()
                Return cm.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function

    Private Shared Function Clip(value As String, max As Integer) As String
        If String.IsNullOrEmpty(value) OrElse value.Length <= max Then Return value
        Return value.Substring(0, max)
    End Function

    Private Shared Function DbStr(value As String) As Object
        If String.IsNullOrEmpty(value) Then Return DBNull.Value
        Return value
    End Function
End Class
