Imports OpenQA.Selenium
Imports OpenQA.Selenium.Chrome
Imports OpenQA.Selenium.Support.UI
Imports OpenQA.Selenium.Interactions
Imports SeleniumExtras.WaitHelpers.ExpectedConditions
Public Class AspenChrome
    Public chrome As IWebDriver
    Public storeID As Integer
    Public loadedPortal As String
    Public delay As Integer = 30
    Public mainTabHandle As String

    Public Shared Sub Sleep(deciseconds As Integer)
        Threading.Thread.Sleep(deciseconds * 100)
    End Sub

    Public Enum iType    'Identifier Type
        ID = 1
        Name = 2
        XPath = 3
        ClassName = 4
        LinkText = 5
        TagName = 6
    End Enum
    Public Enum PRPPPage
        ARI
        ART
        PCR
        FormSG
    End Enum

    Public Function IsOpen() As Boolean
        Try
            Dim count As Integer = chrome.WindowHandles.Count
            Return count > 0
        Catch ex As Exception
            Return False
        End Try
    End Function

    Public Sub Clear()
        chrome.Manage().Cookies.DeleteAllCookies()
    End Sub

    Public Sub New(Optional url As String = "")
        Dim options As New ChromeOptions
        options.AddArguments("--disable-popup-blocking", "--disable-notifications", "--disable-images")
        'options.AddArguments("--disable-popup-blocking", "--disable-notifications")
        'options.AddUserProfilePreference("profile.default_content_settings_values.images", 2)
        'options.AddUserProfilePreference("profile.managed_default_content_settings.images", 2)

        chrome = New ChromeDriver(options)
        mainTabHandle = chrome.CurrentWindowHandle

        If url = "" Then url = "http://www.aspenhealth.sg"
        chrome.Navigate().GoToUrl(url)
    End Sub
    Public Sub New(url As String, width As Integer, height As Integer, locX As Integer, locY As Integer, sID As Integer)
        storeID = sID
        Dim options As New ChromeOptions
        options.AddArguments("--disable-popup-blocking", "--disable-notifications", $"--window-size={width},{height}")
        options.AddUserProfilePreference("profile.default_content_settings_values.images", 2)
        options.AddUserProfilePreference("profile.managed_default_content_settings.images", 2)
        options.PageLoadStrategy = PageLoadStrategy.Eager

        Dim service As ChromeDriverService = ChromeDriverService.CreateDefaultService()
        service.HideCommandPromptWindow = True

        chrome = New ChromeDriver(service, options)

        If url = "" Then url = "http://www.google.com"
        chrome.Navigate().GoToUrl(url)
        mainTabHandle = chrome.CurrentWindowHandle

        Reposition(locX, locY)
    End Sub

    ' ClaimPW hands in a Playwright driver. Selenium constructors are unchanged.
    Public Sub New(driver As IWebDriver)
        chrome = driver
        Try
            mainTabHandle = chrome.CurrentWindowHandle
        Catch
            mainTabHandle = ""
        End Try
    End Sub

    Public Function AcceptAlert() As String
        Try
            Dim txt As String = chrome.SwitchTo().Alert().Text
            chrome.SwitchTo().Alert().Accept()
            Return txt
        Catch ex As Exception
            Return ""
        End Try
        Return ""
    End Function

    Public Sub Resize(X As Integer, Y As Integer)
        chrome.Manage().Window.Size = New Size(X, Y)
    End Sub
    Public Sub Reposition(X As Integer, Y As Integer)
        chrome.Manage().Window.Position = New Point(X, Y)
    End Sub

    Public Sub SwitchToMainTab()
        chrome.SwitchTo.Window(chrome.WindowHandles(0))
    End Sub

    Public Function Nav(url As String) As Boolean
        Try
            chrome.Manage().Timeouts().PageLoad = TimeSpan.FromSeconds(240)
            chrome.Navigate().GoToUrl(url)
            Return True
        Catch ex As Exception
            jsExecute("window.stop();")
            Return False
        End Try
    End Function
    Public Sub Refresh(Optional accAlert As Boolean = False)
        chrome.Navigate.Refresh()
        If accAlert Then
            Sleep(3)
            AcceptAlert()
        End If
    End Sub
    Public Sub Quit()
        chrome.Quit()
    End Sub
    Public Function elementExists(type As iType, iden As String) As Boolean
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return False Else Return True
    End Function



    Public Enum ClickModifier
        Normal
        Ctrl       ' Opens in new tab
        Shift      ' Opens in new window (rarely needed)
    End Enum


    Public Function clickWithModifier(elem As IWebElement, modifier As ClickModifier) As Boolean

        Dim actions As New Actions(chrome)
        Dim keyModifier As String

        Select Case modifier
            Case ClickModifier.Ctrl
                keyModifier = Keys.Control
            Case ClickModifier.Shift
                keyModifier = Keys.Shift
            Case Else
                Return False
        End Select

        actions.KeyDown(keyModifier)
        actions.MoveToElement(elem).Click().Perform()
        actions.KeyUp(keyModifier)
        actions.Perform()
        Return True
    End Function

    Public Function clickOpenNewTabAndSwitch(type As iType, iden As String, Optional timeoutSec As Integer = 10) As String
        Dim originalHandles As ObjectModel.ReadOnlyCollection(Of String) = chrome.WindowHandles
        chrome.SwitchTo().Window(mainTabHandle)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return Nothing

        Try
            Dim newHandle As String = Nothing
            clickWithModifier(elem, ClickModifier.Ctrl)
            Sleep(5)
            Dim windowhandles As ObjectModel.ReadOnlyCollection(Of String) = chrome.WindowHandles
            For Each h In windowhandles
                If Not originalHandles.Contains(h) Then newHandle = h
            Next

            If Not newHandle = String.Empty Then chrome.SwitchTo().Window(newHandle)
            Sleep(3)
            Return newHandle
        Catch ex As Exception
            Return Nothing
        End Try
    End Function
    Public Sub CloseTabAndSwitchBack(tabHandle As String)
        Try
            If Not String.IsNullOrEmpty(tabHandle) AndAlso chrome.WindowHandles.Contains(tabHandle) Then
                chrome.SwitchTo().Window(tabHandle)
                chrome.Close()
            End If
        Catch
            ' Ignore errors during cleanup
        Finally
            ' Always try to return to main tab
            SwitchToMainTab()
        End Try
    End Sub


    Public Function click(type As iType, iden As String, Optional skipIfAbsent As Boolean = False) As Boolean
        Dim elem As IWebElement = findElement(type, iden, If(skipIfAbsent, 0, 2))
        If elem Is Nothing Then Return False
        Try
            elem.Click()
            Return True
        Catch ex As Exception
            Return False
        End Try
        Threading.Thread.Sleep(delay)
    End Function

    Public Function click(type1 As iType, iden1 As String, type2 As iType, iden2 As String) As Boolean
        Dim elem As IWebElement = findElement(type1, iden1, type2, iden2)
        If elem Is Nothing Then Return False
        Try
            elem.Click()
            Return True
        Catch ex As Exception
            Return False
        End Try
        Threading.Thread.Sleep(delay)
    End Function


    Public Function getText(type As iType, iden As String) As String
        Try
            Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, 3))
            Dim elem As IWebElement = findElement(type, iden)
            If elem Is Nothing Then Return ""
            Dim str As String = elem.GetAttribute("innerHTML")
            If str = "" Then str = elem.GetAttribute("outerHTML")
            Return str
        Catch ex As Exception
            Return ""
        End Try
    End Function

    Public Function getTextParseTags(type As iType, iden As String) As String
        Try
            Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, 3))
            Dim elem As IWebElement = findElement(type, iden)
            If elem Is Nothing Then Return ""
            Dim str = elem.GetAttribute("innerHTML")
            str = str.RegexReplace("<.*?>", "")
            str = str.RemoveWhiteSpace
            Return str
        Catch ex As Exception
            Return ""
        End Try
    End Function

    Public Function copyPageToClipBoard() As String
        Dim elem As IWebElement = findElement(iType.XPath, "/html")
        elem.SendKeys(Keys.Control + "A")
        elem.SendKeys(Keys.Control + "C")
        Return Clipboard.GetText
    End Function

    Public Function getDate(type As iType, iden As String) As Date
        Dim txt As String = getText(type, iden)

        If Not IsDate(txt) Then Return DateTime.MinValue
        Return CDate(txt)
    End Function

    Public Function getValue(type As iType, iden As String, Optional skipIfAbsent As Boolean = False) As String
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing And skipIfAbsent Then Return ""
        If elem Is Nothing Then Return ""
        Try
            Dim str As String = elem.GetAttribute("value")
            Return str
        Catch ex As Exception
            Return Nothing
        End Try
        Return Nothing
    End Function
    Public Function getValue(type1 As iType, iden1 As String, type2 As iType, iden2 As String, Optional skipIfAbsent As Boolean = False) As String
        Dim elem As IWebElement = findElement(type1, iden1, type2, iden2)
        If elem Is Nothing And skipIfAbsent Then Return ""
        If elem Is Nothing Then Return ""
        Try
            Dim str As String = elem.GetAttribute("value")
            Return str
        Catch ex As Exception
            Return Nothing
        End Try
        Return Nothing
    End Function


    Public Function selectDropOption(type As iType, iden As String, value As String) As Boolean
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return False
        Dim dropdownselect As SelectElement = New SelectElement(elem)
        Try
            dropdownselect.SelectByValue(value)
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function
    Public Sub wclickByIDWithAlt(elemID As String, elemID2 As String)
        Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, 1.0))
        Try
            Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.Id(elemID)))
            elem.Click()
        Catch ex As Exception
            Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.Id(elemID2)))
            elem.Click()
        End Try
        Threading.Thread.Sleep(delay)
    End Sub
    Public Sub clickByIDAndValue(elemID As String, value As String)
        Dim elems = chrome.FindElements(By.Id(elemID))
        For Each elem As IWebElement In elems
            If elem.GetAttribute("value") = value Then elem.Click() : Return
        Next
        Threading.Thread.Sleep(delay)
    End Sub
    Public Sub clickByNameAndValue(elemName As String, value As String)
        Dim elems = chrome.FindElements(By.Name(elemName))
        For Each elem As IWebElement In elems
            If elem.GetAttribute("value") = value Then elem.Click() : Return
        Next
        Threading.Thread.Sleep(delay)
    End Sub
    Public Sub clickCheckedByID(elemID As String)
        Dim elem As IWebElement = chrome.FindElement(By.Id(elemID))
        Dim checkedstatus As String = elem.GetAttribute("checked")
        If checkedstatus Is Nothing Then elem.Click() : Return
        If Not UCase(checkedstatus.ToString) = "TRUE" Then elem.Click() : Return
        Threading.Thread.Sleep(delay)
    End Sub


    Public Sub waitClickID(elemID As String, Optional delay As Integer = 3)
        Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, delay))
        Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.Id(elemID)))
        elem.Click()
    End Sub
    Public Sub waitClickXPath(elemXPath As String, Optional delay As Integer = 3)
        Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, delay))
        Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.XPath(elemXPath)))
        elem.Click()
    End Sub
    Public Sub waitClickClass(elemClass As String, Optional delay As Integer = 3)
        Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, delay))
        Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.ClassName(elemClass)))
        elem.Click()
    End Sub

    Public Function awaitID(elemID As String, Optional timeoutInSeconds As Integer = 10) As Boolean
        Dim checkInterval As Integer = 100
        Dim countUp As Integer = 0
        Dim timeoutInMilliseconds As Integer = timeoutInSeconds * 1000

        Do While countUp < timeoutInMilliseconds
            Try
                Dim elem As IWebElement = chrome.FindElement(By.Id(elemID))
                If elem IsNot Nothing Then Return True
            Catch ex As Exception
            End Try
            Threading.Thread.Sleep(checkInterval)
            countUp += checkInterval
        Loop

        Return False

    End Function

    Public Function findElement(type As iType, iden As String, Optional waitTime As Integer = 0) As IWebElement
        Dim play = TryCast(chrome, PlayDriver)
        If play IsNot Nothing Then
            Dim wanted = PlayBy(type, iden)
            If wanted Is Nothing Then Return Nothing
            Return play.FindQuiet(wanted, waitTime)
        End If
        Dim elem As IWebElement = Nothing
        Try
            If waitTime = 0 Then
                Select Case type
                    Case iType.ID : elem = chrome.FindElement(By.Id(iden))
                    Case iType.Name : elem = chrome.FindElement(By.Name(iden))
                    Case iType.XPath : elem = chrome.FindElement(By.XPath(iden))
                    Case iType.ClassName : elem = chrome.FindElement(By.ClassName(iden))
                    Case iType.LinkText : elem = chrome.FindElement(By.LinkText(iden))
                    Case Else : elem = Nothing
                End Select
            Else
                Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, waitTime))
                Select Case type
                    Case iType.ID : elem = cwait.Until(ElementIsVisible(By.Id(iden)))
                    Case iType.Name
                        elem = cwait.Until(ElementIsVisible(By.Name(iden)))
                    Case iType.XPath : elem = cwait.Until(ElementIsVisible(By.XPath(iden)))
                    Case iType.ClassName : elem = cwait.Until(ElementIsVisible(By.ClassName(iden)))
                    Case iType.LinkText : elem = cwait.Until(ElementIsVisible(By.LinkText(iden)))
                    Case Else : elem = Nothing
                End Select
            End If
        Catch ex As Exception
        End Try
        Return elem
    End Function

    Public Function findElement(type1 As iType, iden1 As String, type2 As iType, iden2 As String) As IWebElement
        Dim play = TryCast(chrome, PlayDriver)
        If play IsNot Nothing Then
            Dim parentBy = PlayBy(type1, iden1)
            Dim childBy = PlayBy(type2, iden2)
            If parentBy Is Nothing OrElse childBy Is Nothing Then Return Nothing
            Dim parent = TryCast(play.FindQuiet(parentBy, 0), PlayElement)
            If parent Is Nothing Then Return Nothing
            Return play.FindQuiet(parent.Scope, childBy, 0)
        End If
        Dim elem1 As IWebElement = Nothing
        Dim elem2 As IWebElement = Nothing

        Try
            'Dim id As String = "//*[@id='drugTable']/tbody/tr[2]"
            'elem1 = chrome.FindElement(By.XPath(id))
            'elem2 = elem1.FindElement(By.Name(iden2))

            Select Case type1
                Case iType.ID : elem1 = chrome.FindElement(By.Id(iden1))
                Case iType.Name : elem1 = chrome.FindElement(By.Name(iden1))
                Case iType.XPath : elem1 = chrome.FindElement(By.XPath(iden1))
                Case iType.ClassName : elem1 = chrome.FindElement(By.ClassName(iden1))
                Case iType.LinkText : elem1 = chrome.FindElement(By.LinkText(iden1))
                Case Else : elem1 = Nothing
            End Select

            If elem1 Is Nothing Then Return elem1

            Select Case type2
                Case iType.ID : elem2 = elem1.FindElement(By.Id(iden2))
                Case iType.Name : elem2 = elem1.FindElement(By.Name(iden2))
                Case iType.XPath : elem2 = elem1.FindElement(By.XPath(iden2))
                Case iType.ClassName : elem2 = elem1.FindElement(By.ClassName(iden2))
                Case iType.LinkText : elem2 = elem1.FindElement(By.LinkText(iden2))
                Case Else : elem2 = Nothing
            End Select

        Catch ex As Exception
        End Try
        Return elem2
    End Function

    Private Shared Function PlayBy(type As iType, iden As String) As By
        Select Case type
            Case iType.ID : Return By.Id(iden)
            Case iType.Name : Return By.Name(iden)
            Case iType.XPath : Return By.XPath(iden)
            Case iType.ClassName : Return By.ClassName(iden)
            Case iType.LinkText : Return By.LinkText(iden)
            Case iType.TagName : Return By.TagName(iden)
            Case Else : Return Nothing
        End Select
    End Function

    Public Sub setValueQuick(type As iType, iden As String, value As String)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return
        elem.SendKeys(Keys.Control + "A")
        elem.SendKeys(Keys.Delete)
        elem.SendKeys(value)
    End Sub
    Public Sub setValueSimple(type As iType, iden As String, value As String)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return
        elem.Clear()
        elem.SendKeys(value)
    End Sub

    Public Sub setValue(type As iType, iden As String, value As String, Optional DownEnterNotTab As Boolean = False, Optional delay As Integer = 5)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return
        elem.SendKeys(Keys.Control + "A")
        elem.SendKeys(Keys.Delete)
        elem.SendKeys(value)
        If DownEnterNotTab Then
            Sleep(delay * 2)
            elem.SendKeys(Keys.Down)
            elem.SendKeys(Keys.Enter)
        Else
            Sleep(delay)
            elem.SendKeys(Keys.Tab)
        End If
        'Threading.Thread.Sleep(delay)
    End Sub
    Public Sub setValue(type As iType, iden As String, type2 As iType, iden2 As String, value As String, Optional DownEnterNotTab As Boolean = False)
        Dim elem As IWebElement = findElement(type, iden, type2, iden2)
        If elem Is Nothing Then Return
        elem.SendKeys(Keys.Control + "A")
        elem.SendKeys(Keys.Delete)
        elem.SendKeys(value)
        If DownEnterNotTab Then
            Sleep(12)
            elem.SendKeys(Keys.Down)
            elem.SendKeys(Keys.Enter)
        Else
            Sleep(2)
            elem.SendKeys(Keys.Tab)
        End If
        'Threading.Thread.Sleep(delay)
    End Sub

    Public Sub setValue(type As iType, iden As String, value As String, numberOfDown As Integer)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return
        elem.SendKeys(Keys.Control + "A")
        elem.SendKeys(Keys.Delete)
        elem.SendKeys(value)
        Sleep(8)
        For i As Integer = 0 To numberOfDown - 1
            elem.SendKeys(Keys.Down)
        Next
        elem.SendKeys(Keys.Enter)
        'Threading.Thread.Sleep(delay)
    End Sub


    Public Sub setValueDown(type As iType, iden As String, value As String)
        Dim elem As IWebElement = findElement(type, iden)
        elem.SendKeys(Keys.Control + "A")
        elem.SendKeys(value)
        Sleep(12)
        elem.SendKeys(Keys.Down)
        Sleep(6)
        elem.SendKeys(Keys.Enter)
        Threading.Thread.Sleep(delay)
    End Sub

    Public Sub setValueJSE(type As iType, iden As String, value As String)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return
        Dim jse As IJavaScriptExecutor = CType(chrome, IJavaScriptExecutor)
        jse.ExecuteScript("arguments[0].value='" & value & "';", elem)
    End Sub

    Public Sub setValueJSE(type1 As iType, iden1 As String, type2 As iType, iden2 As String, value As String)
        Dim elem As IWebElement = findElement(type1, iden1, type2, iden2)
        If elem Is Nothing Then Return
        Dim jse As IJavaScriptExecutor = CType(chrome, IJavaScriptExecutor)
        jse.ExecuteScript("arguments[0].value='" & value & "';", elem)
    End Sub
    Public Function scrollToBottom()
        Return jsExecute("window.scrollBy(0,document.body.scrollHeight)")
    End Function

    ' Deprecated. Playwright scrolls the target into view on click, and this call threw while FHN pages were still navigating.
    Public Function scrollToBottomLeft()
        Return Nothing
    End Function

    Public Function jsExecute(cmd As String) As Object
        Dim jse As IJavaScriptExecutor = chrome
        Return jse.ExecuteScript(cmd)
    End Function

    Public Function FetchText(url As String) As String
        Dim js As IJavaScriptExecutor = chrome
        Dim raw = js.ExecuteScript("var xhr = new XMLHttpRequest(); xhr.open('GET', arguments[0], false); xhr.send(null); return xhr.responseText;", url)
        Return If(raw, "").ToString()
    End Function

    Public Function FetchPost(url As String, body As String) As String
        Dim script As String =
            "var xhr=new XMLHttpRequest();" &
            "xhr.open('POST', arguments[0], false);" &
            "xhr.setRequestHeader('Content-Type','application/x-www-form-urlencoded; charset=UTF-8');" &
            "xhr.setRequestHeader('X-Requested-With','XMLHttpRequest');" &
            "var token=document.querySelector('input[name=__RequestVerificationToken]');" &
            "var body=arguments[1]||'';" &
            "if(token&&token.value) body+='&__RequestVerificationToken='+encodeURIComponent(token.value);" &
            "xhr.send(body);" &
            "return xhr.responseText;"
        Dim raw = CType(chrome, IJavaScriptExecutor).ExecuteScript(script, url, If(body, ""))
        Return If(raw, "").ToString()
    End Function

    Public Function textFromChildOfParent(xpParent As String, key As String, value As String, Optional subelem As String = "")
        Dim debugCounter As Integer = 0
        Try
            Dim parent = chrome.FindElement(By.XPath(xpParent))
            debugCounter += 1000
            Dim children = parent.FindElements(By.XPath(".//*"))
            debugCounter += 1000
            Dim str As String = ""

            For Each elem In children
                debugCounter += 8
                Dim val = elem.GetAttribute(key)
                debugCounter += 2
                If val = value Then
                    debugCounter += 3
                    If subelem = "" Then
                        str = elem.GetAttribute("innerHTML")
                        Return str
                    Else
                        str = elem.FindElement(By.XPath($".//{subelem}")).GetAttribute("innerHTML")
                        Return str
                    End If
                End If
            Next
        Catch ex As Exception
            Return $"<error {debugCounter}>"
        End Try
        Return ""
    End Function

    Public Function waitTextXPath(XPathToFind As String) As String
        Try
            Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, 2))
            Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.XPath(XPathToFind)))
            Dim str = elem.GetAttribute("innerHTML")
            Return str
            Return str
        Catch ex As Exception
            Return ""
        End Try
    End Function

    Public Function getElements(type As iType, iden As String) As ObjectModel.ReadOnlyCollection(Of IWebElement)
        Try
            Dim elems As ObjectModel.ReadOnlyCollection(Of IWebElement) = Nothing
            Select Case type
                Case iType.ID : elems = chrome.FindElements(By.Id(iden))
                Case iType.Name : elems = chrome.FindElements(By.Name(iden))
                Case iType.XPath : elems = chrome.FindElements(By.XPath(iden))
                Case iType.ClassName : elems = chrome.FindElements(By.ClassName(iden))
                Case iType.LinkText : elems = chrome.FindElements(By.LinkText(iden))
                Case iType.TagName : elems = chrome.FindElements(By.TagName(iden))
                Case Else : elems = Nothing
            End Select
            Return elems
        Catch ex As Exception
            Return Nothing
        End Try
    End Function
    Public Function getvaluebyXPath(XPathToFind As String) As String
        Try
            Dim cwait As New WebDriverWait(chrome, New TimeSpan(0, 0, 2))
            Dim elem As IWebElement = cwait.Until(ElementIsVisible(By.XPath(XPathToFind)))
            Dim str = elem.GetAttribute("value")
            Return str
        Catch ex As Exception
            Return ""
        End Try
    End Function

    Public Function attributebyXPath(xp As String, attName As String) As String
        Try
            Dim elem As IWebElement = chrome.FindElement(By.XPath(xp))
            Dim str = elem.GetAttribute(attName)
            Return str
        Catch ex As Exception
            Return ""
        End Try
    End Function


    Public Function xpathExists(xp As String) As Boolean
        Try
            Dim elem As IWebElement = chrome.FindElement(By.XPath(xp))
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    Public Function waitSuccessString(xpToCheck As String, ParamArray strCriteria As String()) As Boolean
        Dim success As Boolean = False
        Dim count As Integer = 50
        While Not success And count > 0
            Dim succmsg As String = getText(iType.XPath, xpToCheck)
            If succmsg.ContainsAny(strCriteria) Then success = True
            Sleep(1)
            count -= 1
        End While
        Return success
    End Function


    Public Sub openNewTab(ByRef whList As List(Of String))
        chrome.SwitchTo().NewWindow(WindowType.Tab)
        Dim whs = chrome.WindowHandles
        For Each wh In whs
            If whList.Contains(wh) Then Continue For
            whList.Add(wh)
        Next
    End Sub

    Public Sub CreateAndTitleNewTab(title As String)
        Dim jsExecutor As IJavaScriptExecutor = DirectCast(chrome, IJavaScriptExecutor)
        ' Open a new blank window
        jsExecutor.ExecuteScript("window.open('', '_blank');")
        ' Switch to the newly opened window
        Dim newWindowHandle As String = chrome.WindowHandles.Last()
        chrome.SwitchTo().Window(newWindowHandle)
        ' Set the document title of the new window
        jsExecutor.ExecuteScript("document.title = '" & title.Replace("'", "\'") & "';")
        ' Leave focus on the new tab (or switch back if preferred)
        chrome.SwitchTo().Window(chrome.WindowHandles.First())
    End Sub

    Public Sub UpdateSecondTabTitle(newSubTitle As String)
        If chrome.WindowHandles.Count < 2 Then
            Return
        End If
        Dim jsExecutor As IJavaScriptExecutor = DirectCast(chrome, IJavaScriptExecutor)


        ' Switch to the second tab (index 1, since 0 is the first tab)
        Dim secondWindowHandle As String = chrome.WindowHandles(1)
        chrome.SwitchTo().Window(secondWindowHandle)

        Dim existingTitle As String = jsExecutor.ExecuteScript("return document.title;").ToString
        Dim storeCode As String = existingTitle.Left(2)

        ' Update the title
        Dim newTitle As String = $"{storeCode} - {newSubTitle.Replace("'", "\'")}"
        jsExecutor.ExecuteScript("document.title = '" & newTitle & "';")

        ' Switch back to the original tab if needed
        chrome.SwitchTo().Window(chrome.WindowHandles(0)) ' Uncomment to switch back
    End Sub





    Public Sub SwitchMHCScheme(scheme As String)
        If scheme.Left(2) <> "01" Then Return
        If loadedPortal <> "" AndAlso loadedPortal.Left(2) = "01" AndAlso loadedPortal <> scheme Then
            Dim url As String = "https://www.mhcasia.net/mhc/SwitchSystem.ec?url="
            Select Case scheme.Right(1)
                Case "A" : url &= "https://www.mhcasia.net/mhc"
                Case "B" : url &= "https://www.pcpcare.com"
                Case "C" : url &= "https://www.myglobalbenefit.com"
                Case "D" : url &= "https://www.mhc-imedicare.com"
                Case "E" : url &= "https://www.qbeprimarycare.com"
                Case "F" : url &= "https://www.clcare.com"
                Case "G" : url &= "https://www.aiaclinic.com"
                Case "H" : url &= "https://www.fwdclinic.com"
                Case "I" : url &= "https://phi.mhcasia.net"
                Case "J" : url &= "https://ge.mhcasia.net/ge"
                Case "K" : url &= "https://www.mhcasia.net/mhc"
            End Select
            Nav(url)
            loadedPortal = scheme
        End If
    End Sub

    Public Function clickJs(type As iType, iden As String, Optional skipIfAbsent As Boolean = False) As Boolean
        Dim elem As IWebElement = findElement(type, iden, If(skipIfAbsent, 0, 2))
        If elem Is Nothing Then Return False
        Try
            CType(chrome, IJavaScriptExecutor).ExecuteScript("arguments[0].click();", elem)
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    Public Function clickJs(type1 As iType, iden1 As String, type2 As iType, iden2 As String) As Boolean
        Dim elem As IWebElement = findElement(type1, iden1, type2, iden2)
        If elem Is Nothing Then Return False
        Try
            CType(chrome, IJavaScriptExecutor).ExecuteScript("arguments[0].click();", elem)
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    ' Sets the value and fires input/change/blur. Does not SendKeys, so Chrome is not pulled forward.
    Public Sub setValueJs(type As iType, iden As String, value As String)
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return
        SetValueJsOn(elem, value)
    End Sub

    Public Sub setValueJs(type1 As iType, iden1 As String, type2 As iType, iden2 As String, value As String)
        Dim elem As IWebElement = findElement(type1, iden1, type2, iden2)
        If elem Is Nothing Then Return
        SetValueJsOn(elem, value)
    End Sub

    ' One write, then one Tab. No per-character keys and no blur before that Tab.
    Public Function setValueJsTab(type As iType, iden As String, value As String) As Boolean
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return False
        Dim script As String =
            "arguments[0].focus();" &
            "arguments[0].value = arguments[1];" &
            "arguments[0].dispatchEvent(new Event('input', {bubbles:true}));" &
            "arguments[0].dispatchEvent(new Event('change', {bubbles:true}));"
        Try
            CType(chrome, IJavaScriptExecutor).ExecuteScript(script, elem, If(value, ""))
            elem.SendKeys(Keys.Tab)
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    Private Sub SetValueJsOn(elem As IWebElement, value As String)
        Dim script As String =
            "arguments[0].value = arguments[1];" &
            "arguments[0].dispatchEvent(new Event('input', {bubbles:true}));" &
            "arguments[0].dispatchEvent(new Event('change', {bubbles:true}));" &
            "arguments[0].dispatchEvent(new Event('blur', {bubbles:true}));"
        CType(chrome, IJavaScriptExecutor).ExecuteScript(script, elem, If(value, ""))
    End Sub

    ' Opens the selector by running the button's own onclick. No Actions, so the mouse stays put.
    Public Function clickOpenNewTabQuiet(type As iType, iden As String) As String
        Dim originalHandles As ObjectModel.ReadOnlyCollection(Of String) = chrome.WindowHandles
        Dim elem As IWebElement = findElement(type, iden)
        If elem Is Nothing Then Return Nothing

        Try
            CType(chrome, IJavaScriptExecutor).ExecuteScript("arguments[0].click();", elem)
        Catch ex As Exception
            Return clickOpenNewTabAndSwitch(type, iden)
        End Try




        Sleep(5)
        Dim newHandle As String = Nothing
        For Each h In chrome.WindowHandles
            If Not originalHandles.Contains(h) Then newHandle = h
        Next

        If String.IsNullOrEmpty(newHandle) Then
            Return clickOpenNewTabAndSwitch(type, iden)
        End If

        chrome.SwitchTo().Window(newHandle)
        Sleep(3)
        Return newHandle
    End Function

End Class