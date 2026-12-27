' Playwright actions for the same portal verbs Selenium performs.
' A choice that posts the page is waited out here. The claim rules stay in the handler.
Public Class PlaywrightMhcPage
    Implements IMhcPage
    Private ReadOnly _driver As PlayDriver

    Public Sub New(driver As PlayDriver)
        _driver = driver
    End Sub

    Public Function Click(kind As String, iden As String, Optional optionalControl As Boolean = False) As Boolean Implements IMhcPage.Click
        ' One in-page click. Playwright's own click checks the button again while a submit is leaving, and that cancels the POST.
        If Js("() => " & Lookup(kind, iden) & " ? 'yes' : 'no'") <> "yes" Then Return False
        Return FireAndWait("() => { var el = " & Lookup(kind, iden) & "; if (!el) return 'missing'; el.click(); return 'go'; }")
    End Function

    Public Function ClickJs(kind As String, iden As String) As Boolean Implements IMhcPage.ClickJs
        Return Click(kind, iden)
    End Function

    Public Function ClickLink(text As String) As Boolean Implements IMhcPage.ClickLink
        Dim probe = "() => { var want = " & Lit(text) & "; var a = [...document.querySelectorAll('a')].find(x => (x.innerText || '').replace(/\s+/g, ' ').trim() === want); return a ? 'yes' : 'missing'; }"
        If Js(probe) <> "yes" Then Return False
        Dim fire = "() => { var want = " & Lit(text) & "; var a = [...document.querySelectorAll('a')].find(x => (x.innerText || '').replace(/\s+/g, ' ').trim() === want); if (!a) return 'missing'; a.click(); return 'go'; }"
        Return FireAndWait(fire)
    End Function

    Public Sub SetField(kind As String, iden As String, value As String) Implements IMhcPage.SetField
        ' mcDay starts as ?. A script assignment does not replace it. Type the number.
        If iden = "mcDay" Then
            Try
                Dim box = _driver.OpenPage().Locator("[name=""mcDay""]").First
                box.ClickAsync(New Microsoft.Playwright.LocatorClickOptions With {.Timeout = 3000.0F}).GetAwaiter().GetResult()
                box.FillAsync(If(value, "")).GetAwaiter().GetResult()
            Catch
            End Try
            Return
        End If
        ' A search box is submitted by the Search click. Firing change here starts that post, and the click cancels it.
        If IsSearchBox(iden) Then
            SetBare(kind, iden, value)
            Return
        End If
        ' The visit date change posts the form. Log that post, then wait before mcDay is typed.
        If iden = "visitDateAsString" Then
            WriteVisitDate(kind, iden, value)
            Return
        End If
        Js("() => { var el = " & Lookup(kind, iden) & "; if (!el) return 'missing';" &
           "if (el.tagName === 'SELECT') { var exact = [...el.options].find(o => o.value === " & Lit(value) & "); var prefix = [...el.options].find(o => (o.value || '').indexOf(" & Lit(value & "_") & ") === 0); var opt = exact || prefix; if (!opt) return 'no-option'; el.value = opt.value; el.dispatchEvent(new Event('change', {bubbles:true})); return 'set'; }" &
           "el.value = " & Lit(value) & "; el.dispatchEvent(new Event('input', {bubbles:true})); el.dispatchEvent(new Event('change', {bubbles:true})); return 'set'; }")
    End Sub

    ' Same write and the same load wait as before. The notes are collected during the post and written after it.
    Private Sub WriteVisitDate(kind As String, iden As String, value As String)
        Dim page = _driver.OpenPage()
        Dim beforeDate = Read(kind, iden)
        Dim beforeUrl = StripQuery(If(page.Url, ""))
        Dim notes As New List(Of String)
        Dim noteGate As New Object()
        Dim onRequest As EventHandler(Of Microsoft.Playwright.IRequest) =
            Sub(sender, req)
                Try
                    Dim kindName = If(req.ResourceType, "")
                    If kindName <> "document" AndAlso kindName <> "xhr" AndAlso kindName <> "fetch" Then Return
                    SyncLock noteGate
                        If notes.Count < 24 Then notes.Add("req " & If(req.Method, "") & " " & kindName & " " & StripQuery(If(req.Url, "")))
                    End SyncLock
                Catch
                End Try
            End Sub
        Dim onResponse As EventHandler(Of Microsoft.Playwright.IResponse) =
            Sub(sender, resp)
                Try
                    Dim kindName = If(resp.Request.ResourceType, "")
                    If kindName <> "document" AndAlso kindName <> "xhr" AndAlso kindName <> "fetch" Then Return
                    SyncLock noteGate
                        If notes.Count < 24 Then notes.Add("resp " & resp.Status.ToString() & " " & kindName & " " & StripQuery(If(resp.Url, "")))
                    End SyncLock
                Catch
                End Try
            End Sub
        Dim onFailed As EventHandler(Of Microsoft.Playwright.IRequest) =
            Sub(sender, req)
                Try
                    SyncLock noteGate
                        If notes.Count < 24 Then notes.Add("fail " & If(req.Method, "") & " " & If(req.ResourceType, "") & " " & StripQuery(If(req.Url, "")) & " " & If(req.Failure, ""))
                    End SyncLock
                Catch
                End Try
            End Sub
        AddHandler page.Request, onRequest
        AddHandler page.Response, onResponse
        AddHandler page.RequestFailed, onFailed
        Dim sw = Diagnostics.Stopwatch.StartNew()
        Dim wrote = Js("() => { var el = " & Lookup(kind, iden) & "; if (!el) return 'missing';" &
           "el.value = " & Lit(value) & "; el.dispatchEvent(new Event('input', {bubbles:true})); el.dispatchEvent(new Event('change', {bubbles:true})); return 'set'; }")
        Settle()
        RemoveHandler page.Request, onRequest
        RemoveHandler page.Response, onResponse
        RemoveHandler page.RequestFailed, onFailed
        Dim afterUrl = ""
        Dim reset = False
        Dim afterDate = ""
        Try
            Dim nowPage = _driver.OpenPage()
            afterUrl = StripQuery(If(nowPage.Url, ""))
            afterDate = Read(kind, iden)
            Dim text = Js("() => (document.body && (document.body.innerText || '')) || ''")
            reset = text.IndexOf("ERR_CONNECTION_RESET", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                text.IndexOf("connection was reset", StringComparison.OrdinalIgnoreCase) >= 0
        Catch
        End Try
        DateLog("visit date before " & beforeDate & " write " & If(value, "") & " result " & wrote & " url " & beforeUrl)
        Dim snapshot As List(Of String)
        SyncLock noteGate
            snapshot = notes.ToList()
        End SyncLock
        For Each note In snapshot
            DateLog("visit date " & note)
        Next
        DateLog("visit date after " & sw.ElapsedMilliseconds.ToString() & "ms date " & afterDate & " reset " & reset.ToString() & " url " & afterUrl)
    End Sub

    Private Sub DateLog(message As String)
        Try
            If _driver.LogWorker > 0 Then
                Logger.LogToWorker(_driver.LogWorker, "01", 0, message)
            Else
                Logger.Log("01", 0, message)
            End If
        Catch
        End Try
    End Sub

    Private Shared Function StripQuery(url As String) As String
        If String.IsNullOrEmpty(url) Then Return ""
        Dim q = url.IndexOf("?"c)
        If q >= 0 Then Return url.Substring(0, q)
        Return url
    End Function

    Public Sub SetBare(kind As String, iden As String, value As String) Implements IMhcPage.SetBare
        Js("() => { var el = " & Lookup(kind, iden) & "; if (!el) return 'missing'; el.value = " & Lit(value) & "; return 'set'; }")
    End Sub

    Public Sub SetEvents(kind As String, iden As String, value As String) Implements IMhcPage.SetEvents
        SetField(kind, iden, value)
    End Sub

    Public Sub SetEvents(kind1 As String, iden1 As String, kind2 As String, iden2 As String, value As String) Implements IMhcPage.SetEvents
        Js("() => { var parent = " & Lookup(kind1, iden1) & "; if (!parent) return 'missing'; var el = parent.querySelector(" & Lit(Selector(kind2, iden2)) & "); if (!el) return 'missing'; el.value = " & Lit(value) & "; el.dispatchEvent(new Event('input', {bubbles:true})); el.dispatchEvent(new Event('change', {bubbles:true})); return 'set'; }")
    End Sub

    Public Function Choose(kind As String, iden As String, value As String) As Boolean Implements IMhcPage.Choose
        ' Visit type and subtype post the form. Other selects, such as the two Yes answers, do not.
        ' Waiting for a load after those answers sits for about 30 seconds each.
        Dim posts = iden = "visitType" OrElse iden = "subType"
        If Not SelectAndSettle(kind, iden, value, posts) Then Return False
        ' The new page is already the csrf screen. Do not spend the procedure-table wait on it.
        If posts AndAlso CsrfText() Then Return False
        If iden = "visitType" Then
            Return Wait("() => { var s = document.getElementsByName('visitType')[0]; var ok = document.getElementsByName('OkAction')[0]; return (s && s.value === '0' && ok) ? 'yes' : 'no'; }", 12)
        End If
        If iden = "subType" AndAlso value = "2" Then
            Return Wait("() => document.getElementById('procedureTable') ? 'yes' : 'no'", 12)
        End If
        If iden = "subType" AndAlso value = "1" Then
            Return Wait("() => { var s = document.getElementsByName('subType')[0]; return (s && s.value === '1') ? 'yes' : 'no'; }", 12)
        End If
        Return True
    End Function

    Private Function SelectAndSettle(kind As String, iden As String, value As String, posts As Boolean) As Boolean
        If posts Then Return PostSelect(kind, iden, value)
        Dim page = _driver.OpenPage()
        Dim locator = page.Locator(SelectSelector(kind, iden))
        Dim picked As New Microsoft.Playwright.SelectOptionValue With {.Value = value}
        Try
            Dim quick As New Microsoft.Playwright.LocatorSelectOptionOptions With {
                .NoWaitAfter = True,
                .Timeout = 3000.0F
            }
            locator.SelectOptionAsync(picked, quick).GetAwaiter().GetResult()
        Catch
            Return False
        End Try
        Return True
    End Function

    Private Function PostSelect(kind As String, iden As String, value As String) As Boolean
        Dim ready = Js("() => { var el = " & Lookup(kind, iden) & "; if (!el || !el.options) return 'missing'; return [...el.options].some(o => o.value === " & Lit(value) & ") ? 'yes' : 'no-option'; }")
        If ready <> "yes" Then Return False
        Dim fire = "() => { var el = " & Lookup(kind, iden) & "; if (!el) return 'missing'; el.value = " & Lit(value) & "; el.dispatchEvent(new Event('change', {bubbles:true})); return 'set'; }"
        Return RunPosted(fire)
    End Function

    Private Function CsrfText() As Boolean
        Dim msg = TextOf("class", "LastMsg")
        Return msg IsNot Nothing AndAlso msg.IndexOf("csrf detected", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ' el.click() once. If that starts a navigation, wait for the new document. If it does not, move on.
    ' A follow-up command during the POST is what makes Chrome drop the body and the portal report csrf.
    Private Function FireAndWait(script As String) As Boolean
        Dim page = _driver.OpenPage()
        Dim started As Integer = 0
        Dim onRequest As EventHandler(Of Microsoft.Playwright.IRequest) =
            Sub(sender, req)
                Try
                    If req.IsNavigationRequest Then Threading.Interlocked.Exchange(started, 1)
                Catch
                End Try
            End Sub
        AddHandler page.Request, onRequest
        Dim navOpts As New Microsoft.Playwright.PageWaitForNavigationOptions With {
            .WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
            .Timeout = 15000.0F
        }
        Dim navTask = page.WaitForNavigationAsync(navOpts)
        Try
            page.EvaluateAsync(script).GetAwaiter().GetResult()
        Catch
        End Try
        Dim sw = Diagnostics.Stopwatch.StartNew()
        While sw.ElapsedMilliseconds < 800 AndAlso started = 0 AndAlso Not navTask.IsCompleted
            Threading.Thread.Sleep(25)
        End While
        Dim navigating = started = 1 OrElse navTask.IsCompleted
        RemoveHandler page.Request, onRequest
        If Not navigating Then
            navTask.ContinueWith(Sub(t)
                                     Try
                                         t.GetAwaiter().GetResult()
                                     Catch
                                     End Try
                                 End Sub)
            Return True
        End If
        Try
            navTask.GetAwaiter().GetResult()
        Catch ex As Exception
            Dim msg = If(ex.Message, "")
            If msg.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0 Then Return False
            Settle()
        End Try
        Return True
    End Function

    Private Function RunPosted(fire As String) As Boolean
        Dim page = _driver.OpenPage()
        Try
            Dim nav As New Microsoft.Playwright.PageRunAndWaitForNavigationOptions With {
                .WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                .Timeout = 15000.0F
            }
            page.RunAndWaitForNavigationAsync(
                Async Function()
                    Try
                        Await page.EvaluateAsync(fire)
                    Catch
                        ' The submit unloads the page. That navigation is what we are waiting for.
                    End Try
                End Function, nav).GetAwaiter().GetResult()
        Catch ex As Exception
            Dim msg = If(ex.Message, "")
            If msg.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0 Then Return False
            Settle()
        End Try
        Return True
    End Function

    Private Shared Function IsSearchBox(iden As String) As Boolean
        Select Case iden
            Case "keyValue", "patientNricKeyValue", "patientNameKeyValue", "aiaPatientMemIdKeyValue", "nricSearchValue"
                Return True
        End Select
        Return False
    End Function

    Private Sub Settle()
        Try
            _driver.OpenPage().WaitForLoadStateAsync(Microsoft.Playwright.LoadState.DOMContentLoaded).GetAwaiter().GetResult()
        Catch
        End Try
    End Sub

    Private Shared Function ClickSelector(kind As String, iden As String) As String
        Dim safe = If(iden, "").Replace("\", "\\").Replace("""", "\""")
        Select Case kind
            Case "id" : Return "[id=""" & safe & """]"
            Case "xpath" : Return "xpath=" & iden
            Case "class" : Return "[class~=""" & safe & """]"
            Case "link" : Return "a:text-is(""" & safe & """)"
            Case Else : Return "[name=""" & safe & """]"
        End Select
    End Function

    Private Shared Function SelectSelector(kind As String, iden As String) As String
        Dim safe = If(iden, "").Replace("\", "\\").Replace("""", "\""")
        Select Case kind
            Case "id" : Return "select[id=""" & safe & """]"
            Case "xpath" : Return "xpath=" & iden
            Case Else : Return "select[name=""" & safe & """]"
        End Select
    End Function

    Public Function Has(kind As String, iden As String, Optional waitSeconds As Integer = 0) As Boolean Implements IMhcPage.Has
        Dim probe = "() => " & Lookup(kind, iden) & " ? 'yes' : 'no'"
        If waitSeconds <= 0 Then Return Js(probe) = "yes"
        Return Wait(probe, waitSeconds)
    End Function

    Public Function Read(kind As String, iden As String) As String Implements IMhcPage.Read
        Dim text = Js("() => { var el = " & Lookup(kind, iden) & "; return el ? (el.value == null ? '' : String(el.value)) : ''; }")
        If text.StartsWith("ERR ") Then Return ""
        Return text
    End Function

    Public Function Read(kind1 As String, iden1 As String, kind2 As String, iden2 As String) As String Implements IMhcPage.Read
        Dim text = Js("() => { var parent = " & Lookup(kind1, iden1) & "; if (!parent) return ''; var el = parent.querySelector(" & Lit(Selector(kind2, iden2)) & "); return el ? String(el.value || '') : ''; }")
        If text.StartsWith("ERR ") Then Return ""
        Return text
    End Function

    Public Function TextOf(kind As String, iden As String) As String Implements IMhcPage.TextOf
        Dim text = Js("() => { var el = " & Lookup(kind, iden) & "; return el ? (el.innerText || el.textContent || '') : ''; }")
        If text.StartsWith("ERR ") Then Return ""
        Return text
    End Function

    Public Function PageSource() As String Implements IMhcPage.PageSource
        Try
            Return If(_driver.OpenPage().ContentAsync().GetAwaiter().GetResult(), "")
        Catch
            Return ""
        End Try
    End Function

    Public Function Url() As String Implements IMhcPage.Url
        Try
            Return If(_driver.OpenPage().Url, "")
        Catch
            Return ""
        End Try
    End Function

    Public Function AcceptDialog() As String Implements IMhcPage.AcceptDialog
        Return _driver.TakeDialogs()
    End Function

    ' Used when Submit is missing. Pages and a queued dialog are not visible to the claim page script.
    Public Function SubmitGapExtra() As String
        Dim dialog = ""
        Try
            dialog = _driver.PeekAlert()
        Catch
            dialog = ""
        End Try
        If dialog Is Nothing Then dialog = ""
        dialog = dialog.Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        If dialog.Length > 80 Then dialog = dialog.Substring(0, 80)
        Return "pages " & _driver.OpenPageList() & " dialog [" & dialog & "]"
    End Function

    Public Function Run(script As String, ParamArray args() As Object) As Object Implements IMhcPage.Run
        Return _driver.RunScript(script, args, False)
    End Function

    Public Function RunAsync(script As String, ParamArray args() As Object) As Object Implements IMhcPage.RunAsync
        Return _driver.RunScript(script, args, True)
    End Function

    Public Function Find(kind As String, iden As String) As Object Implements IMhcPage.Find
        Return _driver.FindQuiet(ByOf(kind, iden), 0)
    End Function

    Private Shared Function ByOf(kind As String, iden As String) As OpenQA.Selenium.By
        Select Case kind
            Case "id" : Return OpenQA.Selenium.By.Id(iden)
            Case "xpath" : Return OpenQA.Selenium.By.XPath(iden)
            Case "class" : Return OpenQA.Selenium.By.ClassName(iden)
            Case "link" : Return OpenQA.Selenium.By.LinkText(iden)
            Case Else : Return OpenQA.Selenium.By.Name(iden)
        End Select
    End Function

    Public Function Rows(headerClass As String, headerContains As String) As List(Of String()) Implements IMhcPage.Rows
        Dim raw = Js("() => {" &
            "var cells = [...document.querySelectorAll('td')].filter(td => (td.className || '').indexOf(" & Lit(headerClass) & ") >= 0 && (td.innerText || '').indexOf(" & Lit(headerContains) & ") >= 0);" &
            "var table = cells[0] && cells[0].closest('table'); if (!table) return '';" &
            "return [...table.querySelectorAll(':scope > tbody > tr')].map(r => [...r.querySelectorAll(':scope > td')].map(c => (c.innerText || '').trim().replace(/\|/g, '/')).join('|')).join('\n'); }")
        Dim list As New List(Of String())
        If String.IsNullOrWhiteSpace(raw) OrElse raw.StartsWith("ERR ") Then Return list
        For Each line In raw.Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
            list.Add(line.Split("|"c))
        Next
        Return list
    End Function

    Public Function ClickRow(headerClass As String, headerContains As String, dataIndex As Integer, cellIndex As Integer) As Boolean Implements IMhcPage.ClickRow
        Dim anchor = "var cell = row.querySelectorAll(':scope > td')[" & cellIndex.ToString() & "]; if (!cell) return 'no-cell'; var a = cell.querySelector('a');"
        Return ClickRowAnchor(headerClass, headerContains, dataIndex, anchor)
    End Function

    Public Function ClickRowHref(headerClass As String, headerContains As String, dataIndex As Integer, hrefPart As String) As Boolean Implements IMhcPage.ClickRowHref
        Dim anchor = "var want = " & Lit(hrefPart) & "; var a = [...row.querySelectorAll('a')].find(x => (x.getAttribute('href') || '').indexOf(want) >= 0) || row.querySelector('a');"
        Return ClickRowAnchor(headerClass, headerContains, dataIndex, anchor)
    End Function

    Private Function ClickRowAnchor(headerClass As String, headerContains As String, dataIndex As Integer, anchor As String) As Boolean
        ' Click the link itself. Assigning location.href sends a GET and drops the form body.
        Dim probe = RowScript(headerClass, headerContains, dataIndex, anchor, False)
        If Js(probe) <> "yes" Then Return False
        Return RunPosted(RowScript(headerClass, headerContains, dataIndex, anchor, True))
    End Function

    Private Function RowScript(headerClass As String, headerContains As String, dataIndex As Integer, anchor As String, click As Boolean) As String
        Dim action = If(click, "a.click(); return 'go';", "return 'yes';")
        Return "() => {" &
            "var cells = [...document.querySelectorAll('td')].filter(td => (td.className || '').indexOf(" & Lit(headerClass) & ") >= 0 && (td.innerText || '').indexOf(" & Lit(headerContains) & ") >= 0);" &
            "var table = cells[0] && cells[0].closest('table'); if (!table) return 'no-table';" &
            "var rows = [...table.querySelectorAll(':scope > tbody > tr')].slice(1);" &
            "var row = rows[" & dataIndex.ToString() & "]; if (!row) return 'no-row';" &
            anchor & " if (!a) return 'no-link'; " & action & " }"
    End Function

    Public Sub SetDatePart(prefix As String, part As String, value As String) Implements IMhcPage.SetDatePart
        SetBare("name", prefix & part, value)
    End Sub

    Private _searchPageId As String = ""
    Private _claimPageId As String = ""

    Public Function OpenSearchTab(xpath As String) As Boolean Implements IMhcPage.OpenSearchTab
        Dim claim = _driver.OpenPage()
        _claimPageId = _driver.CurrentHandle()
        Dim popup As Microsoft.Playwright.IPage = Nothing
        Try
            popup = claim.RunAndWaitForPopupAsync(
                Async Function()
                    Await claim.EvaluateAsync(
                        "xpath => {" &
                        "var el = document.evaluate(xpath, document, null, XPathResult.FIRST_ORDERED_NODE_TYPE, null).singleNodeValue;" &
                        "if (!el) return;" &
                        "var m = (el.getAttribute('onclick') || '').match(/doSelectMaster(Drug|Procedure)\((\d+)\)/);" &
                        "if (!m) { el.click(); return; }" &
                        "var n = Number(m[2]);" &
                        "if (m[1] === 'Drug') doSelectMasterDrug(n); else doSelectMasterProcedure(n);" &
                        "}", xpath)
                End Function,
                New Microsoft.Playwright.PageRunAndWaitForPopupOptions With {.Timeout = 8000.0F}).GetAwaiter().GetResult()
        Catch
            popup = Nothing
        End Try
        If popup Is Nothing Then Return False
        Try
            popup.WaitForLoadStateAsync(Microsoft.Playwright.LoadState.DOMContentLoaded).GetAwaiter().GetResult()
        Catch
        End Try
        _searchPageId = _driver.FocusPage(popup)
        Return _searchPageId <> ""
    End Function

    Public Sub CloseSearchTab() Implements IMhcPage.CloseSearchTab
        If _searchPageId = "" AndAlso _claimPageId = "" Then Return
        _driver.ClosePage(_searchPageId, _claimPageId)
        _searchPageId = ""
    End Sub

    Private Function Lookup(kind As String, iden As String) As String
        Select Case kind
            Case "id" : Return "document.getElementById(" & Lit(iden) & ")"
            Case "xpath" : Return "document.evaluate(" & Lit(iden) & ", document, null, XPathResult.FIRST_ORDERED_NODE_TYPE, null).singleNodeValue"
            Case "class" : Return "document.getElementsByClassName(" & Lit(iden) & ")[0]"
            Case Else : Return "document.getElementsByName(" & Lit(iden) & ")[0]"
        End Select
    End Function

    Private Shared Function Selector(kind As String, iden As String) As String
        Select Case kind
            Case "id" : Return "#" & iden
            Case "class" : Return "." & iden
            Case Else : Return "[name='" & iden.Replace("'", "\'") & "']"
        End Select
    End Function

    Private Function Js(code As String) As String
        Try
            Dim raw = _driver.OpenPage().EvaluateAsync(Of String)(code).GetAwaiter().GetResult()
            Return If(raw, "")
        Catch ex As Exception
            Return "ERR " & ex.Message
        End Try
    End Function

    Private Function Wait(code As String, seconds As Integer) As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(seconds)
        Do
            If Js(code) = "yes" Then Return True
            If DateTime.UtcNow >= deadline Then Return False
            Threading.Thread.Sleep(300)
        Loop
    End Function

    Private Shared Function Lit(value As String) As String
        Return "'" & If(value, "").Replace("\", "\\").Replace("'", "\'").Replace(vbCr, "").Replace(vbLf, "") & "'"
    End Function
End Class
