Imports ManCareGrindr.AspenChrome

Public Class PWSClaimHandler
    Implements IClaimHandler

    Private Const URL_LOGIN As String = "https://gpos.o2ixchange.com/gpos/login"
    Private Const URL_VISIT As String = "https://gpos.o2ixchange.com/gpos/visit-record"

    Public ReadOnly Property SchemePrefix As String Implements IClaimHandler.SchemePrefix
        Get
            Return "04"
        End Get
    End Property

    Public Function CanHandle(schemeNumber As String) As Boolean Implements IClaimHandler.CanHandle
        Return schemeNumber IsNot Nothing AndAlso schemeNumber.StartsWith("04")
    End Function

    Public Function Login(ac As AspenChrome, loginInfo As ManagedCareLogin) As Boolean Implements IClaimHandler.Login
        If loginInfo Is Nothing OrElse ac Is Nothing Then Return False
        Dim toLoad = If(loginInfo.ManagedCareNumber, "")
        If toLoad <> "" AndAlso ac.loadedPortal = toLoad Then Return True

        ac.Clear()
        ac.Nav(URL_LOGIN)
        If Not WaitForId(ac, "login-username-id", 20) Then Return False
        If loginInfo.UserID <> "" Then ac.setValue(iType.ID, "login-username-id", loginInfo.UserID)
        If loginInfo.Password <> "" Then ac.setValue(iType.ID, "login-password-id", loginInfo.Password)
        ac.click(iType.ID, "login-button-id")

        Dim phase = ""
        For i = 1 To 40
            Sleep(5)
            phase = PagePhase(ac)
            If phase = "otp" OrElse phase = "dash" Then Exit For
        Next
        If phase = "dash" Then Return FinishDashboard(ac, toLoad)
        If phase <> "otp" Then Return False
        If Not WaitForId(ac, "otp-id", 20) Then Return False
        If Not OTPService.SubmitLoginOtp(ac, toLoad, loginInfo.StoreID) Then Return False

        For i = 1 To 40
            Sleep(5)
            If PagePhase(ac) = "dash" Then Return FinishDashboard(ac, toLoad)
        Next
        Return False
    End Function

    Private Shared Function FinishDashboard(ac As AspenChrome, toLoad As String) As Boolean
        For i = 1 To 16
            Sleep(5)
            If ac.findElement(iType.ID, "apa-button-back-id") IsNot Nothing Then
                ac.click(iType.ID, "apa-button-back-id")
                Sleep(5)
                Exit For
            End If
        Next
        ac.Nav(URL_VISIT)
        For i = 1 To 30
            Sleep(5)
            Dim href = PageText(ac, "return location.href || '';")
            If href.IndexOf("/gpos/visit-record", StringComparison.OrdinalIgnoreCase) >= 0 Then
                If Not PwsDrugScrape.OpenDraftClaim(ac) Then Return False
                ac.loadedPortal = toLoad
                Return True
            End If
        Next
        Return False
    End Function

    Public Function SelectPatient(ac As AspenChrome, claim As ManagedCareClaim) As SelectPatientResult Implements IClaimHandler.SelectPatient
        Return SelectPatientResult.Fail
    End Function

    Public Function FillClaim(ac As AspenChrome, claim As ManagedCareClaim) As ClaimResult Implements IClaimHandler.FillClaim
        Return ClaimResult.Failed
    End Function

    Public Function IngestVisitId(ac As AspenChrome, claim As ManagedCareClaim) As Boolean Implements IClaimHandler.IngestVisitId
        Return False
    End Function

    Private Shared Function WaitForId(ac As AspenChrome, id As String, tries As Integer) As Boolean
        For i = 1 To tries
            If ac.findElement(iType.ID, id) IsNot Nothing Then Return True
            Sleep(5)
        Next
        Return False
    End Function

    Private Shared Function PagePhase(ac As AspenChrome) As String
        Dim href = PageText(ac, "return location.href || '';")
        If href.IndexOf("otp-login", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "otp"
        If href.IndexOf("/gpos/login", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "login"
        If href.IndexOf("/gpos/dashboard", StringComparison.OrdinalIgnoreCase) < 0 Then Return ""
        Dim mark = PageText(ac,
            "var title=document.title||'';" &
            "var welcome=document.querySelector('pw-welcome-header');" &
            "var link=document.querySelector('a.nav-link[href=""/gpos/dashboard""]');" &
            "var active=link&&link.className.indexOf('active')>=0;" &
            "return (title.indexOf('Dashboard')>=0||welcome||active)?'yes':'no';")
        If mark = "yes" Then Return "dash"
        Return ""
    End Function

    Private Shared Function PageText(ac As AspenChrome, script As String) As String
        Try
            Return Convert.ToString(ac.jsExecute(script))
        Catch
            Return ""
        End Try
    End Function
End Class
