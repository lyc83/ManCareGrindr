Imports System.Data.SqlClient
Imports System.Diagnostics
Imports System.Globalization
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq
Imports ManCareGrindr.AspenChrome

Public Class FHNClaimHandler
    Implements IClaimHandler

    Private Const URL_FHN_PATIENTLIST As String = "https://doctor.fhn3.com/patient_list"

    Private fhnLogBroken As Boolean

    Public ReadOnly Property SchemePrefix As String Implements IClaimHandler.SchemePrefix
        Get
            Return "03"
        End Get
    End Property

    Public Function CanHandle(schemeNumber As String) As Boolean Implements IClaimHandler.CanHandle
        Return schemeNumber IsNot Nothing AndAlso schemeNumber.StartsWith("03")
    End Function

    Public Function Login(ac As AspenChrome, loginInfo As ManagedCareLogin) As Boolean Implements IClaimHandler.Login
        If loginInfo Is Nothing OrElse ac Is Nothing Then
            FhnPwTrace.Fail(ac, Nothing, "login", "missing login or browser", If(loginInfo Is Nothing, 0, loginInfo.StoreID), If(loginInfo Is Nothing, "03", loginInfo.ManagedCareNumber))
            Return False
        End If
        Dim toLoad As String = If(loginInfo.ManagedCareNumber, "")
        FhnPwTrace.Step(ac, Nothing, "login-start", "scheme=" & toLoad, loginInfo.StoreID, toLoad)
        If toLoad <> "" AndAlso ac.loadedPortal = toLoad Then
            FhnPwTrace.Step(ac, Nothing, "login-skip", "already loaded", loginInfo.StoreID, toLoad)
            Return True
        End If

        Dim detail As ManagedCareDetail = loginInfo.Scheme?.ManagedCareDetail
        If detail Is Nothing OrElse String.IsNullOrWhiteSpace(detail.LoginURL) Then
            FhnPwTrace.Fail(ac, Nothing, "login", "missing login detail", loginInfo.StoreID, toLoad)
            Return False
        End If

        ac.Clear()
        Dim navOk = ac.Nav(detail.LoginURL)
        FhnPwTrace.Step(ac, Nothing, "login-nav", "ok=" & navOk.ToString(), loginInfo.StoreID, toLoad)

        Dim weID As New ManagedCareWebElement(detail.LoginIDElement)
        Dim wePW As New ManagedCareWebElement(detail.LoginPwdElement)
        Dim weSub As New ManagedCareWebElement(detail.LoginSubmitElement)

        If loginInfo.UserID <> "" AndAlso weID.Name <> "" Then
            ac.setValue(weID.Type, weID.Name, loginInfo.UserID)
        End If
        If loginInfo.Password <> "" AndAlso wePW.Name <> "" Then
            ac.setValue(wePW.Type, wePW.Name, loginInfo.Password)
        End If
        FhnPwTrace.Detail(ac, Nothing, "login-fields", "idField=" & weID.Name & " pwField=" & wePW.Name & " submit=" & weSub.Name, loginInfo.StoreID, toLoad)
        Dim loginClicked = ac.click(weSub.Type, weSub.Name)
        WaitForFhnReady(ac)
        FhnPwTrace.Step(ac, Nothing, "login-click", "clicked=" & loginClicked.ToString(), loginInfo.StoreID, toLoad)

        Dim otpClicked = ac.click(iType.ID, "appLoginOtp_0")
        WaitForFhnReady(ac)
        FhnPwTrace.Step(ac, Nothing, "login-otp-request", "clicked=" & otpClicked.ToString(), loginInfo.StoreID, toLoad)

        Dim auth As String = ac.getText(iType.ClassName, "LastMsg").RemoveWhiteSpace
        FhnPwTrace.Detail(ac, Nothing, "login-auth", "lastMsg=" & auth, loginInfo.StoreID, toLoad)
        If auth = "Authentication Fail." Then
            FhnPwTrace.Fail(ac, Nothing, "login", "authentication fail", loginInfo.StoreID, toLoad)
            Return False
        End If
        ac.click(iType.Name, "CancelAction", True)
        ac.click(iType.ID, "details-button", True)
        ac.click(iType.ID, "proceed-link", True)

        Dim success As Boolean = OTPService.SubmitLoginOtp(ac, toLoad, loginInfo.StoreID)
        ac.AcceptAlert()
        If success Then success = WaitForFhnLoginLanding(ac, loginInfo.StoreID, toLoad)
        If success Then ac.loadedPortal = toLoad
        If success Then
            FhnPwTrace.Step(ac, Nothing, "login-ok", "otp accepted", loginInfo.StoreID, toLoad)
        Else
            FhnPwTrace.Fail(ac, Nothing, "login", "otp failed", loginInfo.StoreID, toLoad)
        End If
        Return success
    End Function

    Private Function WaitForFhnLoginLanding(ac As AspenChrome, storeId As Integer, scheme As String) As Boolean
        Dim sw = Stopwatch.StartNew()
        For i As Integer = 1 To 40
            Dim state = ""
            Try
                Dim raw = ac.jsExecute("return (location.href||'') + '|' + (document.readyState||'') + '|' + (document.body ? '1' : '0') + '|' + ((document.querySelector('#headerBar')||{}).innerText||'');")
                If raw IsNot Nothing Then state = raw.ToString()
            Catch ex As Exception
                state = "wait-error " & ex.Message
            End Try
            Dim landed = state.Contains("|complete|1|") OrElse state.Contains("|interactive|1|")
            Dim stillOtp = state.IndexOf("mfa_loginRetrieveOtp", StringComparison.OrdinalIgnoreCase) >= 0 OrElse state.IndexOf("/app_login", StringComparison.OrdinalIgnoreCase) >= 0
            Dim welcome = state.IndexOf("Welcome", StringComparison.OrdinalIgnoreCase) >= 0
            If landed AndAlso Not stillOtp AndAlso welcome Then
                FhnPwTrace.Step(ac, Nothing, "login-landed", "ms=" & sw.ElapsedMilliseconds.ToString(), storeId, scheme)
                Return True
            End If
            Sleep(2)
        Next
        FhnPwTrace.Fail(ac, Nothing, "login-landed", "post-OTP page did not finish", storeId, scheme)
        Return False
    End Function

    Private Function FhnReadyState(ac As AspenChrome) As String
        Try
            Dim raw = ac.jsExecute("return (document.readyState||'') + '|' + (document.body ? '1' : '0') + '|' + (location.href||'');")
            If raw Is Nothing Then Return ""
            Return raw.ToString()
        Catch ex As Exception
            Return "wait-error " & ex.Message
        End Try
    End Function

    Private Function WaitForFhnReady(ac As AspenChrome, Optional polls As Integer = 40) As Boolean
        For i As Integer = 1 To polls
            Dim state = FhnReadyState(ac)
            If (state.StartsWith("complete|1|") OrElse state.StartsWith("interactive|1|")) AndAlso Not state.EndsWith("|") Then Return True
            Sleep(2)
        Next
        Return False
    End Function

    Private Function WaitForFhnTitle(ac As AspenChrome, ParamArray needles As String()) As String
        For i As Integer = 1 To 40
            WaitForFhnReady(ac, 5)
            Dim title = ac.getText(iType.ID, "pageTitle")
            If title <> "" Then
                For Each needle In needles
                    If title.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 Then Return title
                Next
            End If
            Sleep(2)
        Next
        Return ac.getText(iType.ID, "pageTitle")
    End Function

    Public Function SelectPatient(ac As AspenChrome, claim As ManagedCareClaim) As SelectPatientResult Implements IClaimHandler.SelectPatient
        If FhnSelectPatient(ac, claim) Then
            Return SelectPatientResult.Success
        End If
        Return SelectPatientResult.Fail
    End Function

    Public Function FillClaim(ac As AspenChrome, claim As ManagedCareClaim) As ClaimResult Implements IClaimHandler.FillClaim
        Dim code As Integer = FhnFillClaimInternal(ac, claim)
        If code = 1 Then Return ClaimResult.Success
        Return ClaimResult.Failed
    End Function

    Public Function IngestVisitId(ac As AspenChrome, claim As ManagedCareClaim) As Boolean Implements IClaimHandler.IngestVisitId
        ' FHN sets TPAID during fill/submit; nothing extra needed in most cases
        Return Not String.IsNullOrWhiteSpace(claim.TPAID)
    End Function

#Region "Select Patient"

    Private Function FhnSelectPatient(ac As AspenChrome, claim As ManagedCareClaim) As Boolean
        claim.Watch?.CheckAbort()
        Dim sw = Stopwatch.StartNew()
        ac.Nav(URL_FHN_PATIENTLIST)
        WaitForFhnReady(ac)
        NoteFhn(ac, claim, "patient-open", "patient_list", durationMs:=FhnMs(sw))
        FhnPwTrace.Step(ac, claim, "select-open", "patient_list")
        Logger.Log("03A", claim.StoreID, $"Searching - Patient {claim.NRIC} / {claim.MemberID} ({claim.PatientName})")

        Dim patientIDs As String() = {claim.NRIC, claim.MemberID}
        Dim errMsg As String = ""

        For Each pID In patientIDs
            If String.IsNullOrWhiteSpace(pID) Then Continue For
            Dim idKind = If(String.Equals(pID, claim.NRIC, StringComparison.OrdinalIgnoreCase), "nric", "member")

            Logger.Log("03A", claim.StoreID, $"Searching - By {pID}")

            sw.Restart()
            Dim idReady As Boolean = False
            For w As Integer = 1 To 10
                If ac.findElement(iType.Name, "patient.idn") IsNot Nothing Then
                    idReady = True
                    Exit For
                End If
                Sleep(2)
            Next
            If Not idReady Then
                NoteFhn(ac, claim, "patient-miss", "kind=" & idKind & " no-field", durationMs:=FhnMs(sw))
                FhnPwTrace.Fail(ac, claim, "select-field", "kind=" & idKind & " no-field")
                errMsg &= pID & ":no-field"
                Continue For
            End If
            sw.Restart()
            Dim idSet = FhnWriteInput(ac, "patient.idn", pID)
            NoteFhn(ac, claim, "patient-idn", "kind=" & idKind & " set=" & idSet, durationMs:=FhnMs(sw))
            NoteFhn(ac, claim, "patient-datepicker", "kind=" & idKind & " hit=skipped")

            Dim visitDateAsString As String = claim.VisitDate.ToString("dd MMM yyyy HH:mm").Replace("Sept", "Sep")
            sw.Restart()
            ac.setValueJSE(iType.Name, "patient.visitDateTimeStr", visitDateAsString)
            NoteFhn(ac, claim, "patient-date", "kind=" & idKind & " " & visitDateAsString, durationMs:=FhnMs(sw))

            sw.Restart()
            Dim submitted = ac.click(iType.ID, "patientSearch_0")
            WaitForFhnReady(ac)
            NoteFhn(ac, claim, "patient-verify", "kind=" & idKind & " clicked=" & submitted, durationMs:=FhnMs(sw))
            NoteFhn(ac, claim, "patient-result", "kind=" & idKind, body:=FhnPatientSnap(ac))
            FhnPwTrace.Step(ac, claim, "select-verify", "kind=" & idKind & " clicked=" & submitted.ToString())

            Dim ID_SELECT_COMPANY As String = "patientRetrieve_0"
            Dim XP_REGISTER_PATIENT As String = "//input[@type='submit' and @value='Register']"
            Dim sawCompany As Boolean = False

            For i As Integer = 0 To 9
                If ac.elementExists(iType.XPath, XP_REGISTER_PATIENT) Then
                    NoteFhn(ac, claim, "patient-hit", "register kind=" & idKind & " i=" & i)
                    Logger.Log("03A", claim.StoreID, $"Register - By {pID}")
                    ac.click(iType.XPath, XP_REGISTER_PATIENT, True)
                    WaitForFhnReady(ac)
                    FhnPwTrace.Step(ac, claim, "select-register", "kind=" & idKind)

                    Dim dupe As String = ac.getText(iType.ID, "duplicatePatientCheckDialog")
                    If dupe.Contains("duplicate") Then
                        Dim dupeVisitInfo As String = dupe.RegexFirstCapGrp("\[(.*?)\]")
                        If dupeVisitInfo IsNot Nothing Then
                            Dim dupeVisitNumber = dupeVisitInfo.Split(",")(0)
                            Logger.Log("03A", claim.StoreID, $"Register - Found duplicate - {dupeVisitNumber}")
                            ac.Nav($"https://doctor.fhn3.com/visit_retrieve?visit.visitId={dupeVisitNumber}")
                            WaitForFhnReady(ac)
                        End If
                    End If

                    Dim title As String = WaitForFhnTitle(ac, "Edit Visit", "View Visit")
                    If title.Contains("Edit Visit") Then
                        If Not FhnLeaveRegisterPage(ac, claim, title) Then
                            Logger.Log("03A", claim.StoreID, "Register - Failed retrieve")
                            FhnPwTrace.Fail(ac, claim, "select-retrieve", "could not open retrieve for " & title)
                            Return False
                        End If
                        Logger.Log("03A", claim.StoreID, "Register - Success")
                        FhnPwTrace.Step(ac, claim, "select-ok", "edit visit")
                        Return True
                    ElseIf title.Contains("View Visit") Then
                        claim.TPAID = ac.getText(iType.ID, "pageTitle").RegexFirstCapGrp("View Visit: (.*)").RemoveWhiteSpace
                        claim.Amount = GetFhnClaimAmount(ac)
                        claim.MarkClaimDone()
                        Logger.Log("03A", claim.StoreID, "Register - Failed 001")
                        FhnPwTrace.Fail(ac, claim, "select-view", "landed on view visit")
                        Return False
                    Else
                        Logger.Log("03A", claim.StoreID, "Register - Failed 002")
                        FhnPwTrace.Fail(ac, claim, "select-title", "title=" & title)
                        Return False
                    End If

                ElseIf ac.elementExists(iType.ID, ID_SELECT_COMPANY) Then
                    If Not sawCompany Then
                        sawCompany = True
                        NoteFhn(ac, claim, "patient-hit", "company kind=" & idKind & " i=" & i, body:=FhnPatientSnap(ac))
                    End If
                    Logger.Log("03A", claim.StoreID, "Register - Need select Company")
                    FhnSelectCompany(ac, claim)
                    WaitForFhnReady(ac)
                Else
                    Sleep(2)
                End If
            Next

            NoteFhn(ac, claim, "patient-miss", "kind=" & idKind & " pollCap=10", body:=FhnPatientSnap(ac))
            errMsg &= pID & ":" & ac.getTextParseTags(iType.ClassName, "errorMessage")
        Next

        errMsg = CleanFhnErrorMessage(errMsg)
        If errMsg = "" Then errMsg = "Unknown Error"
        claim.MarkClaimFailed(errMsg)
        FhnPwTrace.Fail(ac, claim, "select-fail", errMsg)
        Return False
    End Function

    Private Sub FhnSelectCompany(ac As AspenChrome, claim As ManagedCareClaim)
        Dim coylist As New List(Of String)
        Dim regDone As Boolean = False
        For i As Integer = 0 To 9
            Dim coy As String = ac.getText(iType.XPath, $"//*[@id='patientRetrieve']/table/tbody/tr[2]/td/table/tbody/tr[{i + 2}]/td[4]")
            If coy.Trim.ToUpper = claim.CompanyName.Trim.ToUpper Then
                ac.click(iType.XPath, $"//*[@id='patientRetrieve']/table/tbody/tr[2]/td/table/tbody/tr[{i + 2}]/td[8]/div/input")
                regDone = True
                Exit For
            End If
            coylist.Add(coy)
        Next
        If Not regDone Then
            For Each coy In coylist
                If FuzzyMatch(coy, claim.CompanyName) Then
                    Logger.Log("03A", claim.StoreID, $"Register - Selected {coy} for {claim.CompanyName}")
                    ac.click(iType.ID, $"patientRetrieve_{Array.IndexOf(coylist.ToArray, coy)}")
                    Exit For
                End If
            Next
        End If
    End Sub

    Private Function GetFhnClaimAmount(ac As AspenChrome) As Decimal
        Dim amount As String = ac.getTextParseTags(iType.XPath, "//td[@class='tdLabel' and normalize-space()='Claim Amount']/following-sibling::td[@class='tdValueR'][1]")
        If IsNumeric(amount) Then Return CDec(amount)
        Return 0
    End Function

    Private Function CleanFhnErrorMessage(errMsg As String) As String
        Return errMsg.
            Replace("If this is HSBC Life Shield patients, please render preferred rates shown HERE and collect cash from member.", "").
            Replace("If this is a AIA member, call 24/7 AIA Contact Centre for member verification, 6248 8328.", "").
            Replace("If it is an AETNA member, simply Register patient and extend cashless visit. Register at Section B) Register AETNA Patient Manually. For further clarification, call +65 6672 5678", "").
            Replace("If it not an AETNA member, please render corporate rates and collect total cost from patient or call +65 6333 3636 (option 0) for further clarifications", "")
    End Function

#End Region

#Region "Fill Claim"

    Private Function FhnFillClaimInternal(ac As AspenChrome, claim As ManagedCareClaim) As Integer
        Logger.Log("03A", claim.StoreID, "FillClaim - Start")
        FhnPwTrace.Step(ac, claim, "fill-start", "begin")

        Dim claimableEntries = claim.InvoiceItemEntries.
            Where(Function(x) Not unclaimableItemIDs.Contains(x.ItemID) AndAlso x.Item.IsManagedCare).ToList()

        Dim missing As String = "Not Claimable - "
        missing &= GetStrMissing(claimableEntries.Where(Function(x) x.ItemType = 0 AndAlso x.Quantity > 0 AndAlso x.DrugFHN Is Nothing).ToList())
        Dim drugs = claimableEntries.Where(Function(x) x.ItemType = ItemType.Medication AndAlso x.Quantity > 0 AndAlso x.DrugFHN IsNot Nothing).ToList()
        missing &= GetStrMissing(claimableEntries.Where(Function(x) {5, 9}.Contains(x.ItemType) AndAlso x.Quantity > 0 AndAlso x.ProcFHN Is Nothing AndAlso FhnExpectsClaim(x)).ToList())
        Dim procs = claimableEntries.Where(Function(x) (x.ItemType = ItemType.Procedure Or x.ItemType = ItemType.Investigation) AndAlso x.Quantity > 0 AndAlso x.ProcFHN IsNot Nothing).ToList()

        If claim.Visit.VisitDiagnoses Is Nothing Then
            claim.MarkClaimFailed("No Diagnoses Selected!")
            FhnPwTrace.Fail(ac, claim, "fill-dx", "no diagnoses")
            Return 0
        End If

        Dim missingDiagnoses As String = ""
        For Each d In claim.Visit.VisitDiagnoses
            If d.DiagnosisFHN Is Nothing Then
                missingDiagnoses &= $"MISSING DX - {d.DiagCode}  "
            End If
        Next
        If missingDiagnoses <> "" Then
            claim.MarkClaimFailed(missingDiagnoses)
            FhnPwTrace.Fail(ac, claim, "fill-dx", missingDiagnoses)
            Return 0
        End If

        Dim drugDiags = drugs.Where(Function(x) x.DrugFHN.Custom1 <> "").Select(Function(x) x.DrugFHN.Custom1)
        Dim diagDiags = claim.Visit.VisitDiagnoses.Select(Function(x) x.DiagnosisFHN.Code)
        Dim diagList As New List(Of DiagnosisFHN)
        For Each diag In drugDiags.Concat(diagDiags).Distinct()
            Dim fd = GetFhnDiag(diag)
            If fd IsNot Nothing Then diagList.Add(fd)
        Next

        Dim success As Boolean = False
        Dim hook As String = InstallFhnHook(ac)
        NoteFhn(ac, claim, "fill-start", "hook=" & hook & " " & FhnPageNote(ac), body:=FhnPageFacts(ac))
        Dim isBlue As Boolean = False
        If Not FhnBlueCheck(ac, claim, isBlue) Then Return 0
        For retry As Integer = 1 To 3
            InstallFhnHook(ac)
            claim.Watch?.CheckAbort()
            Dim failures As Integer = 0
            FhnFillDiagnosis(ac, claim, diagList)
            FlushFhnCalls(ac, claim, "diagnosis")
            If retry = 1 Then claim.Watch?.Hold("Drugs")
            claim.Watch?.CheckAbort()
            If Not FhnFillDrugs(ac, claim, drugs, retry, isBlue) Then failures += 1
            FlushFhnCalls(ac, claim, "drugs")
            If retry = 1 Then claim.Watch?.Hold("Procedures")
            claim.Watch?.CheckAbort()
            If Not FhnFillProcedures(ac, claim, procs, isBlue) Then failures += 1
            FlushFhnCalls(ac, claim, "procedures")
            FhnPwTrace.Detail(ac, claim, "fill-retry", "retry=" & retry.ToString() & " failures=" & failures.ToString())
            If failures > 0 Then
                NoteFhn(ac, claim, "refresh", "retry=" & retry & " failures=" & failures)
                FlushFhnCalls(ac, claim, "before-refresh")
                FhnReloadSameVisit(ac, claim)
            Else
                success = True
                Exit For
            End If
        Next

        If Not success Then
            FhnPwTrace.Fail(ac, claim, "fill-retry", "three fill attempts failed")
            Return 0
        End If

        Dim conTotal As Decimal = ac.getValue(iType.ID, "patientContractConsultPrice")
        Dim medTotal As Decimal = FhnGetDrugTotal(ac, drugs.Count)
        Dim prcTotal As Decimal = FhnGetProcTotal(ac, procs.Count)

        If conTotal + medTotal + prcTotal < 12 Then
            NoteFhn(ac, claim, "consult-floor", "con=" & conTotal & " med=" & medTotal & " prc=" & prcTotal)
            Dim zeroConsultSelected As Boolean = False
            While Not zeroConsultSelected
                zeroConsultSelected = ac.selectDropOption(iType.ID, "patientContractConsultPrice", "0")
            End While
            FhnFillDiagnosis(ac, claim, diagList)
            FhnEnsureConsultationOnly(ac, claim)
            FlushFhnCalls(ac, claim, "consult-floor")
        End If

        claim.Watch?.Hold("Submit")
        claim.Watch?.CheckAbort()
        Dim saved = ac.click(iType.ID, "saveVisitButton")
        WaitForFhnTitle(ac, "View Visit")
        FhnPwTrace.Step(ac, claim, "save-click", "clicked=" & saved.ToString())
        Dim submittedVisit = ac.click(iType.ID, "visitActionSubmit")
        WaitForFhnReady(ac)
        FhnPwTrace.Step(ac, claim, "submit-click", "clicked=" & submittedVisit.ToString())
        NoteFhn(ac, claim, "save-click", "saveVisitButton then visitActionSubmit", body:=FhnPageFacts(ac))

        Dim message As String = ""
        Dim lastMessage As String = ""
        Dim submitSuccess As Boolean = False
        For i As Integer = 0 To 20
            message = ac.getText(iType.XPath, "//*[@id='main']/table/tbody/tr/td/div[1]/ul/li/span")
            If message <> lastMessage AndAlso message <> "" Then
                NoteFhn(ac, claim, "save-poll", "i=" & i & " " & message)
                FhnPwTrace.Detail(ac, claim, "submit-poll", "i=" & i.ToString() & " " & message)
                lastMessage = message
            End If
            If message.Contains("submitted successfully") Then
                submitSuccess = True
                Exit For
            End If
            Sleep(2)
        Next
        FlushFhnCalls(ac, claim, "save")
        NoteFhn(ac, claim, "save-result", "success=" & submitSuccess & " " & message)

        If submitSuccess Then
            WaitForFhnTitle(ac, "View Visit")
            claim.TPAID = ac.getText(iType.ID, "pageTitle").RegexFirstCapGrp("View Visit: (.*)").RemoveWhiteSpace
            claim.Amount = GetFhnClaimAmount(ac)
            If missing <> "Not Claimable - " Then claim.Remarks &= missing
            claim.MarkClaimDone()
            FhnPwTrace.Step(ac, claim, "submit-ok", "visit=" & If(claim.TPAID, "") & " amount=" & If(claim.Amount.HasValue, claim.Amount.Value.ToString(), ""))
            Return 1
        Else
            Dim notice As String = ac.getTextParseTags(iType.ClassName, "noticeMessage")
            If notice <> "" Then claim.MarkClaimFailed(notice)
            FhnPwTrace.Fail(ac, claim, "submit-fail", If(notice <> "", notice, message))
            Return 0
        End If
    End Function

    Private Sub FhnFillDiagnosis(ac As AspenChrome, claim As ManagedCareClaim, diagList As List(Of DiagnosisFHN))
        Dim hasChronic As Boolean = False
        For i = 0 To diagList.Count - 1
            If diagList(i).DiagType IsNot Nothing AndAlso diagList(i).DiagType.Contains("Chronic") Then hasChronic = True
            If FhnDiagnosisAlreadyOnVisit(ac, diagList(i).Code) Then
                FhnPwTrace.Detail(ac, claim, "fill-diag", "code=" & diagList(i).Code & " skip=already-on-visit")
                Continue For
            End If
            Dim row = FhnNextEmptyDiagnosisRow(ac)
            If row < 0 Then
                row = FhnDiagRowCount(ac)
                Dim added = FhnAddRow(ac, "diagCount", "diagDescr_" & row.ToString(), $"visit.diagnosisList[{row}].descr")
                NoteFhn(ac, claim, "diag-add", "called=" & added & " index=" & row, diagList(i).Code)
            End If
            Dim sw = Stopwatch.StartNew()
            Dim wantChronic = diagList(i).DiagType IsNot Nothing AndAlso diagList(i).DiagType.Contains("Chronic")
            Dim probe = FhnProbeWriteDiagnosis(ac, row, diagList(i).Code, wantChronic)
            Dim icdNow = ac.getValue(iType.Name, $"visit.diagnosisList[{row}].icdId")
            Dim committed = ""
            If String.IsNullOrWhiteSpace(icdNow) Then
                committed = FhnCommitAutocomplete(ac, $"visit.diagnosisList[{row}].descr", diagList(i).Code, 1000)
                icdNow = ac.getValue(iType.Name, $"visit.diagnosisList[{row}].icdId")
            End If
            NoteFhn(ac, claim, "diag-set",
                    "ms=" & sw.ElapsedMilliseconds &
                    " probe=" & probe &
                    If(committed = "", "", " fallback=" & committed) &
                    " icdId=" & icdNow &
                    " type=" & diagList(i).DiagType,
                    diagList(i).Code,
                    durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)))
            FhnPwTrace.Detail(ac, claim, "fill-diag", "code=" & diagList(i).Code & " icdId=" & icdNow & " probe=" & probe)
            FlushFhnCalls(ac, claim, "diagnosis")
        Next
        If hasChronic Then ac.selectDropOption(iType.Name, "visit.illType.value", "002")
    End Sub

    Private Function FhnDiagRowCount(ac As AspenChrome) As Integer
        Dim raw = ac.getValue(iType.ID, "diagCount")
        Dim n As Integer
        If Integer.TryParse(raw, n) AndAlso n > 0 Then Return n
        Return 1
    End Function

    Private Function FhnDiagnosisAlreadyOnVisit(ac As AspenChrome, code As String) As Boolean
        If String.IsNullOrWhiteSpace(code) Then Return False
        Dim want = code.Trim().ToUpperInvariant()
        For row = 0 To FhnDiagRowCount(ac) - 1
            Dim descr = If(ac.getValue(iType.Name, $"visit.diagnosisList[{row}].descr"), "")
            Dim padded = " / " & descr.ToUpperInvariant() & " / "
            If padded.Contains(" / " & want & " / ") Then Return True
        Next
        Return False
    End Function

    Private Function FhnNextEmptyDiagnosisRow(ac As AspenChrome) As Integer
        For row = 0 To FhnDiagRowCount(ac) - 1
            Dim descr = If(ac.getValue(iType.Name, $"visit.diagnosisList[{row}].descr"), "")
            Dim icdNow = If(ac.getValue(iType.Name, $"visit.diagnosisList[{row}].icdId"), "")
            If descr.Trim() = "" AndAlso icdNow.Trim() = "" Then Return row
        Next
        Return -1
    End Function

    Private Sub FhnEnsureConsultationOnly(ac As AspenChrome, claim As ManagedCareClaim)
        Dim count = FhnInHseRowCount(ac)
        Dim row = -1
        For i = 0 To count - 1
            Dim nameVal = If(ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].name"), "")
            Dim serviceId = If(ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].serviceId"), "")
            If nameVal.IndexOf("Consultation Only", StringComparison.OrdinalIgnoreCase) >= 0 AndAlso serviceId.Trim() <> "" Then
                NoteFhn(ac, claim, "consult-floor", "Consultation Only already on row " & i.ToString())
                Return
            End If
            If row < 0 AndAlso nameVal.Trim() = "" AndAlso serviceId.Trim() = "" Then row = i
            If row < 0 AndAlso nameVal.IndexOf("Consultation Only", StringComparison.OrdinalIgnoreCase) >= 0 Then row = i
        Next
        If row < 0 Then
            row = count
            Dim added = FhnAddRow(ac, "inHseSvcCount", "inHseSvcName_" & row.ToString(), $"visit.inHseSvcList[{row}].name")
            NoteFhn(ac, claim, "consult-floor", "add Consultation Only row=" & row.ToString() & " " & added)
        End If
        Dim nameCommit = FhnCommitAutocomplete(ac, $"visit.inHseSvcList[{row}].name", "Consultation Only", 1000)
        Dim setCost As String = ac.getValue(iType.Name, $"visit.inHseSvcList[{row}].contractCost")
        If setCost = "" Then
            Dim wroteEmpty = FhnWriteInput(ac, $"visit.inHseSvcList[{row}].contractCost", "12")
            NoteFhn(ac, claim, "consult-floor", "inhouse cost empty after Consultation Only " & nameCommit & " write=" & wroteEmpty)
        Else
            Dim wrote = FhnWriteInput(ac, $"visit.inHseSvcList[{row}].contractCost", "12")
            NoteFhn(ac, claim, "consult-floor", "wrote inhouse contractCost 12, portal had " & setCost & " " & nameCommit & " write=" & wrote)
        End If
    End Sub

    Private Function FhnInHseRowCount(ac As AspenChrome) As Integer
        Dim raw = ac.getValue(iType.ID, "inHseSvcCount")
        Dim n As Integer
        If Integer.TryParse(raw, n) AndAlso n > 0 Then Return n
        Return 1
    End Function

    Private Function FhnFillDrugs(ac As AspenChrome, claim As ManagedCareClaim, drugs As List(Of InvoiceItemEntry), retry As Integer, isBlue As Boolean) As Boolean
        Dim isDrugFormulary As Boolean = ac.getValue(iType.ID, "isDrugFormulary")
        Dim partnerName As String = ac.getValue(iType.Name, "visit.patient.partner.name")

        Dim hasMedicationExemptions As Boolean = partnerName IsNot Nothing AndAlso partnerName.Contains("Singapore Life")

        Dim drugsDone As New List(Of String)
        Dim lastSeq As Integer = 0
        FhnPwTrace.DrugFill(ac, claim, "drug-list",
                        "retry=" & retry.ToString() &
                        " count=" & If(drugs Is Nothing, 0, drugs.Count).ToString() &
                        " formulary=" & isDrugFormulary.ToString() &
                        " blue=" & isBlue.ToString() &
                        " partner=" & If(partnerName, "") &
                        " systemPrice=" & ac.getValue(iType.ID, "isSystemPrice") &
                        " visitDate=" & ac.getValue(iType.ID, "visitDate") &
                        " " & FhnDrugProbe(ac, 0))

        For Each drug In drugs
            Dim df As DrugFHN = drug.DrugFHN
            If hasMedicationExemptions AndAlso {"DANZ", "SYLEF90", "GORAS"}.Contains(drug.ItemCode) Then
                FhnPwTrace.DrugFill(ac, claim, "drug-skip", "retry=" & retry.ToString() & " reason=singapore-life item=" & drug.ItemCode)
                Continue For
            End If
            If df Is Nothing Then
                FhnPwTrace.DrugFill(ac, claim, "drug-skip", "retry=" & retry.ToString() & " reason=no-map item=" & If(drug.ItemCode, ""))
                Continue For
            End If
            If drugsDone.Contains(df.DrugCode) Then
                FhnPwTrace.DrugFill(ac, claim, "drug-skip", "retry=" & retry.ToString() & " reason=duplicate code=" & df.DrugCode & " item=" & drug.ItemCode)
                Continue For
            End If

            Dim unitprice As Decimal = MaxOf(df.UnitPrice, df.MaxPrice, drug.UnitPrice / drug.ConversionFHN) * If(isBlue, 1.15, 1.0)
            Dim totalQty As Integer = drugs.Where(Function(d) d.DrugFHN.DrugCode = df.DrugCode).Sum(Function(d) d.Quantity)
            Dim correctedQty As Integer = FhnQty(drug.ItemCode, totalQty, drug.ConversionFHN)
            Dim subTotal As Decimal = Math.Floor(unitprice * correctedQty * 10) / 10

            If correctedQty = 0 Then
                FhnPwTrace.DrugFill(ac, claim, "drug-skip", "retry=" & retry.ToString() & " reason=qty0 item=" & drug.ItemCode & " code=" & df.DrugCode)
                Continue For
            End If

            Dim rowNo As Integer = drugsDone.Count
            FhnPwTrace.DrugFill(ac, claim, "drug-begin",
                            "retry=" & retry.ToString() &
                            " row=" & rowNo.ToString() &
                            " item=" & drug.ItemCode &
                            " code=" & df.DrugCode &
                            " name=" & df.DrugName &
                            " clinicQty=" & drug.Quantity.ToString() &
                            " totalQty=" & totalQty.ToString() &
                            " conv=" & drug.ConversionFHN.ToString() &
                            " qty=" & correctedQty.ToString() &
                            " unitPrice=" & unitprice.ToString(CultureInfo.InvariantCulture) &
                            " localSub=" & subTotal.ToString(CultureInfo.InvariantCulture) &
                            " mapUnit=" & df.UnitPrice.ToString() &
                            " mapMax=" & df.MaxPrice.ToString() &
                            " " & FhnDrugProbe(ac, rowNo))
            If rowNo > 0 Then
                Dim added = FhnAddRow(ac, "drugCount", "drugName_" & rowNo.ToString(), $"visit.drugList[{rowNo}].name")
                NoteFhn(ac, claim, "drug-add", "called=" & added & " row=" & rowNo, df.DrugName, CStr(correctedQty))
                FhnPwTrace.DrugFill(ac, claim, "drug-add", "retry=" & retry.ToString() & " row=" & rowNo.ToString() & " added=" & added & " " & FhnDrugProbe(ac, rowNo))
            End If

            If rowNo = 0 Then
                NoteFhn(ac, claim, "drug-dom", "before first drug", body:=FhnDom(ac))
                FhnPwTrace.DrugFill(ac, claim, "drug-dom", "retry=" & retry.ToString() & " " & FhnDom(ac))
            End If

            Dim sw = Stopwatch.StartNew()
            Dim nameField = $"visit.drugList[{rowNo}].name"
            Dim try1 = FhnCommitAutocomplete(ac, nameField, df.DrugName, 5000, claim, rowNo, 1)
            Dim nameId = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].drugId")
            Dim try2 = ""
            NoteFhn(ac, claim, "drug-name",
                    "ms=" & sw.ElapsedMilliseconds &
                    " try1=" & try1 &
                    " try2=" & try2 &
                    " unit=" & ac.getValue(iType.Name, $"visit.drugList[{rowNo}].unit.descr") &
                    " nameVal=" & ac.getValue(iType.Name, $"visit.drugList[{rowNo}].name") &
                    " localSub=" & subTotal.ToString(CultureInfo.InvariantCulture) &
                    " blue=" & isBlue & " formulary=" & isDrugFormulary,
                    df.DrugName, CStr(correctedQty), nameId,
                    durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                    body:=FhnRowSnap(ac, rowNo))
            FhnPwTrace.DrugFill(ac, claim, "drug-name",
                            "retry=" & retry.ToString() &
                            " row=" & rowNo.ToString() &
                            " ms=" & sw.ElapsedMilliseconds.ToString() &
                            " try1=" & try1 &
                            " try2=" & try2 &
                            " drugId=" & If(nameId, "") &
                            " " & FhnDrugProbe(ac, rowNo))
            FhnLogDrugCalls(ac, claim, retry, rowNo, lastSeq)
            If String.IsNullOrWhiteSpace(nameId) Then
                NoteFhn(ac, claim, "drug-wait",
                        "polls=0 ms=" & sw.ElapsedMilliseconds & " timedOut=true no-id",
                        df.DrugName, CStr(correctedQty), nameId,
                        durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                        body:=FhnRowSnap(ac, rowNo))
                FlushFhnCalls(ac, claim, "drug")
                FhnPwTrace.Fail(ac, claim, "drug-fail",
                                "retry=" & retry.ToString() &
                                " row=" & rowNo.ToString() &
                                " reason=no-id item=" & drug.ItemCode &
                                " code=" & df.DrugCode &
                                " name=" & df.DrugName &
                                " try1=" & try1 &
                                " try2=" & try2 &
                                " " & FhnDrugProbe(ac, rowNo))
                Return False
            End If

            sw.Restart()
            Dim qtyName = $"visit.drugList[{rowNo}].qty"
            Dim tabbed = ac.setValueJsTab(iType.Name, qtyName, CStr(correctedQty))
            Dim priceKick = FhnSendDrugPrice(ac, rowNo)
            Dim wroteAmount = ""
            If Not isDrugFormulary AndAlso Not priceKick.StartsWith("sent") AndAlso priceKick <> "" Then
                wroteAmount = FhnWriteDrugAmount(ac, rowNo, CStr(subTotal))
            End If
            Dim qtyMs As Long = sw.ElapsedMilliseconds
            Dim qtyRead = ac.getValue(iType.Name, qtyName)
            NoteFhn(ac, claim, "drug-qty",
                    "ms=" & qtyMs & " tabbed=" & tabbed & " qtyRead=" & qtyRead &
                    " wroteContract=" & (Not isDrugFormulary) &
                    " wroteAmount=" & wroteAmount &
                    " priceKick=" & priceKick,
                    df.DrugName, CStr(correctedQty),
                    ac.getValue(iType.Name, $"visit.drugList[{rowNo}].drugId"),
                    durationMs:=CInt(Math.Min(qtyMs, Integer.MaxValue)),
                    body:=FhnRowSnap(ac, rowNo))
            FhnPwTrace.DrugFill(ac, claim, "drug-qty",
                            "retry=" & retry.ToString() &
                            " row=" & rowNo.ToString() &
                            " ms=" & qtyMs.ToString() &
                            " tabbed=" & tabbed.ToString() &
                            " qtyRead=" & qtyRead &
                            " wroteAmount=" & wroteAmount &
                            " priceKick=" & priceKick &
                            " " & FhnDrugProbe(ac, rowNo))

            sw.Restart()
            Dim sleepcount As Integer = 0
            Dim pricePending = priceKick.StartsWith("sent") OrElse priceKick = ""
            While pricePending AndAlso ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost") = ""
                Sleep(1)
                sleepcount += 1
                FhnPwTrace.DrugFill(ac, claim, "drug-price-poll",
                                "retry=" & retry.ToString() &
                                " row=" & rowNo.ToString() &
                                " poll=" & sleepcount.ToString() &
                                " contract=" & ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost") &
                                " cost=" & ac.getValue(iType.Name, $"visit.drugList[{rowNo}].cost") &
                                " " & FhnDrugProbe(ac, rowNo))
                If sleepcount >= 35 Then Exit While
            End While
            Dim amountNow = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost")
            If amountNow = "" AndAlso Not isDrugFormulary Then
                wroteAmount = FhnWriteDrugAmount(ac, rowNo, CStr(subTotal))
                amountNow = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost")
            End If
            FhnLogDrugCalls(ac, claim, retry, rowNo, lastSeq)
            If amountNow = "" Then
                NoteFhn(ac, claim, "drug-wait",
                        "polls=" & sleepcount & " ms=" & sw.ElapsedMilliseconds & " timedOut=true",
                        df.DrugName, CStr(correctedQty),
                        ac.getValue(iType.Name, $"visit.drugList[{rowNo}].drugId"),
                        amountNow,
                        ac.getValue(iType.Name, $"visit.drugList[{rowNo}].cost"),
                        CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                        body:=FhnRowSnap(ac, rowNo))
                FlushFhnCalls(ac, claim, "drug")
                FhnPwTrace.Fail(ac, claim, "drug-fail",
                                "retry=" & retry.ToString() &
                                " row=" & rowNo.ToString() &
                                " reason=no-price item=" & drug.ItemCode &
                                " code=" & df.DrugCode &
                                " name=" & df.DrugName &
                                " polls=" & sleepcount.ToString() &
                                " priceKick=" & priceKick &
                                " wroteAmount=" & wroteAmount &
                                " " & FhnDrugProbe(ac, rowNo))
                Return False
            End If
            NoteFhn(ac, claim, "drug-wait",
                    "polls=" & sleepcount & " ms=" & sw.ElapsedMilliseconds & " timedOut=false wroteAmount=" & wroteAmount,
                    df.DrugName, CStr(correctedQty),
                    ac.getValue(iType.Name, $"visit.drugList[{rowNo}].drugId"),
                    ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost"),
                    ac.getValue(iType.Name, $"visit.drugList[{rowNo}].cost"),
                    CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                    body:=FhnRowSnap(ac, rowNo))
            FlushFhnCalls(ac, claim, "drug")
            FhnPwTrace.DrugFill(ac, claim, "drug-ok",
                            "retry=" & retry.ToString() &
                            " row=" & rowNo.ToString() &
                            " code=" & df.DrugCode &
                            " qty=" & correctedQty.ToString() &
                            " cost=" & amountNow &
                            " polls=" & sleepcount.ToString() &
                            " " & FhnDrugProbe(ac, rowNo))
            FhnPwTrace.Detail(ac, claim, "fill-drug", "code=" & df.DrugCode & " qty=" & correctedQty.ToString() & " cost=" & amountNow)

            drugsDone.Add(df.DrugCode)
        Next
        FhnPwTrace.DrugFill(ac, claim, "drug-done", "retry=" & retry.ToString() & " filled=" & drugsDone.Count.ToString())
        Return True
    End Function


    Private Function FhnFillProcedures(ac As AspenChrome, claim As ManagedCareClaim, procs As List(Of InvoiceItemEntry), isBlue As Boolean) As Boolean

        For i = 0 To procs.Count - 1
            Dim ie = procs(i)
            Dim pf = ie.ProcFHN
            Dim qtyText = CInt(ie.Quantity).ToString(CultureInfo.InvariantCulture)
            Dim unitprice As Decimal = MaxOf(pf.UnitPrice, ie.UnitPrice) * If(isBlue, 1.15, 1.1)
            Dim subTotal As Decimal = Math.Floor(unitprice * CInt(ie.Quantity) * 100) / 100
            Dim amountText = subTotal.ToString(CultureInfo.InvariantCulture)
            If i > 0 Then
                Dim added = FhnAddRow(ac, "inHseSvcCount", "inHseSvcName_" & i.ToString(), $"visit.inHseSvcList[{i}].name")
                NoteFhn(ac, claim, "proc-add", "called=" & added & " index=" & i, pf.ProcName, qtyText)
                If added <> "added" Then
                    FlushFhnCalls(ac, claim, "procedure")
                    Return False
                End If
            End If

            Dim sw = Stopwatch.StartNew()
            Dim nameField = $"visit.inHseSvcList[{i}].name"
            Dim try1 = FhnCommitAutocomplete(ac, nameField, pf.ProcName, 1000)
            Dim serviceId = ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].serviceId")
            Dim try2 = ""
            If String.IsNullOrWhiteSpace(serviceId) Then
                try2 = FhnCommitAutocomplete(ac, nameField, pf.ProcName, 1000)
                serviceId = ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].serviceId")
            End If
            NoteFhn(ac, claim, "proc-name",
                    "ms=" & sw.ElapsedMilliseconds &
                    " try1=" & try1 &
                    " try2=" & try2 &
                    " blue=" & isBlue &
                    " localSub=" & amountText &
                    " nameVal=" & ac.getValue(iType.Name, nameField),
                    pf.ProcName, qtyText, serviceId,
                    durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                    body:=FhnInHseSnap(ac, i))
            If String.IsNullOrWhiteSpace(serviceId) Then
                NoteFhn(ac, claim, "proc-wait",
                        "polls=0 ms=" & sw.ElapsedMilliseconds & " timedOut=true no-id",
                        pf.ProcName, qtyText, serviceId,
                        durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                        body:=FhnInHseSnap(ac, i))
                FlushFhnCalls(ac, claim, "procedure")
                Return False
            End If

            sw.Restart()
            Dim qtyName = $"visit.inHseSvcList[{i}].qty"
            Dim tabbed = ac.setValueJsTab(iType.Name, qtyName, qtyText)
            Dim wroteAmount = ""
            Dim sleepcount As Integer = 0
            While ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost") = ""
                Sleep(1)
                sleepcount += 1
                If sleepcount >= 35 Then Exit While
            End While
            Dim amountNow = ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost")
            If amountNow = "" Then
                wroteAmount = FhnWriteInHseAmount(ac, i, amountText)
                amountNow = ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost")
            End If
            If amountNow = "" Then
                NoteFhn(ac, claim, "proc-wait",
                        "polls=" & sleepcount & " ms=" & sw.ElapsedMilliseconds & " timedOut=true tabbed=" & tabbed & " wroteAmount=" & wroteAmount,
                        pf.ProcName, qtyText, serviceId,
                        durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                        body:=FhnInHseSnap(ac, i))
                FlushFhnCalls(ac, claim, "procedure")
                Return False
            End If
            NoteFhn(ac, claim, "proc-wait",
                    "polls=" & sleepcount & " ms=" & sw.ElapsedMilliseconds & " timedOut=false tabbed=" & tabbed & " wroteAmount=" & wroteAmount,
                    pf.ProcName, qtyText, serviceId,
                    ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost"),
                    ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].cost"),
                    CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                    body:=FhnInHseSnap(ac, i))
            FlushFhnCalls(ac, claim, "procedure")
            FhnPwTrace.Detail(ac, claim, "fill-proc", "name=" & pf.ProcName & " qty=" & qtyText & " cost=" & amountNow)
        Next
        Return True
    End Function

    Private Function FhnQty(itemCode As String, qty As Integer, conv As Decimal) As Integer
        ' Preserve original conversion behaviour; extend as needed
        Return CInt(Math.Ceiling(qty * conv))
    End Function

    Private Function FhnGetDrugTotal(ac As AspenChrome, count As Integer) As Decimal
        Dim total As Decimal = 0
        For i = 0 To count - 1
            Dim v = ac.getValue(iType.Name, $"visit.drugList[{i}].contractCost")
            If IsNumeric(v) Then total += CDec(v)
        Next
        Return total
    End Function

    Private Function FhnGetProcTotal(ac As AspenChrome, count As Integer) As Decimal
        Dim total As Decimal = 0
        For i = 0 To count - 1
            Dim v = ac.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost")
            If IsNumeric(v) Then total += CDec(v)
        Next
        Return total
    End Function

    Private Function GetFhnDiag(icd10 As String) As DiagnosisFHN
        Return fhnDiags.FirstOrDefault(Function(d) d.Code = icd10)
    End Function

    Private Function GetStrMissing(items As List(Of InvoiceItemEntry)) As String
        If items Is Nothing OrElse items.Count = 0 Then Return ""
        Return String.Join(" ", items.Select(Function(x) $"{x.ItemCode}-{x.ItemName}"))
    End Function

    Private Function FhnExpectsClaim(ie As InvoiceItemEntry) As Boolean
        If ie Is Nothing OrElse ie.ItemType <> ItemType.Investigation Then Return True
        Dim item = ie.Item
        If item Is Nothing Then Return True
        If item.DeptCategoryDetailID = 35 Then Return True
        If String.Equals(item.ItemCode, "P-KETO", StringComparison.OrdinalIgnoreCase) Then Return True
        If String.Equals(item.ItemCode, "P-FBS", StringComparison.OrdinalIgnoreCase) Then Return True
        If item.DeptCategoryID = 32 OrElse item.DeptCategoryID = 33 Then Return False
        Return True
    End Function

#End Region

    ' The Add button's own call. this stays the button, which is what addRow uses to place the row.
    Private Function FhnAddRow(ac As AspenChrome, counter As String, rowId As String, rowName As String) As String
        Return FhnJs(ac,
            "return (function(){" &
            "if(!window.jQuery||!jQuery.fn.addRow) return 'no-fn';" &
            "var buttons=document.querySelectorAll('input[value=""Add""]');" &
            "var btn=null;" &
            "for(var i=0;i<buttons.length;i++){" &
            "var oc=buttons[i].getAttribute('onclick')||'';" &
            "if(oc.indexOf(""addRow('" & counter & "')"")>=0){btn=buttons[i];break;}" &
            "}" &
            "if(!btn) return 'missing';" &
            "try{jQuery(btn).addRow('" & counter & "');}catch(ex){return 'ERR '+ex.message;}" &
            "var el=document.getElementById('" & rowId & "')" &
            "||document.getElementsByName('" & rowName & "')[0];" &
            "return el?'added':'no-row';" &
            "})();")
    End Function

    ' One reference-icd_populate for this code, then the page's own select handler writes
    ' the description and icdId. A search that is not one row falls through to typing.
    Private Function FhnProbeWriteDiagnosis(ac As AspenChrome, row As Integer, code As String, wantChronic As Boolean) As String
        If String.IsNullOrWhiteSpace(code) Then Return "skip-empty"
        Try
            ac.chrome.Manage().Timeouts().AsynchronousJavaScript = TimeSpan.FromSeconds(8)
            Dim raw = CType(ac.chrome, OpenQA.Selenium.IJavaScriptExecutor).ExecuteAsyncScript(
                FhnDiagProbeScript(), code, row, wantChronic)
            If raw Is Nothing Then Return "empty"
            Return raw.ToString()
        Catch ex As Exception
            Return "ERR " & ex.Message
        End Try
    End Function

    Private Shared Function FhnDiagProbeScript() As String
        Return String.Join(vbLf, {
            "var done = arguments[arguments.length - 1];",
            "var term = arguments[0] == null ? '' : String(arguments[0]);",
            "var row = String(arguments[1]);",
            "var wantChronic = arguments[2] === true || arguments[2] === 'true';",
            "function illOf(item) {",
            "  if (!item || !item.illType || item.illType.descr == null) return '';",
            "  return String(item.illType.descr);",
            "}",
            "function displayValue(item) {",
            "  var value = item.descr == null ? '' : String(item.descr);",
            "  var code = item.icd10Code == null ? '' : String(item.icd10Code);",
            "  var ill = illOf(item);",
            "  if (code.length > 0) value += ' / ' + code;",
            "  if (ill.length > 0) value += ' / ' + ill;",
            "  return value;",
            "}",
            "try {",
            "  if (!window.jQuery) { done('no-jquery'); return; }",
            "  var el = document.getElementById('diagDescr_' + row) || (document.getElementsByName('visit.diagnosisList[' + row + '].descr')[0]);",
            "  var idEl = document.getElementById('diagIcdId_' + row) || (document.getElementsByName('visit.diagnosisList[' + row + '].icdId')[0]);",
            "  if (!el || !idEl) { done('missing'); return; }",
            "  function v(id) { var n = document.getElementById(id); return n ? String(n.value || '') : ''; }",
            "  var url = 'reference-icd_populate?queryStr={{param:' + escape(term) + '}' +",
            "    '{cardNumber=' + escape(v('healthCardIdn')) + '}' +",
            "    '{dateOfBirth=' + escape(v('birthDate')) + '}' +",
            "    '{visitTypeCode=' + escape(v('mainSchemeCode')) + '}' +",
            "    '{partnerId=' + escape(v('partnerId')) + '}' +",
            "    '{companyId=' + escape(v('companyId')) + '}' +",
            "    '{providerId=' + escape(v('providerId')) + '}' +",
            "    '{visitDateStr=' + escape(v('visitDate')) + '}' +",
            "    '{visitType=001}{app=002}}';",
            "  jQuery.ajax({",
            "    url: url,",
            "    timeout: 3000,",
            "    success: function (data) {",
            "      try {",
            "        var list = (data && data.icdList) ? data.icdList : [];",
            "        var termU = term.trim().toUpperCase();",
            "        var matches = [];",
            "        for (var i = 0; i < list.length; i++) {",
            "          var code = list[i].icd10Code == null ? '' : String(list[i].icd10Code).trim().toUpperCase();",
            "          if (code === termU) matches.push(list[i]);",
            "        }",
            "        var chosen = null, how = '';",
            "        if (matches.length === 1) { chosen = matches[0]; how = 'code'; }",
            "        else if (matches.length > 1) {",
            "          var narrowed = [];",
            "          for (var m = 0; m < matches.length; m++) {",
            "            var chronic = illOf(matches[m]).toUpperCase().indexOf('CHRONIC') >= 0;",
            "            if (chronic === wantChronic) narrowed.push(matches[m]);",
            "          }",
            "          if (narrowed.length === 1) { chosen = narrowed[0]; how = 'code-ill'; }",
            "        } else if (list.length === 1) { chosen = list[0]; how = 'only'; }",
            "        if (!chosen || chosen.icdId == null || String(chosen.icdId) === '') {",
            "          done('no-write hits=' + list.length + ' codeHits=' + matches.length);",
            "          return;",
            "        }",
            "        var value = displayValue(chosen);",
            "        var picked = { value: value, id: String(chosen.icdId) };",
            "        jQuery(el).populateDiagnosis();",
            "        var widget = jQuery(el).data('ui-autocomplete') || jQuery(el).data('autocomplete');",
            "        if (widget && widget._trigger) {",
            "          widget.selectedItem = picked;",
            "          widget._trigger('select', jQuery.Event('autocompleteselect'), { item: picked });",
            "          widget.selectedItem = picked;",
            "        } else {",
            "          el.value = value;",
            "          idEl.value = String(chosen.icdId);",
            "          jQuery(el).onShowHideDiagnosisQuestion(null, el);",
            "        }",
            "        done('wrote how=' + how + ' hits=' + list.length + ' codeHits=' + matches.length +" &
            "          ' icdId=' + String(chosen.icdId) + ' icd10=' + String(chosen.icd10Code || '') +" &
            "          ' ill=' + illOf(chosen));",
            "      } catch (inner) { done('ERR ' + inner.message); }",
            "    },",
            "    error: function (xhr, status) { done('ajax ' + (status || '')); }",
            "  });",
            "} catch (ex) { done('ERR ' + ex.message); }"
        })
    End Function

    ' Types the value so the box's own onkeyup starts the catalogue search, then presses
    ' Down+Enter once a menu row is visible. Cap is the old fixed sleep. If the menu
    ' count cannot be read, Down+Enter still happens at the cap.
    Private Function FhnCommitAutocomplete(ac As AspenChrome, fieldName As String, value As String, capMs As Integer,
                                          Optional claim As ManagedCareClaim = Nothing,
                                          Optional rowNo As Integer = -1,
                                          Optional tryNo As Integer = 0) As String
        Dim drugLog As Boolean = claim IsNot Nothing AndAlso fieldName.StartsWith("visit.drugList[")
        Dim elem = ac.findElement(iType.Name, fieldName)
        If elem Is Nothing Then
            If drugLog Then FhnPwTrace.DrugFill(ac, claim, "drug-ac", "row=" & rowNo.ToString() & " try=" & tryNo.ToString() & " missing-field=" & fieldName)
            Return "missing"
        End If
        If drugLog Then
            FhnPwTrace.DrugFill(ac, claim, "drug-ac",
                            "row=" & rowNo.ToString() & " try=" & tryNo.ToString() &
                            " stage=before-clear want=" & If(value, "") &
                            " " & FhnDrugProbe(ac, rowNo))
        End If
        Try
            ac.jsExecute("if (window.jQuery) jQuery('ul.ui-autocomplete').hide();")
            elem.SendKeys(OpenQA.Selenium.Keys.Control + "A")
            elem.SendKeys(OpenQA.Selenium.Keys.Delete)
            If drugLog Then
                FhnPwTrace.DrugFill(ac, claim, "drug-ac",
                                "row=" & rowNo.ToString() & " try=" & tryNo.ToString() &
                                " stage=after-clear " & FhnDrugProbe(ac, rowNo))
            End If
            elem.SendKeys(If(value, ""))
            If drugLog Then
                FhnPwTrace.DrugFill(ac, claim, "drug-ac",
                                "row=" & rowNo.ToString() & " try=" & tryNo.ToString() &
                                " stage=after-type " & FhnDrugProbe(ac, rowNo))
            End If
        Catch ex As Exception
            If drugLog Then FhnPwTrace.DrugFill(ac, claim, "drug-ac", "row=" & rowNo.ToString() & " try=" & tryNo.ToString() & " stage=type-err " & ex.Message)
            Return "ERR " & ex.Message
        End Try

        Dim sw = Stopwatch.StartNew()
        Dim items As Integer = 0
        Dim readable As Boolean = False
        Dim polls As Integer = 0
        Do
            polls += 1
            Dim n As Integer
            If Integer.TryParse(FhnVisibleMenuCount(ac), n) Then
                readable = True
                items = n
            End If
            If drugLog Then
                FhnPwTrace.DrugFill(ac, claim, "drug-ac-poll",
                                "row=" & rowNo.ToString() &
                                " try=" & tryNo.ToString() &
                                " poll=" & polls.ToString() &
                                " ms=" & sw.ElapsedMilliseconds.ToString() &
                                " menu=" & items.ToString() &
                                " readable=" & readable.ToString() &
                                " " & FhnDrugProbe(ac, rowNo))
            End If
            If readable AndAlso items > 0 Then
                If drugLog Then
                    FhnPwTrace.DrugFill(ac, claim, "drug-menu-pop",
                                    "row=" & rowNo.ToString() &
                                    " try=" & tryNo.ToString() &
                                    " ms=" & sw.ElapsedMilliseconds.ToString() &
                                    " polls=" & polls.ToString() &
                                    " menu=" & items.ToString() &
                                    " cap=" & capMs.ToString())
                End If
                Exit Do
            End If
            If sw.ElapsedMilliseconds >= capMs Then
                If drugLog Then
                    FhnPwTrace.DrugFill(ac, claim, "drug-menu-timeout",
                                    "row=" & rowNo.ToString() &
                                    " try=" & tryNo.ToString() &
                                    " ms=" & sw.ElapsedMilliseconds.ToString() &
                                    " polls=" & polls.ToString() &
                                    " menu=" & items.ToString() &
                                    " cap=" & capMs.ToString() &
                                    " " & FhnDrugProbe(ac, rowNo))
                End If
                Exit Do
            End If
            System.Threading.Thread.Sleep(50)
        Loop

        Dim committed As Boolean = False
        If items > 0 OrElse Not readable Then
            Try
                elem.SendKeys(OpenQA.Selenium.Keys.Down)
                elem.SendKeys(OpenQA.Selenium.Keys.Enter)
                committed = True
            Catch ex As Exception
                If drugLog Then FhnPwTrace.DrugFill(ac, claim, "drug-ac", "row=" & rowNo.ToString() & " try=" & tryNo.ToString() & " stage=commit-err " & ex.Message)
                Return "menu=" & items & " ms=" & sw.ElapsedMilliseconds & " ERR " & ex.Message
            End Try
        End If
        If drugLog Then
            FhnPwTrace.DrugFill(ac, claim, "drug-ac",
                            "row=" & rowNo.ToString() &
                            " try=" & tryNo.ToString() &
                            " stage=after-commit committed=" & committed.ToString() &
                            " menu=" & items.ToString() &
                            " polls=" & polls.ToString() &
                            " ms=" & sw.ElapsedMilliseconds.ToString() &
                            " " & FhnDrugProbe(ac, rowNo))
        End If
        Return "menu=" & items & " committed=" & committed & " ms=" & sw.ElapsedMilliseconds & " cap=" & capMs
    End Function

    Private Function FhnVisibleMenuCount(ac As AspenChrome) As String
        Return FhnJs(ac,
            "return (function(){" &
            "if(!window.jQuery) return '0';" &
            "var n=jQuery('ul.ui-autocomplete:visible li').filter(function(){" &
            "return jQuery(this).is(':visible') && jQuery.trim(jQuery(this).text()).length>0;" &
            "}).length;" &
            "return String(n);" &
            "})();")
    End Function

    Private Function FhnWriteInput(ac As AspenChrome, fieldName As String, value As String) As String
        Dim elem = ac.findElement(iType.Name, fieldName)
        If elem Is Nothing Then Return "missing"
        Return FhnJsArgs(ac,
            "arguments[0].value = arguments[1];" &
            "arguments[0].dispatchEvent(new Event('input', {bubbles:true}));" &
            "arguments[0].dispatchEvent(new Event('change', {bubbles:true}));" &
            "return arguments[0].value;",
            elem, If(value, ""))
    End Function

    ' Sets the amount and copies it into the hidden cost, which the amount box's onkeyup does
    ' when the visit is not on system price.
    Private Function FhnWriteInHseAmount(ac As AspenChrome, rowNo As Integer, amount As String) As String
        Dim elem = ac.findElement(iType.Name, $"visit.inHseSvcList[{rowNo}].contractCost")
        If elem Is Nothing Then Return "missing"
        Return FhnJsArgs(ac,
            "arguments[0].value = arguments[1];" &
            "var cost=document.getElementsByName('visit.inHseSvcList[" & rowNo.ToString() & "].cost')[0];" &
            "if(cost) cost.value=arguments[1];" &
            "return arguments[0].value;",
            elem, If(amount, ""))
    End Function

    Private Function FhnInHseSnap(ac As AspenChrome, rowNo As Integer) As String
        Return FhnJs(ac,
            "return (function(){" &
            "var n=" & rowNo.ToString() & ";" &
            "var g=function(name){var el=document.getElementsByName(name)[0]; if(!el) return ''; return (el.id||'')+'='+String(el.value||'').slice(0,70);};" &
            "var base='visit.inHseSvcList['+n+']';" &
            "var menu=''; var mc=0;" &
            "if(window.jQuery){" &
            "  var lis=jQuery('ul.ui-autocomplete:visible li');" &
            "  mc=lis.length;" &
            "  lis.each(function(i){ if(i<8) menu += jQuery(this).text().replace(/\s+/g,' ').trim().slice(0,50)+' | '; });" &
            "}" &
            "return JSON.stringify({name:g(base+'.name'), serviceId:g(base+'.serviceId'), qty:g(base+'.qty'), contract:g(base+'.contractCost'), cost:g(base+'.cost'), menuCount:mc, menu:menu.slice(0,400)});" &
            "})();")
    End Function

    Private Function FhnWriteDrugAmount(ac As AspenChrome, rowNo As Integer, amount As String) As String
        Dim elem = ac.findElement(iType.Name, $"visit.drugList[{rowNo}].contractCost")
        If elem Is Nothing Then Return "missing"
        Return FhnJsArgs(ac,
            "arguments[0].value = arguments[1];" &
            "var cost=document.getElementById(String(arguments[0].id||'').replace('ContractCost','Cost'));" &
            "if(cost && cost!==arguments[0]) cost.value=arguments[1];" &
            "return arguments[0].value;",
            elem, If(amount, ""))
    End Function

    ' Sends drug_populatePrice immediately. The page's own function waits 500ms first, then
    ' writes contractPrice into the amount and price into the hidden cost.
    Private Function FhnSendDrugPrice(ac As AspenChrome, rowNo As Integer) As String
        Return FhnJs(ac,
            "return (function(){" &
            "var row='" & rowNo.ToString() & "';" &
            "var qtyEl=document.getElementById('drugQty_'+row);" &
            "var idEl=document.getElementById('drugId_'+row);" &
            "if(!qtyEl||!idEl||!window.jQuery) return 'missing';" &
            "var qty=String(qtyEl.value||'').trim();" &
            "var drugId=String(idEl.value||'').trim();" &
            "if(String(jQuery('#isSystemPrice').val())!=='true') return 'not-system';" &
            "if(!drugId||!jQuery.isNumeric(qty)||parseInt(qty,10)<=0) return 'skip';" &
            "var url='drug_populatePrice?queryStr={{drugId='+escape(drugId)+'}{qty='+escape(qty)+'}{currency='+escape(jQuery('#currencyCode').val())+'}{rate='+escape(jQuery('#currencyRate').val())+'}{effectDateStr='+escape(jQuery('#visitDate').val())+'}{companyId='+escape(jQuery('#companyId').val())+'}{partnerId='+escape(jQuery('#partnerId').val())+'}}';" &
            "jQuery.ajax({url:url, timeout:3000, success:function(data){" &
            "var item=data&&data.drugList&&data.drugList[0];" &
            "if(!item) return;" &
            "jQuery('#drugContractCost_'+row).val(item.contractPrice);" &
            "jQuery('#drugCost_'+row).val(item.price);" &
            "}});" &
            "return 'sent drugId='+drugId+' qty='+qty;" &
            "})();")
    End Function

    Private Function FhnJsArgs(ac As AspenChrome, script As String, elem As OpenQA.Selenium.IWebElement, value As String) As String
        Try
            Dim raw = CType(ac.chrome, OpenQA.Selenium.IJavaScriptExecutor).ExecuteScript(script, elem, If(value, ""))
            If raw Is Nothing Then Return ""
            Return raw.ToString()
        Catch ex As Exception
            Return "ERR " & ex.Message
        End Try
    End Function

    Private Function FhnMs(sw As Stopwatch) As Integer
        Dim ms = sw.ElapsedMilliseconds
        If ms < 0 Then Return 0
        If ms > Integer.MaxValue Then Return Integer.MaxValue
        Return CInt(ms)
    End Function

    Private Function FhnPatientSnap(ac As AspenChrome) As String
        Return FhnJs(ac,
            "(function(){" &
            "var reg=document.querySelectorAll('input[type=""submit""][value=""Register""]').length;" &
            "var coy=document.getElementById('patientRetrieve_0')?1:0;" &
            "var errs=[];" &
            "var nodes=document.querySelectorAll('.errorMessage');" &
            "for(var i=0;i<nodes.length && errs.length<6;i++){" &
            "  var t=(nodes[i].innerText||nodes[i].textContent||'').replace(/\s+/g,' ').trim();" &
            "  if(t) errs.push(t.slice(0,160));" &
            "}" &
            "var pt=document.getElementById('pageTitle');" &
            "var title=pt?(pt.innerText||'').replace(/\s+/g,' ').trim().slice(0,80):'';" &
            "return JSON.stringify({url:(location.pathname+location.search).slice(0,180), ready:document.readyState, title:title, register:reg, company:coy, errors:errs.join(' | ').slice(0,500)});" &
            "})()")
    End Function

    ' FFS is the blue criterion. Colour #4096EE is only the check against that criterion.
    Private Function FhnBlueCheck(ac As AspenChrome, claim As ManagedCareClaim, ByRef isBlue As Boolean) As Boolean
        Dim descr = If(ac.getValue(iType.Name, "visit.scheme.contractType.descr", True), "").Trim()
        Dim colour = If(ac.getValue(iType.Name, "visit.scheme.contractColour"), "").Trim()
        Dim isFfs = String.Equals(descr, "Fee-for-Service (FFS)", StringComparison.OrdinalIgnoreCase)
        Dim colourBlue = String.Equals(colour, "#4096EE", StringComparison.OrdinalIgnoreCase)
        isBlue = isFfs
        If descr = "" OrElse colour = "" OrElse isFfs <> colourBlue Then
            Dim remark = "Blue check failed - contractDescr=" & descr & " colour=" & colour
            claim.MarkClaimFailed(remark)
            FhnPwTrace.Fail(ac, claim, "blue-check", remark)
            Return False
        End If
        FhnPwTrace.Detail(ac, claim, "blue-check", "ok ffs=" & isFfs.ToString() & " colour=" & colour)
        Return True
    End Function

    Private Function FhnPageNote(ac As AspenChrome) As String
        Return "formulary=" & ac.getValue(iType.ID, "isDrugFormulary") &
               " systemPrice=" & ac.getValue(iType.ID, "isSystemPrice") &
               " colour=" & ac.getValue(iType.Name, "visit.scheme.contractColour") &
               " contractType=" & ac.getValue(iType.Name, "visit.scheme.contractType.value", True) &
               " contractDescr=" & ac.getValue(iType.Name, "visit.scheme.contractType.descr", True) &
               " schemeType=" & ac.getValue(iType.Name, "visit.scheme.type.value", True) &
               " schemeName=" & ac.getValue(iType.Name, "visit.scheme.name", True) &
               " partner=" & ac.getValue(iType.ID, "partnerId") &
               " company=" & ac.getValue(iType.ID, "companyId") &
               " date=" & ac.getValue(iType.ID, "visitDate") &
               " currency=" & ac.getValue(iType.ID, "currencyCode") &
               " rate=" & ac.getValue(iType.ID, "currencyRate")
    End Function

    ' Flags the Edit Visit script actually reads: price keyup guard, readonly cost, certify box, save button ids.
    Private Function FhnPageFacts(ac As AspenChrome) As String
        Return FhnJs(ac,
            "(function(){" &
            "var v=function(id){var el=document.getElementById(id); return el?String(el.value==null?'':el.value):'MISSING';};" &
            "var attr=function(id,a){var el=document.getElementById(id); return el?(el.getAttribute(a)||''):'MISSING';};" &
            "var sel=document.getElementById('patientContractConsultPrice');" &
            "var opts=[]; if(sel){for(var i=0;i<sel.options.length&&i<12;i++) opts.push(String(sel.options[i].value));}" &
            "var box=document.getElementById('medCertCertifyCheckbox');" &
            "var sec=document.getElementById('medCertCertifySection');" &
            "var cc=document.getElementById('drugContractCost_0');" &
            "return JSON.stringify({" &
            "systemPrice:v('isSystemPrice')," &
            "drugFormulary:v('isDrugFormulary')," &
            "supplementFormulary:v('isSupplementFormulary')," &
            "colour:(document.getElementsByName('visit.scheme.contractColour')[0]||{}).value||''," &
            "contractType:(document.getElementsByName('visit.scheme.contractType.value')[0]||{}).value||''," &
            "contractDescr:(document.getElementsByName('visit.scheme.contractType.descr')[0]||{}).value||''," &
            "schemeType:(document.getElementsByName('visit.scheme.type.value')[0]||{}).value||''," &
            "schemeName:(document.getElementsByName('visit.scheme.name')[0]||{}).value||''," &
            "qtyOnkeyup:attr('drugQty_0','onkeyup').slice(0,180)," &
            "nameOnkeyup:attr('drugName_0','onkeyup').slice(0,80)," &
            "contractReadonly:cc?!!cc.readOnly:'MISSING'," &
            "drugCount:v('drugCount')," &
            "consultSelected:sel?String(sel.value):'MISSING'," &
            "consultOptions:opts.join(',')," &
            "clientConsult:v('patientClientConsultPrice')," &
            "certify:box?!!box.checked:'MISSING'," &
            "certifyShown:sec?(sec.style.display!=='none'):'MISSING'," &
            "medLeave:v('medLeaveType')," &
            "hasSave:!!document.getElementById('saveVisitButton')," &
            "hasVisitActionSubmit:!!document.getElementById('visitActionSubmit')," &
            "priceFn:!!(window.jQuery&&jQuery.fn&&jQuery.fn.populateDrugPrice)" &
            "});" &
            "})()")
    End Function

    Private Function FhnVisitId(ac As AspenChrome) As String
        Try
            Return If(ac.getValue(iType.ID, "visitId"), "")
        Catch
            Return ""
        End Try
    End Function

    Private Function FhnCurrentUrl(ac As AspenChrome) As String
        Try
            Dim raw = ac.jsExecute("return location.href||''")
            If raw Is Nothing Then Return ""
            Return raw.ToString()
        Catch
            Return ""
        End Try
    End Function

    Private Function FhnVisitIdFromTitle(title As String) As String
        If String.IsNullOrWhiteSpace(title) Then Return ""
        Return title.RegexFirstCapGrp("(?:Edit|View) Visit:\s*(.*)").RemoveWhiteSpace()
    End Function

    ' Register leaves the browser on /visit_register. Reloading that URL creates a new visit.
    Private Function FhnLeaveRegisterPage(ac As AspenChrome, claim As ManagedCareClaim, title As String) As Boolean
        Dim url = FhnCurrentUrl(ac)
        If url.IndexOf("visit_register", StringComparison.OrdinalIgnoreCase) < 0 Then Return True
        Dim visitId = FhnVisitIdFromTitle(title)
        If visitId = "" Then visitId = FhnVisitId(ac)
        If visitId = "" Then Return False
        ac.Nav($"https://doctor.fhn3.com/visit_retrieve?visit.visitId={visitId}")
        WaitForFhnReady(ac)
        Dim landed = WaitForFhnTitle(ac, "Edit Visit", "View Visit")
        FhnPwTrace.Step(ac, claim, "select-retrieve", "visit=" & visitId & " title=" & landed)
        Return landed.IndexOf("Edit Visit", StringComparison.OrdinalIgnoreCase) >= 0 AndAlso landed.Contains(visitId)
    End Function

    Private Sub FhnReloadSameVisit(ac As AspenChrome, claim As ManagedCareClaim)
        Dim url = FhnCurrentUrl(ac)
        If url.IndexOf("visit_register", StringComparison.OrdinalIgnoreCase) >= 0 Then
            Dim title = ac.getText(iType.ID, "pageTitle")
            FhnLeaveRegisterPage(ac, claim, title)
        Else
            ac.Refresh()
            WaitForFhnReady(ac)
        End If
    End Sub

    Private Function InstallFhnHook(ac As AspenChrome) As String
        Try
            Dim result = ac.jsExecute(FhnHookScript())
            If result Is Nothing Then Return "nothing"
            Return result.ToString()
        Catch ex As Exception
            Return "ERR " & ex.Message
        End Try
    End Function

    Private Sub NoteFhn(ac As AspenChrome, claim As ManagedCareClaim, phase As String, note As String,
                        Optional drugName As String = Nothing,
                        Optional qty As String = Nothing,
                        Optional drugId As String = Nothing,
                        Optional contractPrice As String = Nothing,
                        Optional price As String = Nothing,
                        Optional durationMs As Integer = -1,
                        Optional body As String = Nothing)
        If fhnLogBroken Then Return
        Dim o As New JObject()
        o("kind") = "filler"
        o("status") = "note"
        o("note") = If(note, "")
        If drugName IsNot Nothing Then o("drugName") = drugName
        If qty IsNot Nothing Then o("qty") = qty
        If drugId IsNot Nothing Then o("drugId") = drugId
        If contractPrice IsNot Nothing Then o("contractPrice") = contractPrice
        If price IsNot Nothing Then o("price") = price
        If durationMs >= 0 Then o("ms") = durationMs
        If body IsNot Nothing Then o("body") = body
        SaveFhnCall(ac, claim, phase, o)
    End Sub

    Private Function FhnJs(ac As AspenChrome, script As String) As String
        Try
            Dim raw = ac.jsExecute(script)
            If raw Is Nothing Then Return ""
            Return raw.ToString()
        Catch ex As Exception
            Return "ERR " & ex.Message
        End Try
    End Function

    Private Function FhnDom(ac As AspenChrome) As String
        Return FhnJs(ac,
            "(function(){" &
            "var els=document.querySelectorAll('input[id^=""drug""],input[id^=""diag""],input[id^=""inHse""],input[name^=""visit.drugList""],input[name^=""visit.diagnosisList""],input[name^=""visit.inHse""]');" &
            "var parts=[];" &
            "for(var i=0;i<els.length && parts.length<50;i++){" &
            "  parts.push((els[i].id||'-')+' '+(els[i].name||'-'));" &
            "}" &
            "return parts.join('; ').slice(0,1800);" &
            "})()")
    End Function

    Private Function FhnDrugProbe(ac As AspenChrome, rowNo As Integer) As String
        Return FhnJs(ac,
            "return (function(){" &
            "var n=" & rowNo.ToString() & ";" &
            "var g=function(name){var el=document.getElementsByName(name)[0]; if(!el) return ''; return String(el.value||'');};" &
            "var base='visit.drugList['+n+']';" &
            "var menus=[]; var vis=0; var all=0; var nores='';" &
            "if(window.jQuery){" &
            "  jQuery('ul.ui-autocomplete').each(function(){" &
            "    var visMenu=jQuery(this).is(':visible');" &
            "    jQuery(this).find('li').each(function(){" &
            "      all++;" &
            "      var t=jQuery.trim(jQuery(this).text()).replace(/\s+/g,' ');" &
            "      if(visMenu && jQuery(this).is(':visible') && t) vis++;" &
            "      if(menus.length<8) menus.push((visMenu?'V:':'H:')+t.slice(0,60));" &
            "      if(/no search results/i.test(t)) nores=t;" &
            "    });" &
            "  });" &
            "}" &
            "var nameEl=document.getElementsByName(base+'.name')[0];" &
            "var loading=nameEl && nameEl.className && nameEl.className.indexOf('ui-autocomplete-loading')>=0;" &
            "var widget=false;" &
            "try{widget=!!(window.jQuery && nameEl && (jQuery(nameEl).data('ui-autocomplete')||jQuery(nameEl).data('autocomplete')));}catch(e){}" &
            "var ae=document.activeElement;" &
            "return 'name='+g(base+'.name')+" &
            "' drugId='+g(base+'.drugId')+" &
            "' qty='+g(base+'.qty')+" &
            "' unit='+g(base+'.unit.descr')+" &
            "' contract='+g(base+'.contractCost')+" &
            "' cost='+g(base+'.cost')+" &
            "' visMenu='+vis+' allMenu='+all+" &
            "' noResults='+(nores||'')+" &
            "' loading='+loading+" &
            "' widget='+widget+" &
            "' jquery='+(!!window.jQuery)+" &
            "' active='+(ae?(ae.id||ae.name||ae.tagName||''):'')+" &
            "' menu='+menus.join(' | ');" &
            "})();")
    End Function

    Private Sub FhnLogDrugCalls(ac As AspenChrome, claim As ManagedCareClaim, retry As Integer, rowNo As Integer, ByRef lastSeq As Integer)
        Try
            Dim raw = ac.jsExecute("return JSON.stringify(window.__fhnCalls||[]);")
            If raw Is Nothing OrElse raw.ToString() = "" Then Return
            Dim rows = Newtonsoft.Json.Linq.JArray.Parse(raw.ToString())
            For Each token In rows
                Dim o = TryCast(token, Newtonsoft.Json.Linq.JObject)
                If o Is Nothing Then Continue For
                Dim seq As Integer = 0
                Integer.TryParse(If(o.Value(Of String)("seq"), "0"), seq)
                If seq <= lastSeq Then Continue For
                lastSeq = seq
                Dim kind = If(o.Value(Of String)("kind"), "")
                If kind <> "keyup" AndAlso kind <> "drug_populate" AndAlso kind <> "drug_populatePrice" AndAlso kind <> "price-fn" Then Continue For
                FhnPwTrace.DrugFill(ac, claim, "drug-call",
                                "retry=" & retry.ToString() &
                                " row=" & rowNo.ToString() &
                                " seq=" & seq.ToString() &
                                " kind=" & kind &
                                " status=" & If(o.Value(Of String)("status"), "") &
                                " ms=" & If(o.Value(Of String)("ms"), "") &
                                " drugId=" & If(o.Value(Of String)("drugId"), "") &
                                " qty=" & If(o.Value(Of String)("qty"), "") &
                                " hits=" & If(o.Value(Of String)("hitCount"), "") &
                                " name=" & If(o.Value(Of String)("drugName"), "") &
                                " contract=" & If(o.Value(Of String)("contractPrice"), "") &
                                " price=" & If(o.Value(Of String)("price"), "") &
                                " bytes=" & If(o.Value(Of String)("bytes"), "") &
                                " note=" & If(o.Value(Of String)("note"), "") &
                                " url=" & If(o.Value(Of String)("url"), "") &
                                " body=" & If(o.Value(Of String)("body"), ""))
            Next
        Catch ex As Exception
            FhnPwTrace.DrugFill(ac, claim, "drug-call", "retry=" & retry.ToString() & " row=" & rowNo.ToString() & " peek-err=" & ex.Message)
        End Try
    End Sub

    Private Function FhnRowSnap(ac As AspenChrome, rowNo As Integer) As String
        Return FhnJs(ac,
            "(function(){" &
            "var n=" & rowNo.ToString() & ";" &
            "var g=function(name){var el=document.getElementsByName(name)[0]; if(!el) return ''; return (el.id||'')+'='+String(el.value||'').slice(0,70);};" &
            "var base='visit.drugList['+n+']';" &
            "var menu=''; var mc=0;" &
            "if(window.jQuery){" &
            "  var lis=jQuery('ul.ui-autocomplete li');" &
            "  mc=lis.length;" &
            "  lis.each(function(i){ if(i<8) menu += jQuery(this).text().replace(/\s+/g,' ').trim().slice(0,50)+' | '; });" &
            "}" &
            "var price=0, pop=0, keys=0, pfn=0;" &
            "var rows=window.__fhnCalls||[];" &
            "for(var i=0;i<rows.length;i++){" &
            "  var k=rows[i].kind;" &
            "  if(k==='drug_populatePrice') price++;" &
            "  else if(k==='drug_populate') pop++;" &
            "  else if(k==='keyup') keys++;" &
            "  else if(k==='price-fn') pfn++;" &
            "}" &
            "var ae=document.activeElement;" &
            "var ccEl=document.getElementById('drugContractCost_'+n);" &
            "var sysEl=document.getElementById('isSystemPrice');" &
            "var idHits=['drugName_','drugQty_','drugId_','drugUnit_','drugContractCost_','drugCost_'].filter(function(p){return !!document.getElementById(p+n);}).join(',');" &
            "return JSON.stringify({name:g(base+'.name'), drugId:g(base+'.drugId'), qty:g(base+'.qty'), unit:g(base+'.unit.descr'), contract:g(base+'.contractCost'), cost:g(base+'.cost'), menuCount:mc, menu:menu.slice(0,400), priceCalls:price, nameCalls:pop, keyups:keys, priceFn:pfn, systemPrice:sysEl?String(sysEl.value||''):'', contractReadonly:ccEl?!!ccEl.readOnly:null, active:ae?(ae.id||ae.name||''):'', idHits:idHits});" &
            "})()")
    End Function

    Private Sub FlushFhnCalls(ac As AspenChrome, claim As ManagedCareClaim, phase As String)
        Dim rows = DrainFhnCalls(ac)
        If rows.Count = 0 OrElse fhnLogBroken Then Return
        Try
            Dim visitId As String = FhnVisitId(ac)
            Using cn As New SqlConnection(connPROD)
                cn.Open()
                For Each token In rows
                    Dim o = TryCast(token, JObject)
                    If o Is Nothing Then Continue For
                    InsertFhnCall(cn, claim, visitId, phase, o)
                Next
            End Using
        Catch ex As Exception
            fhnLogBroken = True
            Logger.Log("03A", If(claim Is Nothing, 0, claim.StoreID), "FHNPageCall insert failed. " & ex.Message)
        End Try
    End Sub

    Private Sub SaveFhnCall(ac As AspenChrome, claim As ManagedCareClaim, phase As String, o As JObject)
        If fhnLogBroken Then Return
        Try
            Using cn As New SqlConnection(connPROD)
                cn.Open()
                InsertFhnCall(cn, claim, FhnVisitId(ac), phase, o)
            End Using
        Catch ex As Exception
            fhnLogBroken = True
            Logger.Log("03A", If(claim Is Nothing, 0, claim.StoreID), "FHNPageCall insert failed. " & ex.Message)
        End Try
    End Sub

    Private Function DrainFhnCalls(ac As AspenChrome) As JArray
        Try
            Dim raw = ac.jsExecute("var rows = window.__fhnCalls || []; window.__fhnCalls = []; return JSON.stringify(rows);")
            If raw Is Nothing OrElse raw.ToString() = "" Then Return New JArray()
            Return JArray.Parse(raw.ToString())
        Catch ex As Exception
            Logger.Log("03A", 0, "FHN drain " & ex.Message)
            Return New JArray()
        End Try
    End Function

    Private Shared Sub InsertFhnCall(cn As SqlConnection, claim As ManagedCareClaim, visitId As String, phase As String, o As JObject)
        Dim url As String = Tok(o, "url")
        Dim decoded As String = url
        Try
            If url <> "" Then decoded = Uri.UnescapeDataString(url)
        Catch
        End Try
        Dim note As String = Tok(o, "note")
        If Regex.IsMatch(decoded, "\{name[:=]\}") Then note = (note & " nameEmpty").Trim()

        Dim qDrug As String = QueryPart(decoded, "drugId")
        Dim drugId As String = If(qDrug <> "", qDrug, Tok(o, "drugId"))
        Dim qQty As String = QueryPart(decoded, "qty")
        Dim qty As String = If(qQty <> "", qQty, Tok(o, "qty"))
        Dim kind As String = Tok(o, "kind")
        If kind = "" Then kind = "other"

        Using cm As New SqlCommand("
            INSERT INTO mnc.FHNPageCall
                (StoreId, Scheme, ClaimId, VisitId, Seq, Kind, Phase, Url, NameQuery, DrugId, Qty,
                 EffectDate, PartnerId, CompanyId, Currency, Rate, ActiveElement, InFlight, Keyups,
                 DurationMs, Status, HitCount, ContractPrice, Price, DrugName, Unit, ResponseBytes, Keys, Note, Body)
            VALUES
                (@StoreId, @Scheme, @ClaimId, @VisitId, @Seq, @Kind, @Phase, @Url, @NameQuery, @DrugId, @Qty,
                 @EffectDate, @PartnerId, @CompanyId, @Currency, @Rate, @ActiveElement, @InFlight, @Keyups,
                 @DurationMs, @Status, @HitCount, @ContractPrice, @Price, @DrugName, @Unit, @ResponseBytes, @Keys, @Note, @Body)", cn)
            If claim Is Nothing Then
                cm.Parameters.AddWithValue("@StoreId", DBNull.Value)
                cm.Parameters.AddWithValue("@Scheme", DBNull.Value)
                cm.Parameters.AddWithValue("@ClaimId", DBNull.Value)
            Else
                cm.Parameters.AddWithValue("@StoreId", claim.StoreID)
                cm.Parameters.AddWithValue("@Scheme", DbStr(claim.Scheme, 10))
                cm.Parameters.AddWithValue("@ClaimId", claim.ID)
            End If
            cm.Parameters.AddWithValue("@VisitId", DbStr(visitId, 32))
            cm.Parameters.AddWithValue("@Seq", DbInt(Tok(o, "seq")))
            cm.Parameters.AddWithValue("@Kind", DbStr(kind, 40))
            cm.Parameters.AddWithValue("@Phase", DbStr(phase, 40))
            cm.Parameters.AddWithValue("@Url", DbStr(url, 1200))
            cm.Parameters.AddWithValue("@NameQuery", DbStr(QueryPart(decoded, "name"), 400))
            cm.Parameters.AddWithValue("@DrugId", DbStr(drugId, 40))
            cm.Parameters.AddWithValue("@Qty", DbStr(qty, 20))
            cm.Parameters.AddWithValue("@EffectDate", DbStr(QueryPart(decoded, "effectDateStr"), 40))
            cm.Parameters.AddWithValue("@PartnerId", DbStr(QueryPart(decoded, "partnerId"), 32))
            cm.Parameters.AddWithValue("@CompanyId", DbStr(QueryPart(decoded, "companyId"), 32))
            cm.Parameters.AddWithValue("@Currency", DbStr(QueryPart(decoded, "currency"), 8))
            cm.Parameters.AddWithValue("@Rate", DbStr(QueryPart(decoded, "rate"), 16))
            cm.Parameters.AddWithValue("@ActiveElement", DbStr(Tok(o, "active"), 80))
            cm.Parameters.AddWithValue("@InFlight", DbInt(Tok(o, "inFlight")))
            cm.Parameters.AddWithValue("@Keyups", DbInt(Tok(o, "keyups")))
            cm.Parameters.AddWithValue("@DurationMs", DbInt(Tok(o, "ms")))
            cm.Parameters.AddWithValue("@Status", DbStr(Tok(o, "status"), 40))
            cm.Parameters.AddWithValue("@HitCount", DbInt(Tok(o, "hitCount")))
            cm.Parameters.AddWithValue("@ContractPrice", DbDec(Tok(o, "contractPrice")))
            cm.Parameters.AddWithValue("@Price", DbDec(Tok(o, "price")))
            cm.Parameters.AddWithValue("@DrugName", DbStr(Tok(o, "drugName"), 400))
            cm.Parameters.AddWithValue("@Unit", DbStr(Tok(o, "unit"), 80))
            cm.Parameters.AddWithValue("@ResponseBytes", DbInt(Tok(o, "bytes")))
            cm.Parameters.AddWithValue("@Keys", DbStr(Tok(o, "keys"), 800))
            cm.Parameters.AddWithValue("@Note", DbStr(note, 500))
            cm.Parameters.AddWithValue("@Body", DbStr(Tok(o, "body"), 4000))
            cm.ExecuteNonQuery()
        End Using
    End Sub

    Private Shared Function QueryPart(decoded As String, key As String) As String
        If String.IsNullOrEmpty(decoded) Then Return ""
        Dim m = Regex.Match(decoded, "\{" & Regex.Escape(key) & "[:=]([^}]*)\}")
        If Not m.Success Then Return ""
        Return m.Groups(1).Value
    End Function

    Private Shared Function Tok(o As JObject, field As String) As String
        Dim token = o(field)
        If token Is Nothing OrElse token.Type = JTokenType.Null Then Return ""
        Return token.ToString()
    End Function

    Private Shared Function DbStr(value As String, maxLen As Integer) As Object
        If String.IsNullOrEmpty(value) Then Return DBNull.Value
        If value.Length > maxLen Then value = value.Substring(0, maxLen)
        Return value
    End Function

    Private Shared Function DbInt(value As String) As Object
        Dim n As Integer
        If Integer.TryParse(value, n) AndAlso n >= 0 Then Return n
        Return DBNull.Value
    End Function

    Private Shared Function DbDec(value As String) As Object
        Dim n As Decimal
        If Decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, n) Then Return n
        If Decimal.TryParse(value, NumberStyles.Any, CultureInfo.CurrentCulture, n) Then Return n
        Return DBNull.Value
    End Function

    Private Shared Function FhnHookScript() As String
        Return String.Join(vbLf, {
            "try {",
            "  if (!window.jQuery) return 'no-jquery';",
            "  if (window.__fhnHooked) return 'ok';",
            "  window.__fhnCalls = [];",
            "  window.__fhnSeq = 0;",
            "  window.__fhnInFlight = 0;",
            "  window.__fhnQtyKeyups = 0;",
            "  var fhnPush = function (rec) {",
            "    var q = window.__fhnCalls;",
            "    q.push(rec);",
            "    if (q.length > 400) q.splice(0, q.length - 400);",
            "  };",
            "  if (jQuery.fn.populateDrugPrice && !window.__fhnPriceWrapped) {",
            "    var origPrice = jQuery.fn.populateDrugPrice;",
            "    jQuery.fn.populateDrugPrice = function () {",
            "      var el = this && this[0];",
            "      var id = el && el.id ? el.id : '';",
            "      var qtyNow = el ? String(el.value || '') : '';",
            "      var idEl = id ? document.getElementById(id.replace('Qty', 'Id')) : null;",
            "      var drugIdNow = idEl ? String(idEl.value || '') : '';",
            "      var sysEl = document.getElementById('isSystemPrice');",
            "      var sameEl = (el && el === window.__fhnLastPriceEl) ? '1' : '0';",
            "      window.__fhnLastPriceEl = el || null;",
            "      fhnPush({",
            "        seq: ++window.__fhnSeq,",
            "        kind: 'price-fn',",
            "        active: id,",
            "        status: 'enter',",
            "        qty: qtyNow.slice(0, 20),",
            "        drugId: drugIdNow.slice(0, 40),",
            "        inFlight: window.__fhnInFlight,",
            "        keyups: window.__fhnQtyKeyups,",
            "        ms: 0,",
            "        note: 'enter systemPrice=' + (sysEl ? String(sysEl.value || '') : '') + ' sameEl=' + sameEl + ' timerWas=' + (this.timer ? '1' : '0')",
            "      });",
            "      var ret = origPrice.apply(this, arguments);",
            "      setTimeout(function () {",
            "        var qtyEl = id ? document.getElementById(id) : null;",
            "        var idEl2 = id ? document.getElementById(id.replace('Qty', 'Id')) : null;",
            "        var ccEl = id ? document.getElementById(id.replace('Qty', 'ContractCost')) : null;",
            "        var costEl = id ? document.getElementById(id.replace('Qty', 'Cost')) : null;",
            "        var loading = qtyEl && qtyEl.className && qtyEl.className.indexOf('ui-autocomplete-loading') >= 0 ? '1' : '0';",
            "        fhnPush({",
            "          seq: ++window.__fhnSeq,",
            "          kind: 'price-fn',",
            "          active: id,",
            "          status: 'after500',",
            "          qty: qtyEl ? String(qtyEl.value || '').slice(0, 20) : '',",
            "          drugId: idEl2 ? String(idEl2.value || '').slice(0, 40) : '',",
            "          inFlight: window.__fhnInFlight,",
            "          keyups: window.__fhnQtyKeyups,",
            "          ms: 520,",
            "          note: 'after500 contract=' + (ccEl ? String(ccEl.value || '') : '') + ' cost=' + (costEl ? String(costEl.value || '') : '') + ' loading=' + loading",
            "        });",
            "      }, 520);",
            "      return ret;",
            "    };",
            "    window.__fhnPriceWrapped = true;",
            "  }",
            "  document.addEventListener('keyup', function (e) {",
            "    var t = e.target;",
            "    if (!t) return;",
            "    var id = t.id || '';",
            "    var interesting = /^(drugName_|drugQty_|drugDuration_|drugUnit_|drugContractCost_|diagDescr_|inHseSvcName_|labSvcName_|radSvcName_)/.test(id);",
            "    if (!interesting && e.key !== 'Tab') return;",
            "    if (/^drugQty_/.test(id)) window.__fhnQtyKeyups++;",
            "    fhnPush({",
            "      seq: ++window.__fhnSeq,",
            "      kind: 'keyup',",
            "      active: id || t.name || t.tagName || '',",
            "      inFlight: window.__fhnInFlight,",
            "      keyups: window.__fhnQtyKeyups,",
            "      ms: 0,",
            "      status: 'keyup',",
            "      note: 'key=' + e.key + (e.ctrlKey ? ' ctrl' : '') + (e.shiftKey ? ' shift' : '') + ' id=' + id + ' name=' + (t.name || '') + ' val=' + String(t.value || '').slice(0, 80)",
            "    });",
            "  }, true);",
            "  jQuery.ajaxPrefilter(function (options, originalOptions, jqXHR) {",
            "    var url = String(options.url || '');",
            "    var kind = '';",
            "    if (url.indexOf('drug_populatePrice') >= 0) kind = 'drug_populatePrice';",
            "    else if (url.indexOf('supplement_populatePrice') >= 0) kind = 'supplement_populatePrice';",
            "    else if (url.indexOf('drug_populate') >= 0) kind = 'drug_populate';",
            "    else if (url.indexOf('supplement_populate') >= 0) kind = 'supplement_populate';",
            "    else if (url.indexOf('reference-icd') >= 0) kind = 'reference-icd_populate';",
            "    else if (url.indexOf('service_visitPopulate') >= 0) kind = 'service_visitPopulate';",
            "    else if (url.indexOf('lookup_populate') >= 0) kind = 'lookup_populate';",
            "    else return;",
            "    window.__fhnInFlight++;",
            "    var rec = {",
            "      seq: ++window.__fhnSeq,",
            "      kind: kind,",
            "      url: url.slice(0, 1100),",
            "      active: document.activeElement ? (document.activeElement.id || document.activeElement.name || '') : '',",
            "      inFlight: window.__fhnInFlight,",
            "      keyups: window.__fhnQtyKeyups,",
            "      status: 'pending'",
            "    };",
            "    if (kind === 'drug_populatePrice') {",
            "      window.__fhnQtyKeyups = 0;",
            "      try {",
            "        var ae = document.activeElement;",
            "        var id = ae && ae.id ? ae.id : '';",
            "        var rm = id.match(/(\d+)$/);",
            "        var row = rm ? rm[1] : '';",
            "        var qel = row ? (document.getElementById('drugQty_' + row) || document.getElementsByName('visit.drugList[' + row + '].qty')[0]) : null;",
            "        if (!qel) { var qs = document.querySelectorAll('input[id^=""drugQty_""]'); if (qs.length === 1) qel = qs[0]; }",
            "        if (qel) rec.note = 'qtyId=' + (qel.id || '') + ' qtyVal=' + String(qel.value || '').slice(0, 20) + ' active=' + id;",
            "        else if (ae) rec.note = 'liveVal=' + String(ae.value || '').slice(0, 40) + ' active=' + id;",
            "      } catch (ignoreQty) {}",
            "    }",
            "    var t0 = Date.now();",
            "    jqXHR.always(function (a, status, b) {",
            "      rec.ms = Date.now() - t0;",
            "      rec.status = status || '';",
            "      window.__fhnInFlight = Math.max(0, window.__fhnInFlight - 1);",
            "      var data = null, xhr = null;",
            "      if (status === 'success' || status === 'notmodified') { data = a; xhr = b; }",
            "      else { xhr = a; rec.note = ((rec.note ? rec.note + ' ' : '') + String(b == null ? '' : b)).slice(0, 300); }",
            "      try { if (xhr && xhr.responseText) rec.bytes = xhr.responseText.length; } catch (ignore) {}",
            "      try {",
            "        var list = data && (data.drugList || data.supplementList || data.serviceList || data.icdList);",
            "        if (list) {",
            "          rec.hitCount = list.length;",
            "          if (list[0]) {",
            "            rec.keys = Object.keys(list[0]).join(',');",
            "            rec.drugName = list[0].name || list[0].descr || '';",
            "            rec.unit = (list[0].unit && (list[0].unit.descr || list[0].unit)) || '';",
            "            rec.drugId = list[0].drugId || list[0].icdId || list[0].serviceId || '';",
            "            if (list[0].contractPrice != null) rec.contractPrice = list[0].contractPrice;",
            "            if (list[0].price != null) rec.price = list[0].price;",
            "          }",
            "          var keep = list.length > 20 ? 2 : (list.length > 4 ? 3 : list.length);",
            "          rec.body = JSON.stringify(list.slice(0, keep)).slice(0, 3500);",
            "        } else if (data) {",
            "          rec.keys = Object.keys(data).join(',');",
            "          rec.body = JSON.stringify(data).slice(0, 1800);",
            "        }",
            "      } catch (err) { rec.note = String(err).slice(0, 300); }",
            "      fhnPush(rec);",
            "    });",
            "  });",
            "  window.__fhnHooked = true;",
            "  return 'ok';",
            "} catch (e) { return 'ERR ' + e; }"
        })
    End Function


    Private Function FuzzyMatch(portalName As String, claimName As String) As Boolean
        If String.IsNullOrWhiteSpace(portalName) OrElse String.IsNullOrWhiteSpace(claimName) Then Return False
        Dim p = portalName.ToUpper().Trim()
        Dim c = claimName.ToUpper().Trim()
        Return p.Contains(c) OrElse c.Contains(p) OrElse p.Split(" "c).Intersect(c.Split(" "c)).Count() >= 2
    End Function

End Class
