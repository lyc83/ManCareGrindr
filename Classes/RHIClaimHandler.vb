Imports ManCareGrindr.AspenChrome

Public Class RHIClaimHandler
    Implements IClaimHandler

    Private Const URL_LOGIN As String = "https://rafflesone.rafflesmedical.com/ACBilling/Login"
    Private Const URL_SEARCH As String = "https://rafflesone.rafflesmedical.com/ACBilling/TPA/Search/Patient"

    Public ReadOnly Property SchemePrefix As String Implements IClaimHandler.SchemePrefix
        Get
            Return "08"
        End Get
    End Property

    Public Function CanHandle(schemeNumber As String) As Boolean Implements IClaimHandler.CanHandle
        Return schemeNumber = "08B"
    End Function

    Public Function Login(ac As AspenChrome, loginInfo As ManagedCareLogin) As Boolean Implements IClaimHandler.Login
        If loginInfo Is Nothing OrElse ac Is Nothing Then Return False
        Dim toLoad = If(loginInfo.ManagedCareNumber, "")
        If toLoad <> "" AndAlso ac.loadedPortal = toLoad Then Return True

        Dim detail = loginInfo.Scheme?.ManagedCareDetail
        Dim url = If(detail Is Nothing OrElse String.IsNullOrWhiteSpace(detail.LoginURL), URL_LOGIN, detail.LoginURL.Trim())
        ac.Clear()
        ac.Nav(url)

        Dim userName = ElementName(detail?.LoginIDElement, "UserName")
        Dim password = ElementName(detail?.LoginPwdElement, "Password")
        Dim submit = ElementName(detail?.LoginSubmitElement, "btnLogin")
        Dim submitType = ElementType(detail?.LoginSubmitElement, iType.ID)

        If loginInfo.UserID <> "" Then ac.setValue(iType.Name, userName, loginInfo.UserID)
        If loginInfo.Password <> "" Then ac.setValue(iType.Name, password, loginInfo.Password)
        ac.click(iType.ID, "details-button", True)
        ac.click(iType.ID, "proceed-link", True)
        ac.click(submitType, submit)

        For i = 1 To 30
            Sleep(5)
            Dim err = PageText(ac, "var t=''; document.querySelectorAll('.field-validation-error').forEach(function(n){ t += (n.textContent||''); }); return t;")
            If err.Trim() <> "" Then Return False
            Dim href = PageText(ac, "return location.href || '';")
            If href <> "" AndAlso href.IndexOf("/ACBilling/Login", StringComparison.OrdinalIgnoreCase) < 0 Then
                ac.loadedPortal = toLoad
                Return True
            End If
        Next
        Return False
    End Function

    Public Function SelectPatient(ac As AspenChrome, claim As ManagedCareClaim) As SelectPatientResult Implements IClaimHandler.SelectPatient
        If ac Is Nothing OrElse claim Is Nothing OrElse String.IsNullOrWhiteSpace(claim.NRIC) Then Return SelectPatientResult.Fail
        Dim nric = claim.NRIC.Trim().ToUpperInvariant()
        ac.Nav(URL_SEARCH)
        Dim ready As Boolean = False
        For w = 1 To 10
            If ac.findElement(iType.ID, "SearchParameter_NRIC") IsNot Nothing Then
                ready = True
                Exit For
            End If
            Sleep(2)
        Next
        If Not ready Then Return SelectPatientResult.Fail
        ac.setValue(iType.ID, "SearchParameter_NRIC", nric)
        ac.click(iType.ID, "btnSearch")

        Dim listed As Boolean = False
        For i = 1 To 40
            Sleep(5)
            Dim href = PageText(ac, "return location.href || '';")
            If href.IndexOf("/TPA/Search/PatientList", StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            Dim links = PageText(ac, "return document.querySelectorAll('#myTable a.lnkNewClaim').length;")
            If links <> "" AndAlso links <> "0" Then
                listed = True
                Exit For
            End If
        Next
        If Not listed Then Return SelectPatientResult.Fail

        Dim safe = nric.Replace("'", "")
        Dim clicked = PageText(ac,
            "var nric='" & safe & "';" &
            "var rows=document.querySelectorAll('#myTable tbody tr');" &
            "for (var i=0;i<rows.length;i++){" &
            "  var cells=rows[i].querySelectorAll('td');" &
            "  var id=cells.length>1?(cells[1].textContent||'').replace(/\s/g,'').toUpperCase():'';" &
            "  if (id===nric){ var a=rows[i].querySelector('a.lnkNewClaim'); if(a){ a.click(); return 'clicked'; } }" &
            "}" &
            "if (rows.length===1){ var only=rows[0].querySelector('a.lnkNewClaim'); if(only){ only.click(); return 'clicked'; } }" &
            "return '';")
        If clicked <> "clicked" Then Return SelectPatientResult.Fail

        For i = 1 To 40
            Sleep(5)
            Dim href = PageText(ac, "return location.href || '';")
            If href.IndexOf("NewOutpatientClaim", StringComparison.OrdinalIgnoreCase) >= 0 Then Return SelectPatientResult.Success
        Next
        Return SelectPatientResult.Fail
    End Function

    Public Function FillClaim(ac As AspenChrome, claim As ManagedCareClaim) As ClaimResult Implements IClaimHandler.FillClaim
        Return ClaimResult.Failed
    End Function

    Public Function IngestVisitId(ac As AspenChrome, claim As ManagedCareClaim) As Boolean Implements IClaimHandler.IngestVisitId
        Return False
    End Function

    Private Shared Function ElementName(stored As String, fallback As String) As String
        If String.IsNullOrWhiteSpace(stored) OrElse stored.Length < 3 Then Return fallback
        Return stored.Substring(2)
    End Function

    Private Shared Function ElementType(stored As String, fallback As iType) As iType
        If String.IsNullOrWhiteSpace(stored) Then Return fallback
        Dim parsed As iType
        If [Enum].TryParse(stored.Substring(0, 1), parsed) Then Return parsed
        Return fallback
    End Function

    Private Shared Function PageText(ac As AspenChrome, script As String) As String
        Try
            Return Convert.ToString(ac.jsExecute(script))
        Catch
            Return ""
        End Try
    End Function
End Class
