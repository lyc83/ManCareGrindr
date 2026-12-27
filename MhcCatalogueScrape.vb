Imports System.Data.Entity
Imports System.Data.SqlClient
Imports System.Globalization
Imports System.Text.RegularExpressions
Imports ManCareGrindr.AspenChrome
Imports OpenQA.Selenium

Public Class MhcScrapeProgress
    Public Catalogue As String = ""
    Public Detail As String = ""
    Public Drugs As Integer
    Public Procedures As Integer
    Public Diagnoses As Integer
    Public LogLine As String = ""
End Class

Public Class MhcCatalogueScrape

    Private ReadOnly _progress As Action(Of MhcScrapeProgress)
    Private ReadOnly _state As New MhcScrapeProgress()

    Public Sub New(progress As Action(Of MhcScrapeProgress))
        _progress = progress
    End Sub

    Private Sub Publish(logLine As String)
        If _progress Is Nothing Then Return
        _progress(New MhcScrapeProgress With {
            .Catalogue = _state.Catalogue,
            .Detail = _state.Detail,
            .Drugs = _state.Drugs,
            .Procedures = _state.Procedures,
            .Diagnoses = _state.Diagnoses,
            .LogLine = If(logLine, "")
        })
    End Sub

    Private Sub Count(kind As String, n As Integer)
        Select Case kind
            Case "drug" : _state.Drugs += n
            Case "procedure" : _state.Procedures += n
            Case Else : _state.Diagnoses += n
        End Select
    End Sub

    Public Function Run(ac As AspenChrome) As String
        Dim claim = SeedClaim()
        If claim Is Nothing Then
            Publish("No completed 01A claim for store 1")
            Return "No completed 01A claim for store 1"
        End If
        _state.Catalogue = "Visit"
        _state.Detail = claim.PatientName
        Publish("Opening visit " & claim.VisitDate.ToString("dd-MMM-yy") & "  " & claim.PatientName)
        If Not New MhcClaimHandler().OpenCatalogueVisit(ac, claim) Then
            Publish("Visit did not open")
            Return "Visit did not open"
        End If
        Dim notes As New List(Of String)
        notes.Add(ScrapePopup(ac, "drug", "Drugs", "//input[contains(@onclick,'doSelectMasterDrug')]"))
        notes.Add(ScrapePopup(ac, "procedure", "Procedures", "//input[contains(@onclick,'doSelectMasterProcedure')]"))
        notes.Add(ScrapePopup(ac, "diagnosis", "Diagnoses", "//*[@name='SelectDiagnosisFromMaster' or contains(@onclick,'SelectDiagnosis') or contains(@onclick,'SelectIECDiagnosis')]"))
        Return String.Join(vbCrLf, notes)
    End Function

    Private Function SeedClaim() As ManagedCareClaim
        Using db As New ProdDB
            Return db.ManagedCareClaims.AsNoTracking().
                Where(Function(c) c.StoreID = 1 AndAlso c.Scheme = "01A" AndAlso c.Inactive = False AndAlso c.DoneBy IsNot Nothing AndAlso c.TPAID IsNot Nothing AndAlso c.TPAID <> "").
                OrderByDescending(Function(c) c.VisitDate).
                ThenByDescending(Function(c) c.ID).
                FirstOrDefault()
        End Using
    End Function

    Private Function ScrapePopup(ac As AspenChrome, kind As String, title As String, xpath As String) As String
        _state.Catalogue = title
        _state.Detail = "opening"
        Publish("Opening " & title.ToLower())
        ac.SwitchToMainTab()
        Dim handle = ac.clickOpenNewTabAndSwitch(iType.XPath, xpath)
        If String.IsNullOrEmpty(handle) Then
            Publish(title & ": popup did not open")
            Return title & ": popup did not open"
        End If
        Dim saved = ReadPages(ac, kind, ac.chrome.Url)
        ac.CloseTabAndSwitchBack(handle)
        Publish(title & " done, " & saved.ToString())
        Return title & ": " & saved.ToString()
    End Function

    Private Function ReadPages(ac As AspenChrome, kind As String, firstUrl As String) As Integer
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim saved = 0
        Dim url = firstUrl
        Dim previous = ""
        Dim started = DateTime.Now
        Dim finished = False
        Do
            Dim pages As List(Of String) = FetchNextPages(ac, url, 20)
            If pages.Count = 0 Then Exit Do
            Dim batch As New List(Of CatalogueRow)
            Dim lastHtml = ""
            Dim pageUrl = url
            Dim halt = False
            For Each html As String In pages
                lastHtml = html
                Dim rows = ReadCalls(html)
                If rows.Count = 0 Then
                    If saved = 0 AndAlso batch.Count = 0 Then Publish(_state.Catalogue & " page 1 had no rows  " & PageNote(html))
                    halt = True
                    Exit For
                End If
                If String.Equals(rows(0).Code, previous, StringComparison.OrdinalIgnoreCase) Then
                    halt = True
                    Exit For
                End If
                previous = rows(0).Code
                For Each row In rows
                    If seen.Add(row.Code) Then batch.Add(row)
                Next
                Dim nextUrl = NextHref(html, pageUrl)
                If nextUrl = "" OrElse String.Equals(nextUrl, pageUrl, StringComparison.OrdinalIgnoreCase) Then
                    finished = True
                    halt = True
                    pageUrl = ""
                    Exit For
                End If
                pageUrl = nextUrl
            Next
            SaveBatch(kind, batch, started)
            Count(kind, batch.Count)
            saved += batch.Count
            _state.Detail = PageSpan(lastHtml)
            Publish(Nothing)
            If halt OrElse pageUrl = "" Then Exit Do
            url = pageUrl
        Loop
        If finished Then
            Dim retired = RetireUnseen(kind, started)
            Publish(_state.Catalogue & " inactive " & retired.ToString())
        End If
        Return saved
    End Function

    Private Function FetchNextPages(ac As AspenChrome, startUrl As String, maxPages As Integer) As List(Of String)
        Dim pages As New List(Of String)
        If ac Is Nothing OrElse ac.chrome Is Nothing OrElse String.IsNullOrWhiteSpace(startUrl) Then Return pages
        Dim js = TryCast(ac.chrome, IJavaScriptExecutor)
        If js Is Nothing Then Return pages
        Dim script =
            "var url = arguments[0];" &
            "var maxPages = arguments[1];" &
            "var out = [];" &
            "var seen = {};" &
            "for (var n = 0; n < maxPages; n++) {" &
            "  if (!url || seen[url]) break;" &
            "  seen[url] = 1;" &
            "  var xhr = new XMLHttpRequest();" &
            "  xhr.open('GET', url, false);" &
            "  xhr.send(null);" &
            "  var html = xhr.responseText || '';" &
            "  out.push(html);" &
            "  var m = html.match(/<a[^>]*href\s*=\s*""([^""]*)""[^>]*>\s*Next\s*<\/a>/i);" &
            "  if (!m) break;" &
            "  var href = m[1].replace(/&" & "amp;/g, '&');" &
            "  url = new URL(href, url).href;" &
            "}" &
            "return out;"
        Dim raw = js.ExecuteScript(script, startUrl, maxPages)
        Dim list = TryCast(raw, IEnumerable)
        If list Is Nothing Then Return pages
        For Each item In list
            pages.Add(If(item, "").ToString())
        Next
        Return pages
    End Function

    Private Shared Function NextHref(html As String, baseUrl As String) As String
        If String.IsNullOrEmpty(html) Then Return ""
        Dim m = Regex.Match(html, "(?is)<a[^>]*href\s*=\s*""([^""]*)""[^>]*>\s*Next\s*</a>")
        If Not m.Success Then Return ""
        Dim href = System.Net.WebUtility.HtmlDecode(m.Groups(1).Value).Trim()
        If href = "" OrElse href = "#" Then Return ""
        Dim base As Uri = Nothing
        If Not Uri.TryCreate(baseUrl, UriKind.Absolute, base) Then Return href
        Return New Uri(base, href).AbsoluteUri
    End Function

    Private Shared Function PageSpan(html As String) As String
        Dim m = Regex.Match(If(html, ""), "(\d+\s*-\s*\d+\s+of\s+\d+)")
        If Not m.Success Then Return ""
        Return Regex.Replace(m.Groups(1).Value, "\s+", " ")
    End Function

    Private Shared Function PageNote(html As String) As String
        If String.IsNullOrEmpty(html) Then Return ""
        Dim title = Regex.Match(html, "(?is)<title>\s*(.*?)\s*</title>").Groups(1).Value
        title = Regex.Replace(title, "\s+", " ").Trim()
        If title.Length > 120 Then title = title.Substring(0, 120)
        Return title
    End Function

    Private Class CatalogueRow
        Public Code As String
        Public Name As String
        Public Unit As String
        Public UnitPrice As Decimal?
        Public MaxPrice As Decimal?
        Public MinPrice As Decimal?
        Public MaxQty As Decimal?
        Public Code2 As String
        Public Custom1 As String
        Public Custom2 As String
    End Class

    Private Shared Function ReadCalls(html As String) As List(Of CatalogueRow)
        Dim rows As New List(Of CatalogueRow)
        If String.IsNullOrEmpty(html) Then Return rows
        For Each m As Match In Regex.Matches(html, "on[Cc]lick\s*=\s*""[A-Za-z]+\(([^""]*)\)""", RegexOptions.IgnoreCase)
            Dim args = QuotedArgs(System.Net.WebUtility.HtmlDecode(m.Groups(1).Value))
            If args.Count < 2 Then Continue For
            Dim row As New CatalogueRow With {.Code = args(0).Trim(), .Name = args(1).Trim()}
            If row.Code = "" Then Continue For
            If args.Count >= 7 Then
                row.Unit = args(2)
                row.UnitPrice = Money(args(3))
                row.MaxPrice = Money(args(4))
                row.MaxQty = Money(args(5))
                row.Code2 = args(6)
                If args.Count > 8 Then row.MinPrice = Money(args(8))
                If args.Count > 9 Then row.Custom1 = args(9)
                If args.Count > 10 Then row.Custom2 = args(10)
            ElseIf args.Count >= 5 Then
                row.UnitPrice = Money(args(2))
                row.Custom1 = args(3)
                row.MaxPrice = Money(args(4))
                If args.Count > 5 Then row.Custom2 = args(5)
            End If
            rows.Add(row)
        Next
        Return rows
    End Function

    Private Shared Function QuotedArgs(callText As String) As List(Of String)
        Dim args As New List(Of String)
        For Each m As Match In Regex.Matches(callText, "'((?:\\'|[^'])*)'|""((?:\\""|[^""])*)""")
            Dim value = If(m.Groups(1).Success, m.Groups(1).Value, m.Groups(2).Value)
            args.Add(value.Replace("\'", "'").Replace("\""", """"))
        Next
        Return args
    End Function

    Private Shared Function Money(text As String) As Decimal?
        Dim n As Decimal
        If Decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, n) Then Return n
        Return Nothing
    End Function

    Private Shared Sub SaveBatch(kind As String, rows As List(Of CatalogueRow), seenAt As DateTime)
        If rows Is Nothing OrElse rows.Count = 0 Then Return
        Dim merge As String
        Select Case kind
            Case "drug"
                merge = "
MERGE mnc.DrugMHC AS t
USING #cat AS s ON t.DrugCode = s.Code
WHEN MATCHED THEN UPDATE SET
    DrugName=s.Name, DrugUOM=s.Unit, UnitPrice=s.UnitPrice, MaxPrice=s.MaxPrice, MinPrice=s.MinPrice, MaxQty=s.MaxQty, DrugCode2=s.Code2, Custom1=s.Custom1, Custom2=s.Custom2, Inactive=0, Last_Seen=@Seen
WHEN NOT MATCHED THEN INSERT (DrugCode, DrugCode2, DrugName, DrugUOM, UnitPrice, MaxPrice, MinPrice, MaxQty, Custom1, Custom2, Inactive, Last_Seen)
    VALUES (s.Code, s.Code2, s.Name, s.Unit, s.UnitPrice, s.MaxPrice, s.MinPrice, s.MaxQty, s.Custom1, s.Custom2, 0, @Seen);"
            Case "procedure"
                merge = "
MERGE mnc.ProcedureMHC AS t
USING #cat AS s ON t.ProcCode = s.Code
WHEN MATCHED THEN UPDATE SET
    ProcName=s.Name, UnitPrice=s.UnitPrice, MaxPrice=s.MaxPrice, MinPrice=s.MinPrice, Custom1=s.Custom1, Custom2=s.Custom2, Inactive=0, Last_Seen=@Seen
WHEN NOT MATCHED THEN INSERT (ProcCode, ProcName, UnitPrice, MaxPrice, MinPrice, Custom1, Custom2, Inactive, Last_Seen)
    VALUES (s.Code, s.Name, s.UnitPrice, s.MaxPrice, s.MinPrice, s.Custom1, s.Custom2, 0, @Seen);"
            Case Else
                merge = "
MERGE mnc.DiagnosisMHC AS t
USING #cat AS s ON t.Code = s.Code
WHEN MATCHED THEN UPDATE SET Description=s.Name, Code2=s.Code2, Inactive=0, Last_Seen=@Seen
WHEN NOT MATCHED THEN INSERT (Code, Code2, Description, Inactive, Last_Seen)
    VALUES (s.Code, s.Code2, s.Name, 0, @Seen);"
        End Select
        Dim table As New DataTable()
        table.Columns.Add("Code", GetType(String))
        table.Columns.Add("Code2", GetType(String))
        table.Columns.Add("Name", GetType(String))
        table.Columns.Add("Unit", GetType(String))
        table.Columns.Add("UnitPrice", GetType(Decimal))
        table.Columns.Add("MaxPrice", GetType(Decimal))
        table.Columns.Add("MinPrice", GetType(Decimal))
        table.Columns.Add("MaxQty", GetType(Decimal))
        table.Columns.Add("Custom1", GetType(String))
        table.Columns.Add("Custom2", GetType(String))
        For Each row In rows
            table.Rows.Add(
                DbValue(row.Code), DbValue(row.Code2), DbValue(row.Name), DbValue(row.Unit),
                DbValue(row.UnitPrice), DbValue(row.MaxPrice), DbValue(row.MinPrice), DbValue(row.MaxQty),
                DbValue(row.Custom1), DbValue(row.Custom2))
        Next
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("CREATE TABLE #cat (Code nvarchar(100) NOT NULL, Code2 nvarchar(100) NULL, Name nvarchar(400) NULL, Unit nvarchar(40) NULL, UnitPrice decimal(18,4) NULL, MaxPrice decimal(18,4) NULL, MinPrice decimal(18,4) NULL, MaxQty decimal(18,4) NULL, Custom1 nvarchar(100) NULL, Custom2 nvarchar(100) NULL)", cn)
                cm.ExecuteNonQuery()
            End Using
            Using bulk As New SqlBulkCopy(cn)
                bulk.DestinationTableName = "#cat"
                For Each column As DataColumn In table.Columns
                    bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName)
                Next
                bulk.WriteToServer(table)
            End Using
            Using cm As New SqlCommand(merge, cn)
                cm.Parameters.AddWithValue("@Seen", seenAt)
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Shared Function RetireUnseen(kind As String, seenAt As DateTime) As Integer
        Dim table = If(kind = "drug", "mnc.DrugMHC", If(kind = "procedure", "mnc.ProcedureMHC", "mnc.DiagnosisMHC"))
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("UPDATE " & table & " SET Inactive = 1 WHERE Last_Seen IS NULL OR Last_Seen < @Seen", cn)
                cm.Parameters.AddWithValue("@Seen", seenAt)
                cn.Open()
                Return cm.ExecuteNonQuery()
            End Using
        End Using
    End Function

    Private Shared Function DbValue(value As Object) As Object
        If value Is Nothing Then Return DBNull.Value
        If TypeOf value Is String AndAlso CStr(value) = "" Then Return DBNull.Value
        Return value
    End Function

End Class
