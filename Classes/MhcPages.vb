' Portal actions. Claim policy stays in MhcClaimHandler.
Public Interface IMhcPage
    Function Click(kind As String, iden As String, Optional optionalControl As Boolean = False) As Boolean
    Function ClickJs(kind As String, iden As String) As Boolean
    Function ClickLink(text As String) As Boolean
    Sub SetField(kind As String, iden As String, value As String)
    Sub SetBare(kind As String, iden As String, value As String)
    Sub SetEvents(kind As String, iden As String, value As String)
    Sub SetEvents(kind1 As String, iden1 As String, kind2 As String, iden2 As String, value As String)
    Function Choose(kind As String, iden As String, value As String) As Boolean
    Function Has(kind As String, iden As String, Optional waitSeconds As Integer = 0) As Boolean
    Function Read(kind As String, iden As String) As String
    Function Read(kind1 As String, iden1 As String, kind2 As String, iden2 As String) As String
    Function TextOf(kind As String, iden As String) As String
    Function PageSource() As String
    Function Url() As String
    Function AcceptDialog() As String
    Function Run(script As String, ParamArray args() As Object) As Object
    Function RunAsync(script As String, ParamArray args() As Object) As Object
    Function Find(kind As String, iden As String) As Object
    Function Rows(headerClass As String, headerContains As String) As List(Of String())
    Function ClickRow(headerClass As String, headerContains As String, dataIndex As Integer, cellIndex As Integer) As Boolean
    Function ClickRowHref(headerClass As String, headerContains As String, dataIndex As Integer, hrefPart As String) As Boolean
    Sub SetDatePart(prefix As String, part As String, value As String)
    Function OpenSearchTab(xpath As String) As Boolean
    Sub CloseSearchTab()
End Interface

Public Class SeleniumMhcPage
    Implements IMhcPage
    Private ReadOnly _ac As AspenChrome
    Private _searchTab As String = ""

    Public Sub New(ac As AspenChrome)
        _ac = ac
    End Sub

    Public Function Click(kind As String, iden As String, Optional optionalControl As Boolean = False) As Boolean Implements IMhcPage.Click
        Return _ac.click(KindOf(kind), iden, optionalControl)
    End Function

    Public Function ClickJs(kind As String, iden As String) As Boolean Implements IMhcPage.ClickJs
        Return _ac.clickJs(KindOf(kind), iden)
    End Function

    Public Function ClickLink(text As String) As Boolean Implements IMhcPage.ClickLink
        Return _ac.click(AspenChrome.iType.LinkText, text)
    End Function

    Public Sub SetField(kind As String, iden As String, value As String) Implements IMhcPage.SetField
        _ac.setValue(KindOf(kind), iden, value, delay:=0)
    End Sub

    Public Sub SetBare(kind As String, iden As String, value As String) Implements IMhcPage.SetBare
        _ac.setValueJSE(KindOf(kind), iden, value)
    End Sub

    Public Sub SetEvents(kind As String, iden As String, value As String) Implements IMhcPage.SetEvents
        _ac.setValueJs(KindOf(kind), iden, value)
    End Sub

    Public Sub SetEvents(kind1 As String, iden1 As String, kind2 As String, iden2 As String, value As String) Implements IMhcPage.SetEvents
        _ac.setValueJs(KindOf(kind1), iden1, KindOf(kind2), iden2, value)
    End Sub

    Public Function Choose(kind As String, iden As String, value As String) As Boolean Implements IMhcPage.Choose
        Return _ac.selectDropOption(KindOf(kind), iden, value)
    End Function

    Public Function Has(kind As String, iden As String, Optional waitSeconds As Integer = 0) As Boolean Implements IMhcPage.Has
        Return _ac.findElement(KindOf(kind), iden, waitSeconds) IsNot Nothing
    End Function

    Public Function Read(kind As String, iden As String) As String Implements IMhcPage.Read
        Return _ac.getValue(KindOf(kind), iden)
    End Function

    Public Function Read(kind1 As String, iden1 As String, kind2 As String, iden2 As String) As String Implements IMhcPage.Read
        Return _ac.getValue(KindOf(kind1), iden1, KindOf(kind2), iden2)
    End Function

    Public Function TextOf(kind As String, iden As String) As String Implements IMhcPage.TextOf
        Return _ac.getText(KindOf(kind), iden)
    End Function

    Public Function PageSource() As String Implements IMhcPage.PageSource
        Try
            Return If(_ac.chrome.PageSource, "")
        Catch
            Return ""
        End Try
    End Function

    Public Function Url() As String Implements IMhcPage.Url
        Try
            Return If(_ac.chrome.Url, "")
        Catch
            Return ""
        End Try
    End Function

    Public Function AcceptDialog() As String Implements IMhcPage.AcceptDialog
        Return If(_ac.AcceptAlert(), "")
    End Function

    Public Function Run(script As String, ParamArray args() As Object) As Object Implements IMhcPage.Run
        Return CType(_ac.chrome, OpenQA.Selenium.IJavaScriptExecutor).ExecuteScript(script, args)
    End Function

    Public Function RunAsync(script As String, ParamArray args() As Object) As Object Implements IMhcPage.RunAsync
        _ac.chrome.Manage().Timeouts().AsynchronousJavaScript = TimeSpan.FromSeconds(30)
        Return CType(_ac.chrome, OpenQA.Selenium.IJavaScriptExecutor).ExecuteAsyncScript(script, args)
    End Function

    Public Function Find(kind As String, iden As String) As Object Implements IMhcPage.Find
        Return _ac.findElement(KindOf(kind), iden)
    End Function

    Public Function Rows(headerClass As String, headerContains As String) As List(Of String()) Implements IMhcPage.Rows
        Dim table = _ac.findElement(AspenChrome.iType.XPath, TableXPath(headerClass, headerContains))
        Dim list As New List(Of String())
        If table Is Nothing Then Return list
        For Each row In table.FindElements(OpenQA.Selenium.By.XPath("./tbody/tr"))
            list.Add(row.FindElements(OpenQA.Selenium.By.TagName("td")).Select(Function(c) c.Text.Trim()).ToArray())
        Next
        Return list
    End Function

    Public Function ClickRow(headerClass As String, headerContains As String, dataIndex As Integer, cellIndex As Integer) As Boolean Implements IMhcPage.ClickRow
        Dim table = _ac.findElement(AspenChrome.iType.XPath, TableXPath(headerClass, headerContains))
        If table Is Nothing Then Return False
        Dim data = table.FindElements(OpenQA.Selenium.By.XPath("./tbody/tr")).Skip(1).ToList()
        If dataIndex < 0 OrElse dataIndex >= data.Count Then Return False
        Dim cells = data(dataIndex).FindElements(OpenQA.Selenium.By.TagName("td"))
        If cellIndex < 0 OrElse cellIndex >= cells.Count Then Return False
        Dim link = cells(cellIndex).FindElements(OpenQA.Selenium.By.TagName("a")).FirstOrDefault()
        If link Is Nothing Then Return False
        link.Click()
        Return True
    End Function

    Public Function ClickRowHref(headerClass As String, headerContains As String, dataIndex As Integer, hrefPart As String) As Boolean Implements IMhcPage.ClickRowHref
        Dim table = _ac.findElement(AspenChrome.iType.XPath, TableXPath(headerClass, headerContains))
        If table Is Nothing Then Return False
        Dim data = table.FindElements(OpenQA.Selenium.By.XPath("./tbody/tr")).Skip(1).ToList()
        If dataIndex < 0 OrElse dataIndex >= data.Count Then Return False
        Dim link = data(dataIndex).FindElements(OpenQA.Selenium.By.TagName("a")).
            FirstOrDefault(Function(a) If(a.GetAttribute("href"), "").IndexOf(hrefPart, StringComparison.OrdinalIgnoreCase) >= 0)
        If link Is Nothing Then link = data(dataIndex).FindElements(OpenQA.Selenium.By.TagName("a")).FirstOrDefault()
        If link Is Nothing Then Return False
        link.Click()
        Return True
    End Function

    Public Sub SetDatePart(prefix As String, part As String, value As String) Implements IMhcPage.SetDatePart
        _ac.setValueJs(AspenChrome.iType.Name, prefix & part, value)
    End Sub

    Public Function OpenSearchTab(xpath As String) As Boolean Implements IMhcPage.OpenSearchTab
        _searchTab = _ac.clickOpenNewTabAndSwitch(AspenChrome.iType.XPath, xpath)
        Return Not String.IsNullOrEmpty(_searchTab)
    End Function

    Public Sub CloseSearchTab() Implements IMhcPage.CloseSearchTab
        _ac.CloseTabAndSwitchBack(_searchTab)
        _searchTab = ""
    End Sub

    Private Shared Function KindOf(kind As String) As AspenChrome.iType
        Select Case kind
            Case "id" : Return AspenChrome.iType.ID
            Case "xpath" : Return AspenChrome.iType.XPath
            Case "class" : Return AspenChrome.iType.ClassName
            Case "link" : Return AspenChrome.iType.LinkText
            Case Else : Return AspenChrome.iType.Name
        End Select
    End Function

    Private Shared Function TableXPath(headerClass As String, headerContains As String) As String
        Return "//table[tbody/tr[1]/td[@class='" & headerClass & "' and contains(normalize-space(), '" & headerContains & "')]]"
    End Function
End Class
