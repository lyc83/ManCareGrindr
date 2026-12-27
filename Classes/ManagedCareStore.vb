Imports System.Data.SqlClient
Imports System.Text
Imports ManCareGrindr.AspenChrome

Public Class ManagedCareLogin
    ' "auth" is a rejected password. "csrf" means the sign-in page was the csrf screen after the retries.
    Public LastLoginError As String

    Public ReadOnly Property Scheme As ManagedCareScheme
        Get
            Return schemes.FirstOrDefault(Function(x) x.Number = ManagedCareNumber)
        End Get
    End Property
    Public ReadOnly Property SchemeCode As String
        Get
            If Scheme Is Nothing Then Return ""
            Return Scheme.Code
        End Get
    End Property
    Public ReadOnly Property Group As ManagedCareGroup
        Get
            Return Scheme.ManagedCareGroup
        End Get
    End Property
    Public ReadOnly Property GroupID As Integer
        Get
            Return Group.ID
        End Get
    End Property
    Public Function LoginChrome(ByRef ac As AspenChrome, Optional force As Boolean = False) As Boolean
        If ManagedCareNumber IsNot Nothing AndAlso (ManagedCareNumber.StartsWith("03") OrElse ManagedCareNumber = "08B" OrElse ManagedCareNumber.StartsWith("04")) Then
            Dim storeFhn As Store = stores.FirstOrDefault(Function(x) x.StoreID = StoreID)
            If storeFhn Is Nothing Then Return False
            If force Then ac.loadedPortal = ""
            Dim handler = ClaimHandlerFactory.GetHandler(ManagedCareNumber)
            If handler Is Nothing Then Return False
            Return handler.Login(ac, Me)
        End If

        Dim store As Store = stores.FirstOrDefault(Function(x) x.StoreID = StoreID)
        If store Is Nothing Then Return False
        Dim toLoad As String = ManagedCareNumber
        If Not force AndAlso ac.loadedPortal = toLoad Then Return True

        Dim detail As ManagedCareDetail = Scheme.ManagedCareDetail
        If detail Is Nothing Then Return False
        If detail.LoginURL Is Nothing OrElse detail.LoginURL.Trim = "" Then Return False

        'If Not ac.IsOpen Then ac = New AspenChrome("", Me.Width, ssY - Me.Height, ssX - Width, 0)
        LastLoginError = ""
        If ManagedCareNumber IsNot Nothing AndAlso ManagedCareNumber.StartsWith("01") Then
            Dim csrfTries = 0
            Do
                Dim landed = SubmitMhcLogin(ac, detail)
                If landed = 1 Then Exit Do
                If landed <> -1 Then Return False
                csrfTries += 1
                Logger.Log(If(ManagedCareNumber, "01"), StoreID, "login csrf")
                If csrfTries >= 3 Then
                    LastLoginError = "csrf"
                    Return False
                End If
            Loop
        Else
            SubmitPortalLogin(ac, detail)
            Sleep(5)
        End If

        Dim a As String = ac.getText(iType.ClassName, "LastMsg").RemoveWhiteSpace
        If a = "Authentication Fail." Then
            LastLoginError = "auth"
            Return False
        End If
        ac.click(iType.Name, "CancelAction", True)

        If ManagedCareNumber.Left(2) = "01" And ManagedCareNumber <> "01A" Then
            Dim url As String = "https://www.mhcasia.net/mhc/SwitchSystem.ec?url="
            Select Case ManagedCareNumber.Right(1)
                Case "B" : url &= "https://www.pcpcare.com"
                Case "C" : url &= "https://www.myglobalbenefit.com"
                Case "D" : url &= "https://www.mhc-imedicare.com"
                Case "E" : url &= "https://www.qbeprimarycare.com"
                Case "F" : url &= "https://www.clcare.com"
                Case "G" : url &= "https://www.aiaclinic.com"
                Case "H" : url &= "https://www.fwdclinic.com"
                Case "I" : url &= "https://phi.mhcasia.net"
                Case "J" : url &= "https://ge.mhcasia.net/ge/"
                Case "K" : url &= "https://www.mhcasia.net/mhc/"
            End Select
            ac.Nav(url)
        End If
        ac.click(iType.ID, "details-button", True)
        ac.click(iType.ID, "proceed-link", True)

        If {"03", "05"}.Contains(ManagedCareNumber.Left(2)) Then
            Dim success = OTPService.SubmitLoginOtp(ac, ManagedCareNumber, StoreID)
            ac.AcceptAlert()
            If success Then ac.loadedPortal = toLoad
            Return success
        End If

        ac.loadedPortal = toLoad
        Return True
    End Function

    Private Function SubmitMhcLogin(ac As AspenChrome, detail As ManagedCareDetail) As Integer
        SubmitPortalLogin(ac, detail)
        If OnPasswordPrompt(ac) Then
            Logger.Log(If(ManagedCareNumber, "01"), StoreID, "login password later")
            ac.click(iType.Name, "CancelAction", True)
        End If
        Return WaitForMhcAnnouncements(ac)
    End Function

    Private Sub SubmitPortalLogin(ac As AspenChrome, detail As ManagedCareDetail)
        ac.Clear()
        ac.Nav(detail.LoginURL)
        Dim weID As New ManagedCareWebElement(detail.LoginIDElement)
        Dim wePW As New ManagedCareWebElement(detail.LoginPwdElement)
        Dim weSub As New ManagedCareWebElement(detail.LoginSubmitElement)
        If UserID <> "" AndAlso weID.Name <> "" Then ac.setValue(weID.Type, weID.Name, UserID)
        If Password <> "" AndAlso wePW.Name <> "" Then ac.setValue(wePW.Type, wePW.Name, Password)
        ac.click(weSub.Type, weSub.Name)
    End Sub

    Private Function OnPasswordPrompt(ac As AspenChrome) As Boolean
        Dim url = PageUrl(ac)
        Return url.IndexOf("LoginSubmit.ec", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
            url.IndexOf("ClinicNotificationAction.ec", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Function PageUrl(ac As AspenChrome) As String
        Try
            Return If(ac.chrome.Url, "")
        Catch
            Return ""
        End Try
    End Function

    ' 1 when the announcements document has loaded, -1 on csrf, 0 when the wait ends without either.
    Private Function WaitForMhcAnnouncements(ac As AspenChrome) As Integer
        Dim deadline = DateTime.UtcNow.AddSeconds(40)
        Do
            If PageSaysCsrf(ac) Then Return -1
            If PageUrl(ac).IndexOf("Announcement", StringComparison.OrdinalIgnoreCase) >= 0 AndAlso PageSettled(ac) Then Return 1
            If DateTime.UtcNow >= deadline Then Return 0
            Threading.Thread.Sleep(200)
        Loop
    End Function

    ' readyState complete is the load event. Images are not loaded, so this is not held by announcement pictures.
    Private Function PageSettled(ac As AspenChrome) As Boolean
        Try
            Dim state = If(ac.jsExecute("return document.readyState;"), "").ToString()
            Return state = "complete"
        Catch
            Return False
        End Try
    End Function

    Private Function PageSaysCsrf(ac As AspenChrome) As Boolean
        Try
            Dim msg = ac.getText(iType.ClassName, "LastMsg")
            Return msg IsNot Nothing AndAlso msg.IndexOf("csrf detected", StringComparison.OrdinalIgnoreCase) >= 0
        Catch
            Return False
        End Try
    End Function

End Class

Public Class ManagedCareWebElement
    Public Type As iType
    Public Name As String
    Public Sub New(conjStr As String)
        If conjStr.RemoveWhiteSpace = "" Then Return
        Type = conjStr.Substring(0, 1)
        Name = conjStr.Substring(2)
    End Sub
End Class