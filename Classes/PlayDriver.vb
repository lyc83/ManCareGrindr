Imports System.Collections.Concurrent
Imports System.Collections.ObjectModel
Imports Newtonsoft.Json.Linq
Imports Microsoft.Playwright
Imports OpenQA.Selenium

' Headed Chrome for the MHC ClaimPW trial. MHC Claim keeps its Selenium driver.
' MHCClaimHandler still owns the claim rules. This driver only carries those calls.
Public Class PlayDriver
    Implements IWebDriver
    Implements IJavaScriptExecutor

    Private Shared _playwright As IPlaywright
    Private Shared _users As Integer
    Private Shared ReadOnly _sharedGate As New Object()

    Private ReadOnly _gate As New Object()
    Private ReadOnly _alerts As New ConcurrentQueue(Of String)
    Private ReadOnly _pages As New Dictionary(Of String, IPage)
    Private ReadOnly _order As New List(Of String)
    Private _browser As IBrowser
    Private _context As IBrowserContext
    Private _current As String = ""
    Private _implicit As TimeSpan = TimeSpan.Zero
    Private _scriptTimeout As TimeSpan = TimeSpan.FromSeconds(30)
    Private _pageLoad As TimeSpan = TimeSpan.FromSeconds(240)
    Private _left As Integer
    Private _top As Integer
    Private _width As Integer
    Private _height As Integer
    Private _quit As Boolean
    ' 1-based worker for dialog lines. Dialogs arrive on a Playwright thread, not the worker thread.
    Friend LogWorker As Integer
    Private _label As IPage

    Private _options As PlayOptions
    Private _navigation As PlayNavigation
    Private _locatorSwitch As PlayTarget

    Public Const DebugPortBase As Integer = 9222

    Public Shared Function DebugPort(workerIndex As Integer) As Integer
        Return DebugPortBase + Math.Max(0, workerIndex)
    End Function

    Public Shared Function Launch(x As Integer, y As Integer, width As Integer, height As Integer, workerIndex As Integer) As PlayDriver
        Dim driver As New PlayDriver()
        driver.Open(x, y, width, height, DebugPort(workerIndex))
        driver.ShowWorkerLabel("W" & (workerIndex + 1).ToString())
        Return driver
    End Function

    Private Sub Open(x As Integer, y As Integer, width As Integer, height As Integer, debugPort As Integer)
        _left = x
        _top = y
        _width = Math.Max(400, width)
        _height = Math.Max(300, height)
        Dim pw = SharedPlaywright()
        Dim opts As New BrowserTypeLaunchOptions With {
            .Headless = False,
            .Channel = "chrome",
            .Args = New String() {
                "--disable-popup-blocking",
                "--disable-notifications",
                "--disable-images",
                "--blink-settings=imagesEnabled=false",
                "--remote-debugging-port=" & debugPort.ToString(),
                "--window-position=" & x.ToString() & "," & y.ToString(),
                "--window-size=" & _width.ToString() & "," & _height.ToString()
            }
        }
        _browser = pw.Chromium.LaunchAsync(opts).GetAwaiter().GetResult()
        _context = _browser.NewContextAsync(New BrowserNewContextOptions With {
            .ViewportSize = ViewportSize.NoViewport
        }).GetAwaiter().GetResult()
        _context.RouteAsync("**/*",
            Function(route)
                If String.Equals(route.Request.ResourceType, "image", StringComparison.OrdinalIgnoreCase) Then
                    Return route.AbortAsync()
                End If
                Return route.ContinueAsync()
            End Function).GetAwaiter().GetResult()
        AddHandler _context.Page, AddressOf OnContextPage
        Dim page = _context.NewPageAsync().GetAwaiter().GetResult()
        Adopt(page)
        _options = New PlayOptions(Me)
        _navigation = New PlayNavigation(Me)
        _locatorSwitch = New PlayTarget(Me)
        Move(_left, _top, _width, _height)
    End Sub

    ' Blank tab whose title is the worker label. Claim work stays on the portal page.
    Friend Sub ShowWorkerLabel(text As String)
        Dim labelText = If(text, "").Trim()
        If labelText = "" Then Return
        Try
            If _label Is Nothing OrElse _label.IsClosed Then
                Dim claim = OpenPage()
                _label = _context.NewPageAsync().GetAwaiter().GetResult()
                Adopt(_label)
                Try
                    claim.BringToFrontAsync().GetAwaiter().GetResult()
                Catch
                End Try
            End If
            _label.EvaluateAsync("title => { document.title = title; }", labelText).GetAwaiter().GetResult()
        Catch
        End Try
    End Sub

    Friend Function OpenPageList() As String
        SyncLock _gate
            Dim parts As New List(Of String)
            For Each id In _order
                If Not _pages.ContainsKey(id) Then Continue For
                Dim candidate = _pages(id)
                If candidate Is Nothing OrElse candidate.IsClosed Then Continue For
                Dim address = If(candidate.Url, "")
                Dim q = address.IndexOf("?"c)
                If q >= 0 Then address = address.Substring(0, q)
                parts.Add(If(id = _current, "*", "") & address)
            Next
            Return parts.Count.ToString() & " [" & String.Join(" | ", parts) & "]"
        End SyncLock
    End Function

    Friend Function OpenPage() As IPage
        SyncLock _gate
            Dim open As IPage = Nothing
            If _current <> "" AndAlso _pages.ContainsKey(_current) Then open = _pages(_current)
            If open IsNot Nothing AndAlso Not open.IsClosed Then Return open
            For Each id In _order
                If Not _pages.ContainsKey(id) Then Continue For
                Dim candidate = _pages(id)
                If candidate Is Nothing OrElse candidate.IsClosed Then Continue For
                If _label IsNot Nothing AndAlso candidate Is _label Then Continue For
                _current = id
                Return candidate
            Next
        End SyncLock
        Throw New WebDriverException("Playwright page is closed")
    End Function

    Friend Sub GotoUrl(url As String)
        Dim timeout = CDbl(Math.Max(1000, _pageLoad.TotalMilliseconds))
        OpenPage.GotoAsync(url, New PageGotoOptions With {.WaitUntil = WaitUntilState.DOMContentLoaded, .Timeout = timeout}).GetAwaiter().GetResult()
        PassCertificate()
        AdoptStrays()
    End Sub

    Friend Sub Reload()
        OpenPage.ReloadAsync(New PageReloadOptions With {.WaitUntil = WaitUntilState.DOMContentLoaded}).GetAwaiter().GetResult()
        AdoptStrays()
    End Sub

    Friend Sub Move(x As Integer, y As Integer, width As Integer, height As Integer)
        _left = x
        _top = y
        _width = Math.Max(400, width)
        _height = Math.Max(300, height)
        Try
            Dim page = OpenPage()
            Dim cdp = page.Context.NewCDPSessionAsync(page).GetAwaiter().GetResult()
            Try
                Dim info = cdp.SendAsync("Browser.getWindowForTarget").GetAwaiter().GetResult()
                Dim windowId = info.Value.GetProperty("windowId").GetInt32()
                Dim bounds As New Dictionary(Of String, Object)
                bounds("left") = x
                bounds("top") = y
                bounds("width") = _width
                bounds("height") = _height
                bounds("windowState") = "normal"
                Dim request As New Dictionary(Of String, Object)
                request("windowId") = windowId
                request("bounds") = bounds
                cdp.SendAsync("Browser.setWindowBounds", request).GetAwaiter().GetResult()
            Finally
                cdp.DetachAsync().GetAwaiter().GetResult()
            End Try
        Catch
        End Try
    End Sub

    Friend Function RunScript(script As String, args As Object(), asyncScript As Boolean) As Object
        Dim page = OpenPage()
        Dim previous = CDbl(Math.Max(1000, _scriptTimeout.TotalMilliseconds))
        page.SetDefaultTimeout(previous)
        Dim payload = New List(Of Object) From {If(script, "")}
        If args IsNot Nothing Then
            For Each arg In args
                Dim el = TryCast(arg, PlayElement)
                If el IsNot Nothing Then
                    payload.Add(el.Handle())
                Else
                    payload.Add(arg)
                End If
            Next
        End If
        Dim source = If(asyncScript, AsyncSource, SyncSource)
        Try
            Dim packed = page.EvaluateAsync(Of String)(source, payload.ToArray()).GetAwaiter().GetResult()
            Return Unpack(packed)
        Catch ex As Exception
            Throw New WebDriverException(ex.Message, ex)
        End Try
    End Function

    Friend Sub ClearCookies()
        _context.ClearCookiesAsync().GetAwaiter().GetResult()
    End Sub

    Friend Function TakeDialogs() As String
        Dim parts As New List(Of String)
        Dim message As String = Nothing
        While _alerts.TryDequeue(message)
            If Not String.IsNullOrWhiteSpace(message) Then parts.Add(message.Trim())
        End While
        Return String.Join(" ", parts)
    End Function

    Friend Function DequeueAlert() As String
        Dim message As String = Nothing
        If Not _alerts.TryDequeue(message) Then Throw New NoAlertPresentException("no alert")
        Return If(message, "")
    End Function

    Friend Function PeekAlert() As String
        Dim message As String = Nothing
        If Not _alerts.TryPeek(message) Then Throw New NoAlertPresentException("no alert")
        Return If(message, "")
    End Function

    Friend Function CurrentHandle() As String
        SyncLock _gate
            Return _current
        End SyncLock
    End Function

    Friend Function FocusPage(page As IPage) As String
        If page Is Nothing Then Return ""
        Adopt(page)
        SyncLock _gate
            For Each pair In _pages
                If pair.Value Is page Then
                    _current = pair.Key
                    Return pair.Key
                End If
            Next
        End SyncLock
        Return ""
    End Function

    Friend Sub ClosePage(pageId As String, returnTo As String)
        Dim page As IPage = Nothing
        SyncLock _gate
            If pageId <> "" AndAlso _pages.ContainsKey(pageId) Then page = _pages(pageId)
        End SyncLock
        If page IsNot Nothing AndAlso Not page.IsClosed Then
            Try
                page.CloseAsync().GetAwaiter().GetResult()
            Catch
            End Try
        End If
        SyncLock _gate
            If pageId <> "" AndAlso _pages.ContainsKey(pageId) Then
                _pages.Remove(pageId)
                _order.Remove(pageId)
            End If
            If returnTo <> "" AndAlso _pages.ContainsKey(returnTo) Then
                Dim back = _pages(returnTo)
                If back IsNot Nothing AndAlso Not back.IsClosed Then
                    _current = returnTo
                    Return
                End If
            End If
            _current = ""
            For Each id In _order
                If Not _pages.ContainsKey(id) Then Continue For
                Dim candidate = _pages(id)
                If candidate Is Nothing OrElse candidate.IsClosed Then Continue For
                _current = id
                Exit For
            Next
        End SyncLock
    End Sub

    Friend Sub SwitchToHandle(handle As String)
        SyncLock _gate
            If Not _pages.ContainsKey(handle) Then Throw New NoSuchWindowException(handle)
            _current = handle
        End SyncLock
    End Sub

    Friend Function HandlesNow() As ReadOnlyCollection(Of String)
        AdoptStrays()
        Dim ids As New List(Of String)
        SyncLock _gate
            For Each id In _order.ToList()
                If Not _pages.ContainsKey(id) Then Continue For
                Dim page = _pages(id)
                If page Is Nothing OrElse page.IsClosed Then
                    _pages.Remove(id)
                    Continue For
                End If
                ids.Add(id)
            Next
            _order.Clear()
            _order.AddRange(ids)
            If _current = "" OrElse Not ids.Contains(_current) Then
                _current = If(ids.Count = 0, "", ids(0))
            End If
        End SyncLock
        Return New ReadOnlyCollection(Of String)(ids)
    End Function

    Friend Function Find(scope As ILocator, by As By) As IWebElement
        Dim found = Seek(scope, by)
        If found Is Nothing Then Throw New NoSuchElementException(by.ToString())
        Return found
    End Function

    ' Claim lookups use this. A missing control comes back as Nothing.
    Friend Function FindQuiet(by As By, waitSeconds As Integer) As IWebElement
        Return FindQuiet(Nothing, by, waitSeconds)
    End Function

    Friend Function FindQuiet(scope As ILocator, by As By, waitSeconds As Integer) As IWebElement
        Dim deadline = DateTime.UtcNow.AddSeconds(Math.Max(0, waitSeconds))
        Do
            Dim found As IWebElement = Nothing
            Try
                found = Seek(scope, by)
            Catch
                found = Nothing
            End Try
            If found IsNot Nothing Then
                If waitSeconds <= 0 Then Return found
                Dim visible As Boolean = False
                Try
                    visible = found.Displayed
                Catch
                End Try
                If visible Then Return found
            End If
            If waitSeconds <= 0 OrElse DateTime.UtcNow >= deadline Then Return Nothing
            Threading.Thread.Sleep(200)
        Loop
    End Function

    Friend Function FindAll(scope As ILocator, by As By) As ReadOnlyCollection(Of IWebElement)
        Dim locator = LocatorFor(scope, by)
        Dim list As New List(Of IWebElement)
        If locator Is Nothing Then Return New ReadOnlyCollection(Of IWebElement)(list)
        Dim count = locator.CountAsync().GetAwaiter().GetResult()
        For i = 0 To count - 1
            list.Add(New PlayElement(Me, locator.Nth(i)))
        Next
        Return New ReadOnlyCollection(Of IWebElement)(list)
    End Function

    Friend Function PageLocator(selector As String) As ILocator
        Return OpenPage.Locator(selector)
    End Function

    Private Function Seek(scope As ILocator, by As By) As IWebElement
        Dim deadline = DateTime.UtcNow.Add(_implicit)
        Do
            Dim locator = LocatorFor(scope, by)
            If locator IsNot Nothing AndAlso locator.CountAsync().GetAwaiter().GetResult() > 0 Then
                Return New PlayElement(Me, locator.First)
            End If
            If _implicit <= TimeSpan.Zero OrElse DateTime.UtcNow >= deadline Then Exit Do
            Threading.Thread.Sleep(100)
        Loop
        Return Nothing
    End Function

    Private Function LocatorFor(scope As ILocator, by As By) As ILocator
        If by Is Nothing Then Return Nothing
        Dim how = by.Mechanism
        Dim what = If(by.Criteria, "")
        Dim root = scope
        If root Is Nothing Then root = OpenPage.Locator("xpath=/html")
        Select Case how
            Case "xpath"
                If what.StartsWith(".") Then Return root.Locator("xpath=" & what)
                Return OpenPage.Locator("xpath=" & what)
            Case "id"
                Return root.Locator("xpath=.//*[@id=" & XPathLiteral(what) & "]")
            Case "name"
                Return root.Locator("xpath=.//*[@name=" & XPathLiteral(what) & "]")
            Case "class name"
                Return root.Locator("xpath=.//*[contains(concat(' ', normalize-space(@class), ' '), " & XPathLiteral(" " & what & " ") & ")]")
            Case "tag name"
                Return root.Locator("xpath=.//" & what)
            Case "link text"
                Return root.Locator("xpath=.//a[normalize-space()=" & XPathLiteral(what) & "]")
            Case "partial link text"
                Return root.Locator("xpath=.//a[contains(normalize-space()," & XPathLiteral(what) & ")]")
            Case "css selector"
                Return root.Locator(what)
            Case Else
                Return Nothing
        End Select
    End Function

    Private Shared Function XPathLiteral(value As String) As String
        Dim text = If(value, "")
        If Not text.Contains("'") Then Return "'" & text & "'"
        If Not text.Contains("""") Then Return """" & text & """"
        Dim parts = text.Split("'"c)
        Dim bits As New List(Of String)
        For i = 0 To parts.Length - 1
            If parts(i) <> "" Then bits.Add("'" & parts(i) & "'")
            If i < parts.Length - 1 Then bits.Add("""'""")
        Next
        Return "concat(" & String.Join(", ", bits) & ")"
    End Function

    Private Sub OnContextPage(sender As Object, page As IPage)
        Adopt(page)
    End Sub

    Private Sub Adopt(page As IPage)
        If page Is Nothing Then Return
        SyncLock _gate
            For Each known In _pages.Values
                If known Is page Then Return
            Next
            Dim id = "p" & Guid.NewGuid().ToString("N")
            _pages(id) = page
            _order.Add(id)
            If _current = "" Then _current = id
        End SyncLock
        page.SetDefaultTimeout(15000)
        page.SetDefaultNavigationTimeout(CSng(Math.Max(1000, _pageLoad.TotalMilliseconds)))
        AddHandler page.Dialog, AddressOf OnDialog
    End Sub

    Private Sub AdoptStrays()
        If _context Is Nothing Then Return
        Try
            For Each page In _context.Pages
                Adopt(page)
            Next
        Catch
        End Try
    End Sub

    Private Sub OnDialog(sender As Object, dialog As IDialog)
        Dim message = ""
        Try
            message = If(dialog.Message, "")
        Catch
        End Try
        _alerts.Enqueue(message)
        Try
            Dim alert = "alert " & message.Replace(vbCr, " ").Replace(vbLf, " ")
            If LogWorker > 0 Then
                Logger.LogToWorker(LogWorker, "01A", 0, alert)
            Else
                Logger.Log("01A", 0, alert)
            End If
        Catch
        End Try
        Try
            dialog.AcceptAsync()
        Catch
        End Try
    End Sub

    Private Sub PassCertificate()
        Try
            Dim details = OpenPage.Locator("#details-button")
            If details.CountAsync().GetAwaiter().GetResult() = 0 Then Return
            If Not details.IsVisibleAsync().GetAwaiter().GetResult() Then Return
            details.ClickAsync().GetAwaiter().GetResult()
            Dim proceed = OpenPage.Locator("#proceed-link")
            If proceed.IsVisibleAsync().GetAwaiter().GetResult() Then proceed.ClickAsync().GetAwaiter().GetResult()
        Catch
        End Try
    End Sub

    Private Shared Function Unpack(packed As String) As Object
        If String.IsNullOrWhiteSpace(packed) Then Return Nothing
        Dim o = JObject.Parse(packed)
        If o.Value(Of Boolean?)("ok") <> True Then
            Throw New WebDriverException(If(o.Value(Of String)("err"), "script failed"))
        End If
        If o.Value(Of Boolean?)("u") = True Then Return Nothing
        Dim v = o("v")
        If v Is Nothing OrElse v.Type = JTokenType.Null Then Return Nothing
        If v.Type = JTokenType.Boolean Then Return v.Value(Of Boolean)()
        If v.Type = JTokenType.String Then Return v.Value(Of String)()
        If v.Type = JTokenType.Integer Then Return v.Value(Of Long)()
        If v.Type = JTokenType.Float Then Return v.Value(Of Double)()
        Return v.ToString()
    End Function

    Private Shared Function SharedPlaywright() As IPlaywright
        SyncLock _sharedGate
            If _playwright Is Nothing Then _playwright = Microsoft.Playwright.Playwright.CreateAsync().GetAwaiter().GetResult()
            _users += 1
            Return _playwright
        End SyncLock
    End Function

    Private Shared Sub ReleaseShared()
        SyncLock _sharedGate
            _users = Math.Max(0, _users - 1)
            If _users > 0 OrElse _playwright Is Nothing Then Return
            Try
                _playwright.Dispose()
            Catch
            End Try
            _playwright = Nothing
        End SyncLock
    End Sub

    Private Const SyncSource As String =
        "payload => {" &
        "const script = payload[0];" &
        "const seleniumArguments = payload.slice(1);" &
        "const runner = new Function('seleniumArguments', 'return (function(){\n' + script + '\n}).apply(null, seleniumArguments);');" &
        "let result; try { result = runner(seleniumArguments); } catch (e) { return JSON.stringify({ok:false, err:String(e)}); }" &
        "const pack = function(v) { if (typeof v === 'undefined') return JSON.stringify({ok:true, u:true}); try { return JSON.stringify({ok:true, v:v}); } catch (e) { return JSON.stringify({ok:true, u:true}); } };" &
        "if (result && typeof result.then === 'function') return result.then(pack, function(e){ return JSON.stringify({ok:false, err:String(e)}); });" &
        "return pack(result);" &
        "}"

    Private Const AsyncSource As String =
        "payload => {" &
        "const script = payload[0];" &
        "const seleniumArguments = payload.slice(1);" &
        "const source = 'return new Promise(function(resolve, reject) { try { (function(){\n' + script + '\n}).apply(null, seleniumArguments.concat([function(v){ resolve(v); }])); } catch (e) { reject(String(e)); } });';" &
        "const runner = new Function('seleniumArguments', source);" &
        "const pack = function(v) { if (typeof v === 'undefined') return JSON.stringify({ok:true, u:true}); try { return JSON.stringify({ok:true, v:v}); } catch (e) { return JSON.stringify({ok:true, u:true}); } };" &
        "try { return Promise.resolve(runner(seleniumArguments)).then(pack, function(e){ return JSON.stringify({ok:false, err:String(e)}); }); }" &
        "catch (e) { return JSON.stringify({ok:false, err:String(e)}); }" &
        "}"

    Public Property Url As String Implements IWebDriver.Url
        Get
            Return If(OpenPage.Url, "")
        End Get
        Set(value As String)
            GotoUrl(value)
        End Set
    End Property

    Public ReadOnly Property Title As String Implements IWebDriver.Title
        Get
            Return If(OpenPage.TitleAsync().GetAwaiter().GetResult(), "")
        End Get
    End Property

    Public ReadOnly Property PageSource As String Implements IWebDriver.PageSource
        Get
            Return If(OpenPage.ContentAsync().GetAwaiter().GetResult(), "")
        End Get
    End Property

    Public ReadOnly Property CurrentWindowHandle As String Implements IWebDriver.CurrentWindowHandle
        Get
            HandlesNow()
            SyncLock _gate
                Return _current
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property WindowHandles As ReadOnlyCollection(Of String) Implements IWebDriver.WindowHandles
        Get
            Return HandlesNow()
        End Get
    End Property

    Public Sub Close() Implements IWebDriver.Close
        Dim page = OpenPage()
        page.CloseAsync().GetAwaiter().GetResult()
    End Sub

    Public Sub Quit() Implements IWebDriver.Quit
        If _quit Then Return
        _quit = True
        Try
            If _browser IsNot Nothing Then _browser.CloseAsync().GetAwaiter().GetResult()
        Catch
        End Try
        _browser = Nothing
        _context = Nothing
        SyncLock _gate
            _pages.Clear()
            _order.Clear()
            _current = ""
        End SyncLock
        ReleaseShared()
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        Quit()
    End Sub

    Public Function Manage() As IOptions Implements IWebDriver.Manage
        Return _options
    End Function

    Public Function Navigate() As INavigation Implements IWebDriver.Navigate
        Return _navigation
    End Function

    Public Function SwitchTo() As ITargetLocator Implements IWebDriver.SwitchTo
        Return _locatorSwitch
    End Function

    Public Function FindElement(by As By) As IWebElement Implements ISearchContext.FindElement
        Return Find(Nothing, by)
    End Function

    Public Function FindElements(by As By) As ReadOnlyCollection(Of IWebElement) Implements ISearchContext.FindElements
        Return FindAll(Nothing, by)
    End Function

    Public Function ExecuteScript(script As String, ParamArray args As Object()) As Object Implements IJavaScriptExecutor.ExecuteScript
        Return RunScript(script, args, False)
    End Function

    Public Function ExecuteScript(script As PinnedScript, ParamArray args As Object()) As Object Implements IJavaScriptExecutor.ExecuteScript
        Throw New NotSupportedException("PinnedScript")
    End Function

    Public Function ExecuteAsyncScript(script As String, ParamArray args As Object()) As Object Implements IJavaScriptExecutor.ExecuteAsyncScript
        Return RunScript(script, args, True)
    End Function

    Friend ReadOnly Property ImplicitWait As TimeSpan
        Get
            Return _implicit
        End Get
    End Property

    Friend ReadOnly Property AsyncScriptTimeout As TimeSpan
        Get
            Return _scriptTimeout
        End Get
    End Property

    Friend ReadOnly Property PageLoadTimeout As TimeSpan
        Get
            Return _pageLoad
        End Get
    End Property

    Friend Sub SetImplicit(value As TimeSpan)
        _implicit = value
    End Sub

    Friend Sub SetAsyncScript(value As TimeSpan)
        _scriptTimeout = If(value <= TimeSpan.Zero, TimeSpan.FromSeconds(30), value)
    End Sub

    Friend Sub SetPageLoad(value As TimeSpan)
        _pageLoad = If(value <= TimeSpan.Zero, TimeSpan.FromSeconds(240), value)
        Try
            OpenPage.SetDefaultNavigationTimeout(CSng(Math.Max(1000, _pageLoad.TotalMilliseconds)))
        Catch
        End Try
    End Sub

    Friend ReadOnly Property WindowLeft As Integer
        Get
            Return _left
        End Get
    End Property

    Friend ReadOnly Property WindowTop As Integer
        Get
            Return _top
        End Get
    End Property

    Friend ReadOnly Property WindowWidth As Integer
        Get
            Return _width
        End Get
    End Property

    Friend ReadOnly Property WindowHeight As Integer
        Get
            Return _height
        End Get
    End Property

    Private Class PlayOptions
        Implements IOptions
        Private ReadOnly _driver As PlayDriver
        Private ReadOnly _window As PlayWindow
        Private ReadOnly _cookies As PlayCookies
        Private ReadOnly _timeouts As PlayTimeouts
        Public Sub New(driver As PlayDriver)
            _driver = driver
            _window = New PlayWindow(driver)
            _cookies = New PlayCookies(driver)
            _timeouts = New PlayTimeouts(driver)
        End Sub
        Public ReadOnly Property Cookies As ICookieJar Implements IOptions.Cookies
            Get
                Return _cookies
            End Get
        End Property
        Public ReadOnly Property Window As IWindow Implements IOptions.Window
            Get
                Return _window
            End Get
        End Property
        Public ReadOnly Property Logs As ILogs Implements IOptions.Logs
            Get
                Return Nothing
            End Get
        End Property
        Public ReadOnly Property Network As INetwork Implements IOptions.Network
            Get
                Return Nothing
            End Get
        End Property
        Public Function Timeouts() As ITimeouts Implements IOptions.Timeouts
            Return _timeouts
        End Function
    End Class

    Private Class PlayTimeouts
        Implements ITimeouts
        Private ReadOnly _driver As PlayDriver
        Public Sub New(driver As PlayDriver)
            _driver = driver
        End Sub
        Public Property ImplicitWait As TimeSpan Implements ITimeouts.ImplicitWait
            Get
                Return _driver.ImplicitWait
            End Get
            Set(value As TimeSpan)
                _driver.SetImplicit(value)
            End Set
        End Property
        Public Property AsynchronousJavaScript As TimeSpan Implements ITimeouts.AsynchronousJavaScript
            Get
                Return _driver.AsyncScriptTimeout
            End Get
            Set(value As TimeSpan)
                _driver.SetAsyncScript(value)
            End Set
        End Property
        Public Property PageLoad As TimeSpan Implements ITimeouts.PageLoad
            Get
                Return _driver.PageLoadTimeout
            End Get
            Set(value As TimeSpan)
                _driver.SetPageLoad(value)
            End Set
        End Property
    End Class

    Private Class PlayNavigation
        Implements INavigation
        Private ReadOnly _driver As PlayDriver
        Public Sub New(driver As PlayDriver)
            _driver = driver
        End Sub
        Public Sub Back() Implements INavigation.Back
            _driver.OpenPage.GoBackAsync().GetAwaiter().GetResult()
        End Sub
        Public Sub Forward() Implements INavigation.Forward
            _driver.OpenPage.GoForwardAsync().GetAwaiter().GetResult()
        End Sub
        Public Sub GoToUrl(url As String) Implements INavigation.GoToUrl
            _driver.GotoUrl(url)
        End Sub
        Public Sub GoToUrl(url As Uri) Implements INavigation.GoToUrl
            _driver.GotoUrl(url.AbsoluteUri)
        End Sub
        Public Sub Refresh() Implements INavigation.Refresh
            _driver.Reload()
        End Sub
    End Class

    Private Class PlayTarget
        Implements ITargetLocator
        Private ReadOnly _driver As PlayDriver
        Public Sub New(driver As PlayDriver)
            _driver = driver
        End Sub
        Public Function Frame(frameIndex As Integer) As IWebDriver Implements ITargetLocator.Frame
            Return _driver
        End Function
        Public Function Frame(frameName As String) As IWebDriver Implements ITargetLocator.Frame
            Return _driver
        End Function
        Public Function Frame(frameElement As IWebElement) As IWebDriver Implements ITargetLocator.Frame
            Return _driver
        End Function
        Public Function ParentFrame() As IWebDriver Implements ITargetLocator.ParentFrame
            Return _driver
        End Function
        Public Function Window(windowName As String) As IWebDriver Implements ITargetLocator.Window
            _driver.SwitchToHandle(windowName)
            Return _driver
        End Function
        Public Function NewWindow(typeHint As WindowType) As IWebDriver Implements ITargetLocator.NewWindow
            Dim page = _driver._context.NewPageAsync().GetAwaiter().GetResult()
            _driver.Adopt(page)
            Return _driver
        End Function
        Public Function DefaultContent() As IWebDriver Implements ITargetLocator.DefaultContent
            Return _driver
        End Function
        Public Function ActiveElement() As IWebElement Implements ITargetLocator.ActiveElement
            Return _driver.Find(Nothing, By.CssSelector(":focus"))
        End Function
        Public Function Alert() As IAlert Implements ITargetLocator.Alert
            Return New PlayAlert(_driver)
        End Function
    End Class

    Private Class PlayAlert
        Implements IAlert
        Private ReadOnly _driver As PlayDriver
        Public Sub New(driver As PlayDriver)
            _driver = driver
        End Sub
        Public ReadOnly Property Text As String Implements IAlert.Text
            Get
                Return _driver.PeekAlert()
            End Get
        End Property
        Public Sub Accept() Implements IAlert.Accept
            _driver.DequeueAlert()
        End Sub
        Public Sub Dismiss() Implements IAlert.Dismiss
            _driver.DequeueAlert()
        End Sub
        Public Sub SendKeys(keysToSend As String) Implements IAlert.SendKeys
        End Sub
    End Class

    Private Class PlayWindow
        Implements IWindow
        Private ReadOnly _driver As PlayDriver
        Public Sub New(driver As PlayDriver)
            _driver = driver
        End Sub
        Public Property Position As Point Implements IWindow.Position
            Get
                Return New Point(_driver.WindowLeft, _driver.WindowTop)
            End Get
            Set(value As Point)
                _driver.Move(value.X, value.Y, _driver.WindowWidth, _driver.WindowHeight)
            End Set
        End Property
        Public Property Size As Size Implements IWindow.Size
            Get
                Return New Size(_driver.WindowWidth, _driver.WindowHeight)
            End Get
            Set(value As Size)
                _driver.Move(_driver.WindowLeft, _driver.WindowTop, value.Width, value.Height)
            End Set
        End Property
        Public Sub Maximize() Implements IWindow.Maximize
        End Sub
        Public Sub Minimize() Implements IWindow.Minimize
        End Sub
        Public Sub FullScreen() Implements IWindow.FullScreen
        End Sub
    End Class

    Private Class PlayCookies
        Implements ICookieJar
        Private ReadOnly _driver As PlayDriver
        Public Sub New(driver As PlayDriver)
            _driver = driver
        End Sub
        Public ReadOnly Property AllCookies As ReadOnlyCollection(Of OpenQA.Selenium.Cookie) Implements ICookieJar.AllCookies
            Get
                Return New ReadOnlyCollection(Of OpenQA.Selenium.Cookie)(New List(Of OpenQA.Selenium.Cookie))
            End Get
        End Property
        Public Sub AddCookie(cookie As OpenQA.Selenium.Cookie) Implements ICookieJar.AddCookie
        End Sub
        Public Function GetCookieNamed(name As String) As OpenQA.Selenium.Cookie Implements ICookieJar.GetCookieNamed
            Return Nothing
        End Function
        Public Sub DeleteCookie(cookie As OpenQA.Selenium.Cookie) Implements ICookieJar.DeleteCookie
        End Sub
        Public Sub DeleteCookieNamed(name As String) Implements ICookieJar.DeleteCookieNamed
        End Sub
        Public Sub DeleteAllCookies() Implements ICookieJar.DeleteAllCookies
            _driver.ClearCookies()
        End Sub
    End Class
End Class

Public Class PlayElement
    Implements IWebElement
    Implements IWrapsDriver

    Private ReadOnly _driver As PlayDriver
    Private ReadOnly _locator As ILocator

    Public Sub New(driver As PlayDriver, locator As ILocator)
        _driver = driver
        _locator = locator
    End Sub

    Friend ReadOnly Property Scope As ILocator
        Get
            Return _locator
        End Get
    End Property

    Friend Function Handle() As IElementHandle
        Return _locator.ElementHandleAsync(New LocatorElementHandleOptions With {.Timeout = 5000}).GetAwaiter().GetResult()
    End Function

    Public ReadOnly Property TagName As String Implements IWebElement.TagName
        Get
            Return If(_locator.EvaluateAsync(Of String)("el => (el.tagName || '').toLowerCase()").GetAwaiter().GetResult(), "")
        End Get
    End Property

    Public ReadOnly Property Text As String Implements IWebElement.Text
        Get
            Try
                Return If(_locator.InnerTextAsync().GetAwaiter().GetResult(), "")
            Catch
                Return ""
            End Try
        End Get
    End Property

    Public ReadOnly Property Enabled As Boolean Implements IWebElement.Enabled
        Get
            Try
                Return _locator.IsEnabledAsync().GetAwaiter().GetResult()
            Catch
                Return False
            End Try
        End Get
    End Property

    Public ReadOnly Property Selected As Boolean Implements IWebElement.Selected
        Get
            Try
                Return _locator.EvaluateAsync(Of Boolean)("el => !!el.selected").GetAwaiter().GetResult()
            Catch
                Return False
            End Try
        End Get
    End Property

    Public ReadOnly Property Location As Point Implements IWebElement.Location
        Get
            Return New Point(0, 0)
        End Get
    End Property

    Public ReadOnly Property Size As Size Implements IWebElement.Size
        Get
            Return New Size(0, 0)
        End Get
    End Property

    Public ReadOnly Property Displayed As Boolean Implements IWebElement.Displayed
        Get
            Try
                Return _locator.IsVisibleAsync().GetAwaiter().GetResult()
            Catch
                Return False
            End Try
        End Get
    End Property

    Public Sub Clear() Implements IWebElement.Clear
        _locator.FillAsync("").GetAwaiter().GetResult()
    End Sub

    Public Sub SendKeys(text As String) Implements IWebElement.SendKeys
        If text Is Nothing OrElse text.Length = 0 Then Return
        _locator.ClickAsync(New LocatorClickOptions With {.Timeout = 5000}).GetAwaiter().GetResult()
        Dim i = 0
        While i < text.Length
            Dim name = KeyName(text(i))
            If name <> "" Then
                Dim chord = name
                i += 1
                If IsModifier(name) Then
                    Dim extra As New List(Of String)
                    While i < text.Length AndAlso IsModifier(KeyName(text(i)))
                        extra.Add(KeyName(text(i)))
                        i += 1
                    End While
                    Dim tail = name
                    If i < text.Length Then
                        Dim nextName = KeyName(text(i))
                        tail = If(nextName <> "", nextName, text(i).ToString())
                        i += 1
                    End If
                    chord = String.Join("+", extra.Concat(New String() {name, tail}).Where(Function(s) s <> ""))
                End If
                _locator.PressAsync(chord).GetAwaiter().GetResult()
            Else
                Dim start = i
                While i < text.Length AndAlso KeyName(text(i)) = ""
                    i += 1
                End While
                _locator.PressSequentiallyAsync(text.Substring(start, i - start)).GetAwaiter().GetResult()
            End If
        End While
    End Sub

    Public Sub Submit() Implements IWebElement.Submit
        _locator.EvaluateAsync("el => { var f = el.form || el.closest('form'); if (f) f.submit(); }").GetAwaiter().GetResult()
    End Sub

    Public Sub Click() Implements IWebElement.Click
        Dim tag = TagName
        If tag = "option" Then
            _locator.EvaluateAsync(
                "el => {" &
                "el.selected = true;" &
                "var s = el.closest('select');" &
                "if (!s) return;" &
                "s.value = el.value;" &
                "s.dispatchEvent(new Event('input', {bubbles:true}));" &
                "s.dispatchEvent(new Event('change', {bubbles:true}));" &
                "}").GetAwaiter().GetResult()
            Return
        End If
        ' A short timeout cancels the click while the post is still leaving, and the portal answers csrf detected.
        Dim timeout = CSng(Math.Max(1000, _driver.PageLoadTimeout.TotalMilliseconds))
        _locator.ClickAsync(New LocatorClickOptions With {.Timeout = timeout}).GetAwaiter().GetResult()
    End Sub

    Public Function GetAttribute(attributeName As String) As String Implements IWebElement.GetAttribute
        Return ReadAttr(attributeName, False)
    End Function

    Public Function GetDomAttribute(attributeName As String) As String Implements IWebElement.GetDomAttribute
        Return ReadAttr(attributeName, True)
    End Function

    Public Function GetDomProperty(propertyName As String) As String Implements IWebElement.GetDomProperty
        Return ReadAttr(propertyName, False)
    End Function

    Public Function GetCssValue(propertyName As String) As String Implements IWebElement.GetCssValue
        Return If(_locator.EvaluateAsync(Of String)("(el, name) => getComputedStyle(el).getPropertyValue(name) || ''", propertyName).GetAwaiter().GetResult(), "")
    End Function

    Public Function GetShadowRoot() As ISearchContext Implements IWebElement.GetShadowRoot
        Throw New NotSupportedException("shadow root")
    End Function

    Public Function FindElement(by As By) As IWebElement Implements ISearchContext.FindElement
        Return _driver.Find(_locator, by)
    End Function

    Public Function FindElements(by As By) As ReadOnlyCollection(Of IWebElement) Implements ISearchContext.FindElements
        Return _driver.FindAll(_locator, by)
    End Function

    Public ReadOnly Property WrappedDriver As IWebDriver Implements IWrapsDriver.WrappedDriver
        Get
            Return _driver
        End Get
    End Property

    Private Function ReadAttr(name As String, attributeOnly As Boolean) As String
        Dim script As String
        If attributeOnly Then
            script = "(el, name) => { var a = el.getAttribute(name); return a == null ? '' : a; }"
        Else
            script =
                "(el, name) => {" &
                "if (name === 'value') return el.value == null ? '' : String(el.value);" &
                "if (name === 'innerHTML') return el.innerHTML || '';" &
                "if (name === 'outerHTML') return el.outerHTML || '';" &
                "if (name === 'checked' || name === 'selected' || name === 'disabled') return el[name] ? 'true' : '';" &
                "var attr = el.getAttribute(name);" &
                "if (attr != null) return attr;" &
                "var prop = el[name];" &
                "if (prop == null || typeof prop === 'object') return '';" &
                "if (typeof prop === 'boolean') return prop ? 'true' : '';" &
                "return String(prop);" &
                "}"
        End If
        Return If(_locator.EvaluateAsync(Of String)(script, If(name, "")).GetAwaiter().GetResult(), "")
    End Function

    Private Shared Function IsModifier(name As String) As Boolean
        Return name = "Shift" OrElse name = "Control" OrElse name = "Alt"
    End Function

    Private Shared Function KeyName(ch As Char) As String
        Select Case AscW(ch)
            Case &HE003 : Return "Backspace"
            Case &HE004 : Return "Tab"
            Case &HE006 : Return "Enter"
            Case &HE007 : Return "Enter"
            Case &HE008 : Return "Shift"
            Case &HE009 : Return "Control"
            Case &HE00A : Return "Alt"
            Case &HE00C : Return "Escape"
            Case &HE010 : Return "End"
            Case &HE011 : Return "Home"
            Case &HE012 : Return "ArrowLeft"
            Case &HE013 : Return "ArrowUp"
            Case &HE014 : Return "ArrowRight"
            Case &HE015 : Return "ArrowDown"
            Case &HE017 : Return "Delete"
            Case Else : Return ""
        End Select
    End Function
End Class
