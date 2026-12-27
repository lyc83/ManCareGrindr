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
        If loginInfo Is Nothing OrElse ac Is Nothing Then Return False
        Dim toLoad As String = If(loginInfo.ManagedCareNumber, "")
        If toLoad <> "" AndAlso ac.loadedPortal = toLoad Then Return True

        Dim detail As ManagedCareDetail = loginInfo.Scheme?.ManagedCareDetail
        If detail Is Nothing OrElse String.IsNullOrWhiteSpace(detail.LoginURL) Then Return False

        ac.Clear()
        ac.Nav(detail.LoginURL)

        Dim weID As New ManagedCareWebElement(detail.LoginIDElement)
        Dim wePW As New ManagedCareWebElement(detail.LoginPwdElement)
        Dim weSub As New ManagedCareWebElement(detail.LoginSubmitElement)

        If loginInfo.UserID <> "" AndAlso weID.Name <> "" Then
            ac.setValue(weID.Type, weID.Name, loginInfo.UserID)
        End If
        If loginInfo.Password <> "" AndAlso wePW.Name <> "" Then
            ac.setValue(wePW.Type, wePW.Name, loginInfo.Password)
        End If
        ac.click(weSub.Type, weSub.Name)
        Sleep(3)

        ac.click(iType.ID, "appLoginOtp_0")

        Dim auth As String = ac.getText(iType.ClassName, "LastMsg").RemoveWhiteSpace
        If auth = "Authentication Fail." Then Return False
        ac.click(iType.Name, "CancelAction", True)
        ac.click(iType.ID, "details-button", True)
        ac.click(iType.ID, "proceed-link", True)

        Dim success As Boolean = OTPService.SubmitLoginOtp(ac, toLoad, loginInfo.StoreID)
        ac.AcceptAlert()
        If success Then ac.loadedPortal = toLoad
        Return success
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
        NoteFhn(ac, claim, "patient-open", "patient_list", durationMs:=FhnMs(sw))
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
            NoteFhn(ac, claim, "patient-verify", "kind=" & idKind & " clicked=" & submitted, durationMs:=FhnMs(sw))
            NoteFhn(ac, claim, "patient-result", "kind=" & idKind, body:=FhnPatientSnap(ac))

            Dim ID_SELECT_COMPANY As String = "patientRetrieve_0"
            Dim XP_REGISTER_PATIENT As String = "//input[@type='submit' and @value='Register']"
            Dim sawCompany As Boolean = False

            For i As Integer = 0 To 9
                If ac.elementExists(iType.XPath, XP_REGISTER_PATIENT) Then
                    NoteFhn(ac, claim, "patient-hit", "register kind=" & idKind & " i=" & i)
                    Logger.Log("03A", claim.StoreID, $"Register - By {pID}")
                    ac.click(iType.XPath, XP_REGISTER_PATIENT, True)

                    Dim dupe As String = ac.getText(iType.ID, "duplicatePatientCheckDialog")
                    If dupe.Contains("duplicate") Then
                        If claim.ForceNewVisit Then
                            Dim okClicked = ac.click(iType.XPath, "//div[@id='duplicatePatientCheckDialog']/parent::div//div[contains(@class,'ui-dialog-buttonset')]/button[normalize-space(.)='OK']")
                            Logger.Log("03A", claim.StoreID, "Register - duplicate, new visit OK=" & okClicked.ToString())
                            NoteFhn(ac, claim, "patient-dupe", "ok=" & okClicked.ToString())
                            For waitOk As Integer = 1 To 15
                                Dim landed = ac.getText(iType.ID, "pageTitle")
                                If landed.Contains("Edit Visit") OrElse landed.Contains("View Visit") Then Exit For
                                Sleep(5)
                            Next
                        Else
                            Dim dupeVisitInfo As String = dupe.RegexFirstCapGrp("\[(.*?)\]")
                            If dupeVisitInfo IsNot Nothing Then
                                Dim dupeVisitNumber = dupeVisitInfo.Split(",")(0)
                                Logger.Log("03A", claim.StoreID, $"Register - Found duplicate - {dupeVisitNumber}")
                                ac.Nav($"https://doctor.fhn3.com/visit_retrieve?visit.visitId={dupeVisitNumber}")
                            End If
                        End If
                    End If

                    Dim title As String = ac.getText(iType.ID, "pageTitle")
                    If title.Contains("Edit Visit") Then
                        Logger.Log("03A", claim.StoreID, "Register - Success")
                        Return True
                    ElseIf title.Contains("View Visit") Then
                        If claim.ForceNewVisit Then
                            Logger.Log("03A", claim.StoreID, "Register - duplicate stayed on the old visit")
                            Return False
                        End If
                        claim.TPAID = ac.getText(iType.ID, "pageTitle").RegexFirstCapGrp("View Visit: (.*)").RemoveWhiteSpace
                        claim.Amount = GetFhnClaimAmount(ac)
                        claim.MarkClaimDone()
                        Logger.Log("03A", claim.StoreID, "Register - Failed 001")
                        Return False
                    Else
                        Logger.Log("03A", claim.StoreID, "Register - Failed 002")
                        Return False
                    End If

                ElseIf ac.elementExists(iType.ID, ID_SELECT_COMPANY) Then
                    If Not sawCompany Then
                        sawCompany = True
                        NoteFhn(ac, claim, "patient-hit", "company kind=" & idKind & " i=" & i, body:=FhnPatientSnap(ac))
                    End If
                    Logger.Log("03A", claim.StoreID, "Register - Need select Company")
                    FhnSelectCompany(ac, claim)
                Else
                    ac.scrollToBottomLeft()
                    Sleep(2)
                End If
            Next

            NoteFhn(ac, claim, "patient-miss", "kind=" & idKind & " pollCap=10", body:=FhnPatientSnap(ac))
            errMsg &= pID & ":" & ac.getTextParseTags(iType.ClassName, "errorMessage")
        Next

        errMsg = CleanFhnErrorMessage(errMsg)
        If errMsg = "" Then errMsg = "Unknown Error"
        claim.MarkClaimFailed(errMsg)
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
        Dim tables = ac.getElements(iType.TagName, "table")
        For Each tbl In tables
            Dim str As String = tbl.GetAttribute("innerHTML").Replace(vbCrLf, "").Replace(" ", "")
            Dim amount As String = str.RegexFirstCapGrp("ClaimAmount<\/td><tdclass=""tdValueR"">(.*?)<\/td>")
            If IsNumeric(amount) Then Return CDec(amount)
        Next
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

        Dim claimableEntries = claim.InvoiceItemEntries.
            Where(Function(x) Not unclaimableItemIDs.Contains(x.ItemID) AndAlso x.Item.IsManagedCare).ToList()

        Dim missing As String = "Not Claimable - "
        missing &= GetStrMissing(claimableEntries.Where(Function(x) x.ItemType = 0 AndAlso x.Quantity > 0 AndAlso x.DrugFHN Is Nothing).ToList())
        Dim drugs = claimableEntries.Where(Function(x) x.ItemType = ItemType.Medication AndAlso x.Quantity > 0 AndAlso x.DrugFHN IsNot Nothing).ToList()
        missing &= GetStrMissing(claimableEntries.Where(Function(x) {5, 9}.Contains(x.ItemType) AndAlso x.Quantity > 0 AndAlso x.ProcFHN Is Nothing).ToList())
        Dim procs = claimableEntries.Where(Function(x) (x.ItemType = ItemType.Procedure Or x.ItemType = ItemType.Investigation) AndAlso x.Quantity > 0 AndAlso x.ProcFHN IsNot Nothing).ToList()

        If claim.Visit.VisitDiagnoses Is Nothing Then
            claim.MarkClaimFailed("No Diagnoses Selected!")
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
        For retry As Integer = 1 To 3
            InstallFhnHook(ac)
            claim.Watch?.CheckAbort()
            Dim failures As Integer = 0
            FhnFillDiagnosis(ac, claim, diagList)
            FlushFhnCalls(ac, claim, "diagnosis")
            ac.scrollToBottomLeft()
            If retry = 1 Then claim.Watch?.Hold("Drugs")
            claim.Watch?.CheckAbort()
            If Not FhnFillDrugs(ac, claim, drugs) Then failures += 1
            FlushFhnCalls(ac, claim, "drugs")
            ac.scrollToBottomLeft()
            If retry = 1 Then claim.Watch?.Hold("Procedures")
            claim.Watch?.CheckAbort()
            If Not FhnFillProcedures(ac, claim, procs) Then failures += 1
            FlushFhnCalls(ac, claim, "procedures")
            ac.scrollToBottomLeft()
            If failures > 0 Then
                NoteFhn(ac, claim, "refresh", "retry=" & retry & " failures=" & failures)
                FlushFhnCalls(ac, claim, "before-refresh")
                ac.Refresh()
            Else
                success = True
                Exit For
            End If
        Next

        If Not success Then Return 0

        Dim conTotal As Decimal = ac.getValue(iType.ID, "patientContractConsultPrice")
        Dim medTotal As Decimal = FhnGetDrugTotal(ac, drugs.Count)
        Dim prcTotal As Decimal = FhnGetProcTotal(ac, procs.Count)

        If conTotal + medTotal + prcTotal < 12 Then
            NoteFhn(ac, claim, "consult-floor", "con=" & conTotal & " med=" & medTotal & " prc=" & prcTotal)
            ac.Refresh()
            InstallFhnHook(ac)
            Dim zeroConsultSelected As Boolean = False
            While Not zeroConsultSelected
                zeroConsultSelected = ac.selectDropOption(iType.ID, "patientContractConsultPrice", "0")
            End While
            FhnFillDiagnosis(ac, claim, diagList)
            Dim nameCommit = FhnCommitAutocomplete(ac, "visit.inHseSvcList[0].name", "Consultation Only", 1000)
            Dim setCost As String = ac.getValue(iType.Name, "visit.inHseSvcList[0].contractCost")
            If setCost = "" Then
                NoteFhn(ac, claim, "consult-floor", "inhouse cost still empty after Consultation Only " & nameCommit)
                ac.Refresh()
                InstallFhnHook(ac)
                FhnFillDiagnosis(ac, claim, diagList)
            Else
                Dim wrote = FhnWriteInput(ac, "visit.inHseSvcList[0].contractCost", "12")
                NoteFhn(ac, claim, "consult-floor", "wrote inhouse contractCost 12, portal had " & setCost & " " & nameCommit & " write=" & wrote)
            End If
            FlushFhnCalls(ac, claim, "consult-floor")
        End If

        claim.Watch?.Hold("Submit")
        claim.Watch?.CheckAbort()
        ac.scrollToBottomLeft()
        ac.click(iType.ID, "saveVisitButton")
        ac.scrollToBottomLeft()
        ac.click(iType.ID, "visitActionSubmit")
        NoteFhn(ac, claim, "save-click", "saveVisitButton then visitActionSubmit", body:=FhnPageFacts(ac))

        Dim message As String = ""
        Dim lastMessage As String = ""
        Dim submitSuccess As Boolean = False
        For i As Integer = 0 To 20
            message = ac.getText(iType.XPath, "//*[@id='main']/table/tbody/tr/td/div[1]/ul/li/span")
            If message <> lastMessage AndAlso message <> "" Then
                NoteFhn(ac, claim, "save-poll", "i=" & i & " " & message)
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
            claim.TPAID = ac.getText(iType.ID, "pageTitle").RegexFirstCapGrp("View Visit: (.*)").RemoveWhiteSpace
            claim.Amount = GetFhnClaimAmount(ac)
            If missing <> "Not Claimable - " Then claim.Remarks &= missing
            claim.MarkClaimDone()
            Return 1
        Else
            Dim notice As String = ac.getTextParseTags(iType.ClassName, "noticeMessage")
            If notice <> "" Then claim.MarkClaimFailed(notice)
            Return 0
        End If
    End Function

    Private Sub FhnFillDiagnosis(ac As AspenChrome, claim As ManagedCareClaim, diagList As List(Of DiagnosisFHN))
        Dim hasChronic As Boolean = False
        Dim firstDiag As Boolean = True
        For i = 0 To diagList.Count - 1
            If Not firstDiag Then
                Dim added = FhnAddRow(ac, "diagCount", "diagDescr_" & i.ToString(), $"visit.diagnosisList[{i}].descr")
                NoteFhn(ac, claim, "diag-add", "called=" & added & " index=" & i, diagList(i).Code)
            End If
            If diagList(i).DiagType.Contains("Chronic") Then hasChronic = True
            Dim sw = Stopwatch.StartNew()
            Dim wantChronic = diagList(i).DiagType IsNot Nothing AndAlso diagList(i).DiagType.Contains("Chronic")
            Dim probe = FhnProbeWriteDiagnosis(ac, i, diagList(i).Code, wantChronic)
            Dim icdNow = ac.getValue(iType.Name, $"visit.diagnosisList[{i}].icdId")
            Dim committed = ""
            If String.IsNullOrWhiteSpace(icdNow) Then
                committed = FhnCommitAutocomplete(ac, $"visit.diagnosisList[{i}].descr", diagList(i).Code, 1000)
                icdNow = ac.getValue(iType.Name, $"visit.diagnosisList[{i}].icdId")
            End If
            NoteFhn(ac, claim, "diag-set",
                    "ms=" & sw.ElapsedMilliseconds &
                    " probe=" & probe &
                    If(committed = "", "", " fallback=" & committed) &
                    " icdId=" & icdNow &
                    " type=" & diagList(i).DiagType,
                    diagList(i).Code,
                    durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)))
            FlushFhnCalls(ac, claim, "diagnosis")
            firstDiag = False
        Next
        If hasChronic Then ac.selectDropOption(iType.Name, "visit.illType.value", "002")
    End Sub

    Private Function FhnFillDrugs(ac As AspenChrome, claim As ManagedCareClaim, drugs As List(Of InvoiceItemEntry)) As Boolean
        Dim isDrugFormulary As Boolean = ac.getValue(iType.ID, "isDrugFormulary")
        Dim isBlue As Boolean = (ac.getValue(iType.Name, "visit.scheme.contractColour") = "#4096EE")
        Dim partnerName As String = ac.getValue(iType.Name, "visit.patient.partner.name")

        Dim hasMedicationExemptions As Boolean = partnerName IsNot Nothing AndAlso partnerName.Contains("Singapore Life")

        Dim drugsDone As New List(Of String)

        For Each drug In drugs
            Dim df As DrugFHN = drug.DrugFHN
            If hasMedicationExemptions AndAlso {"DANZ", "SYLEF90", "GORAS"}.Contains(drug.ItemCode) Then Continue For
            If drugsDone.Contains(df.DrugCode) Then Continue For

            Dim unitprice As Decimal = MaxOf(df.UnitPrice, df.MaxPrice, drug.UnitPrice / drug.ConversionFHN) * If(isBlue, 1.1, 1.0)
            Dim totalQty As Integer = drugs.Where(Function(d) d.DrugFHN.DrugCode = df.DrugCode).Sum(Function(d) d.Quantity)
            Dim correctedQty As Integer = FhnQty(drug.ItemCode, totalQty, drug.ConversionFHN)
            Dim subTotal As Decimal = Math.Floor(unitprice * correctedQty * 10) / 10

            If correctedQty = 0 Then Continue For

            Dim rowNo As Integer = drugsDone.Count
            If rowNo > 0 Then
                Dim added = FhnAddRow(ac, "drugCount", "drugName_" & rowNo.ToString(), $"visit.drugList[{rowNo}].name")
                NoteFhn(ac, claim, "drug-add", "called=" & added & " row=" & rowNo, df.DrugName, CStr(correctedQty))
            End If

            If rowNo = 0 Then
                NoteFhn(ac, claim, "drug-dom", "before first drug", body:=FhnDom(ac))
            End If

            Dim sw = Stopwatch.StartNew()
            Dim nameField = $"visit.drugList[{rowNo}].name"
            Dim try1 = FhnCommitAutocomplete(ac, nameField, df.DrugName, 600)
            Dim nameId = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].drugId")
            Dim try2 = ""
            If String.IsNullOrWhiteSpace(nameId) Then
                try2 = FhnCommitAutocomplete(ac, nameField, df.DrugName, 600)
                nameId = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].drugId")
            End If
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
            If String.IsNullOrWhiteSpace(nameId) Then
                NoteFhn(ac, claim, "drug-wait",
                        "polls=0 ms=" & sw.ElapsedMilliseconds & " timedOut=true no-id",
                        df.DrugName, CStr(correctedQty), nameId,
                        durationMs:=CInt(Math.Min(sw.ElapsedMilliseconds, Integer.MaxValue)),
                        body:=FhnRowSnap(ac, rowNo))
                FlushFhnCalls(ac, claim, "drug")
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

            sw.Restart()
            Dim sleepcount As Integer = 0
            Dim pricePending = priceKick.StartsWith("sent") OrElse priceKick = ""
            While pricePending AndAlso ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost") = ""
                Sleep(1)
                sleepcount += 1
                If sleepcount >= 35 Then Exit While
            End While
            Dim amountNow = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost")
            If amountNow = "" AndAlso Not isDrugFormulary Then
                wroteAmount = FhnWriteDrugAmount(ac, rowNo, CStr(subTotal))
                amountNow = ac.getValue(iType.Name, $"visit.drugList[{rowNo}].contractCost")
            End If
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

            drugsDone.Add(df.DrugCode)
        Next
        Return True
    End Function


    Private Function FhnFillProcedures(ac As AspenChrome, claim As ManagedCareClaim, procs As List(Of InvoiceItemEntry)) As Boolean
        Dim isBlue As Boolean = (ac.getValue(iType.Name, "visit.scheme.contractColour") = "#4096EE")

        For i = 0 To procs.Count - 1
            Dim ie = procs(i)
            Dim pf = ie.ProcFHN
            Dim qtyText = CInt(ie.Quantity).ToString(CultureInfo.InvariantCulture)
            Dim unitprice As Decimal = MaxOf(pf.UnitPrice, ie.UnitPrice) * 1.1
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
    Private Function FhnCommitAutocomplete(ac As AspenChrome, fieldName As String, value As String, capMs As Integer) As String
        Dim elem = ac.findElement(iType.Name, fieldName)
        If elem Is Nothing Then Return "missing"
        Try
            ac.jsExecute("if (window.jQuery) jQuery('ul.ui-autocomplete').hide();")
            elem.SendKeys(OpenQA.Selenium.Keys.Control + "A")
            elem.SendKeys(OpenQA.Selenium.Keys.Delete)
            elem.SendKeys(If(value, ""))
        Catch ex As Exception
            Return "ERR " & ex.Message
        End Try

        Dim sw = Stopwatch.StartNew()
        Dim items As Integer = 0
        Dim readable As Boolean = False
        Do
            Dim n As Integer
            If Integer.TryParse(FhnVisibleMenuCount(ac), n) Then
                readable = True
                items = n
                If items > 0 Then Exit Do
            End If
            If sw.ElapsedMilliseconds >= capMs Then Exit Do
            System.Threading.Thread.Sleep(50)
        Loop

        Dim committed As Boolean = False
        If items > 0 OrElse Not readable Then
            Try
                elem.SendKeys(OpenQA.Selenium.Keys.Down)
                elem.SendKeys(OpenQA.Selenium.Keys.Enter)
                committed = True
            Catch ex As Exception
                Return "menu=" & items & " ms=" & sw.ElapsedMilliseconds & " ERR " & ex.Message
            End Try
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

    Private Function FhnPageNote(ac As AspenChrome) As String
        Return "formulary=" & ac.getValue(iType.ID, "isDrugFormulary") &
               " systemPrice=" & ac.getValue(iType.ID, "isSystemPrice") &
               " colour=" & ac.getValue(iType.Name, "visit.scheme.contractColour") &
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

    Private Const URL_FHN_VISITLIST As String = "https://doctor.fhn3.com/visit_list"
    Private Const URL_FHN_RETURNED As String = "visit_search?queryStr={{visitId=}{fromDate=}{toDate=}{patientName:}{patientNatlIdn=}{patientHealthCardIdn=}{companyName:}{visitStatus=002}}&_search=false&rows=1000&page=1&sidx=visit_id&sord=desc"

    Public Sub LogReturnScan(storeId As Integer, scheme As String, note As String, records As Integer, listed As Integer)
        Dim detail = If(note, "").Trim()
        If detail <> "" Then detail &= " "
        detail &= "records=" & records.ToString() & " listed=" & listed.ToString()
        InsertReturnCall(storeId, scheme, "", "return-scan", "scan", "", "", "", "", "", detail, -1, listed, URL_FHN_RETURNED)
    End Sub

    Public Function CheckReturned(ac As AspenChrome, storeId As Integer, scheme As String, progress As Action(Of Integer, Integer), keepGoing As Func(Of Integer, Integer, Boolean)) As Boolean
        ChkDebug(storeId, scheme, "start")
        If Not KeepScanning(keepGoing, 0, 0) Then
            ChkDebug(storeId, scheme, "stopped before list")
            Return False
        End If
        If ac Is Nothing OrElse Not ac.IsOpen() Then
            ChkDebug(storeId, scheme, "window closed before list")
            LogReturnScan(storeId, scheme, "window closed", 0, 0)
            Return False
        End If
        ChkDebug(storeId, scheme, "wait login 1s " & ChkPage(ac))
        AspenChrome.Sleep(10)
        ChkDebug(storeId, scheme, "after login 1s " & ChkPage(ac))
        ChkDebug(storeId, scheme, "open " & URL_FHN_VISITLIST)
        If Not ac.Nav(URL_FHN_VISITLIST) Then
            ChkDebug(storeId, scheme, "visit_list failed " & ChkPage(ac))
            LogReturnScan(storeId, scheme, "visit_list failed", 0, 0)
            Return True
        End If
        Dim here = ChkPage(ac)
        Dim onList = here.IndexOf("visit_list", StringComparison.OrdinalIgnoreCase) >= 0
        If Not onList Then
            ChkDebug(storeId, scheme, "still " & here & ", open visit_list again")
            ac.Nav(URL_FHN_VISITLIST)
            here = ChkPage(ac)
            onList = here.IndexOf("visit_list", StringComparison.OrdinalIgnoreCase) >= 0
        End If
        ChkDebug(storeId, scheme, "on visit_list=" & onList.ToString() & " " & here)
        ChkDebug(storeId, scheme, "hold 1s " & ChkPage(ac))
        AspenChrome.Sleep(10)
        ChkDebug(storeId, scheme, "after 1s " & ChkPage(ac))

        Dim raw As String = ""
        ChkDebug(storeId, scheme, "search " & URL_FHN_RETURNED)
        Try
            raw = ac.FetchText(URL_FHN_RETURNED)
        Catch ex As Exception
            ChkDebug(storeId, scheme, "search failed " & ex.Message)
            LogReturnScan(storeId, scheme, "search failed " & ex.Message, 0, 0)
            Return True
        End Try
        If raw Is Nothing Then raw = ""
        raw = raw.Trim().TrimStart(ChrW(&HFEFF))
        ChkDebug(storeId, scheme, "search bytes=" & raw.Length.ToString() & " " & ChkPreview(raw))
        If raw = "" OrElse raw(0) <> "{"c Then
            Dim preview = ChkPreview(raw)
            If preview.Length > 160 Then preview = preview.Substring(0, 160)
            LogReturnScan(storeId, scheme, "not json " & preview, 0, 0)
            ChkDebug(storeId, scheme, "not json, clinic done")
            Return True
        End If

        Dim root As JObject
        Try
            root = JObject.Parse(raw)
        Catch ex As Exception
            ChkDebug(storeId, scheme, "bad json " & ex.Message)
            LogReturnScan(storeId, scheme, "bad json " & ex.Message, 0, 0)
            Return True
        End Try

        Dim records As Integer = 0
        Dim recordsKnown = Integer.TryParse(JStr(root, "records"), records)
        Dim visits As New List(Of JObject)
        Dim list = TryCast(root("visitList"), JArray)
        If list IsNot Nothing Then
            For Each token In list
                Dim row = TryCast(token, JObject)
                If row IsNot Nothing Then visits.Add(row)
            Next
        End If
        Dim listed = visits.Count
        Dim scanNote = "ok"
        If listed = 0 Then
            scanNote = "none"
        ElseIf recordsKnown AndAlso records > listed Then
            scanNote = "short page"
        End If
        ChkDebug(storeId, scheme, scanNote & " records=" & records.ToString() & " listed=" & listed.ToString())
        LogReturnScan(storeId, scheme, scanNote, records, listed)
        ReportReturn(progress, 0, listed)
        If listed = 0 OrElse fhnLogBroken Then
            ChkDebug(storeId, scheme, "clinic done listed=" & listed.ToString() & " logBroken=" & fhnLogBroken.ToString())
            Return True
        End If

        For i = 0 To visits.Count - 1
            If Not KeepScanning(keepGoing, i, listed) Then
                ChkDebug(storeId, scheme, "paused or stopped at " & (i + 1).ToString() & "/" & listed.ToString())
                Return False
            End If
            If Not ac.IsOpen() Then
                ChkDebug(storeId, scheme, "window closed at " & (i + 1).ToString() & "/" & listed.ToString())
                LogReturnScan(storeId, scheme, "window closed", records, listed)
                Return False
            End If
            Dim row = visits(i)
            Dim visitId = JStr(row, "visitId", "VisitId")
            Dim patient = JStr(row, "patientName")
            Dim company = JStr(row, "companyName")
            Dim visitDate = JStr(row, "visitDate")
            Dim natlId = JStr(row, "patientNatlIdn")
            Dim status = JStr(row, "statusDescr")
            If status = "" Then status = "Returned"
            Dim note = "ok"
            If Not Regex.IsMatch(visitId, "^\d{1,12}$") Then
                note = "bad id"
                InsertReturnCall(storeId, scheme, visitId, "return-reason", status, patient, company, visitDate, natlId, "", note, i, -1, Nothing)
            Else
                ChkDebug(storeId, scheme, "open visit " & (i + 1).ToString() & "/" & listed.ToString() & " id=" & visitId)
                FhnOpenReturnedVisit(ac, visitId)
                If Not ac.IsOpen() Then
                    ChkDebug(storeId, scheme, "window closed on visit " & visitId)
                    InsertReturnCall(storeId, scheme, visitId, "return-reason", status, patient, company, visitDate, natlId, "", "window closed", i, -1, Nothing)
                    Return False
                End If
                Dim reason = FhnWaitReturnReason(ac)
                Dim body = reason
                If reason = "" OrElse reason.StartsWith("ERR ") Then
                    note = "no reason row"
                    body = ""
                ElseIf reason = "empty" Then
                    note = "empty"
                    body = ""
                End If
                InsertReturnCall(storeId, scheme, visitId, "return-reason", status, patient, company, visitDate, natlId, body, note, i, -1, Nothing)
            End If
            ChkDebug(storeId, scheme, "visit " & visitId & " " & note & " " & ChkPage(ac))
            If fhnLogBroken Then
                ChkDebug(storeId, scheme, "log broken at visit " & visitId)
                Return True
            End If
            ReportReturn(progress, i + 1, listed)
        Next
        ChkDebug(storeId, scheme, "clinic done")
        Return True
    End Function

    Public Function SubmitReturned(ac As AspenChrome, storeId As Integer, scheme As String, year As Integer, month As Integer, progress As Action(Of Integer, Integer), keepGoing As Func(Of Integer, Integer, Boolean)) As Boolean
        SubDebug(storeId, scheme, "start")
        If Not KeepScanning(keepGoing, 0, 0) Then
            SubDebug(storeId, scheme, "stopped before list")
            Return False
        End If
        If ac Is Nothing OrElse Not ac.IsOpen() Then
            SubDebug(storeId, scheme, "window closed before list")
            Return False
        End If
        SubDebug(storeId, scheme, "wait login 1s " & ChkPage(ac))
        AspenChrome.Sleep(10)
        SubDebug(storeId, scheme, "after login 1s " & ChkPage(ac))
        SubDebug(storeId, scheme, "open " & URL_FHN_VISITLIST)
        If Not ac.Nav(URL_FHN_VISITLIST) Then
            SubDebug(storeId, scheme, "visit_list failed " & ChkPage(ac))
            Return True
        End If
        Dim here = ChkPage(ac)
        If here.IndexOf("visit_list", StringComparison.OrdinalIgnoreCase) < 0 Then
            SubDebug(storeId, scheme, "still " & here & ", open visit_list again")
            ac.Nav(URL_FHN_VISITLIST)
            here = ChkPage(ac)
        End If
        SubDebug(storeId, scheme, "on visit_list=" & (here.IndexOf("visit_list", StringComparison.OrdinalIgnoreCase) >= 0).ToString() & " " & here)
        AspenChrome.Sleep(10)
        SubDebug(storeId, scheme, "after 1s " & ChkPage(ac))

        Dim raw As String = ""
        Try
            raw = ac.FetchText(URL_FHN_RETURNED)
        Catch ex As Exception
            SubDebug(storeId, scheme, "search failed " & ex.Message)
            Return True
        End Try
        If raw Is Nothing Then raw = ""
        raw = raw.Trim().TrimStart(ChrW(&HFEFF))
        SubDebug(storeId, scheme, "search bytes=" & raw.Length.ToString() & " " & ChkPreview(raw))
        If raw = "" OrElse raw(0) <> "{"c Then
            SubDebug(storeId, scheme, "not json, clinic done")
            Return True
        End If
        Dim root As JObject
        Try
            root = JObject.Parse(raw)
        Catch ex As Exception
            SubDebug(storeId, scheme, "bad json " & ex.Message)
            Return True
        End Try
        Dim recordsText = JStr(root, "records")
        Dim visits As New List(Of JObject)
        Dim list = TryCast(root("visitList"), JArray)
        If list IsNot Nothing Then
            For Each token In list
                Dim row = TryCast(token, JObject)
                If row IsNot Nothing Then visits.Add(row)
            Next
        End If
        SubDebug(storeId, scheme, "records=" & recordsText & " listed=" & visits.Count.ToString())
        ReportReturn(progress, 0, visits.Count)
        If visits.Count = 0 Then Return True

        For i = 0 To visits.Count - 1
            If Not KeepScanning(keepGoing, i, visits.Count) Then
                SubDebug(storeId, scheme, "paused or stopped at " & (i + 1).ToString() & "/" & visits.Count.ToString())
                Return False
            End If
            If Not ac.IsOpen() Then
                SubDebug(storeId, scheme, "window closed at " & (i + 1).ToString() & "/" & visits.Count.ToString())
                Return False
            End If
            Dim visitId = JStr(visits(i), "visitId", "VisitId")
            If Not Regex.IsMatch(visitId, "^\d{1,12}$") Then
                SubDebug(storeId, scheme, "bad id " & visitId)
            Else
                SubDebug(storeId, scheme, "open visit " & (i + 1).ToString() & "/" & visits.Count.ToString() & " id=" & visitId)
                FhnOpenReturnedVisit(ac, visitId)
                SubDebug(storeId, scheme, "opened " & visitId & " " & ChkPage(ac))
                RepairReturnedVisit(ac, storeId, year, month, visitId)
            End If
            If Not ac.IsOpen() Then
                SubDebug(storeId, scheme, "window closed after visit " & visitId)
                Return False
            End If
            ReportReturn(progress, i + 1, visits.Count)
        Next
        SubDebug(storeId, scheme, "clinic done")
        Return True
    End Function

    Private Sub RepairReturnedVisit(ac As AspenChrome, storeId As Integer, year As Integer, month As Integer, visitId As String)
        Dim reason = FhnWaitReturnReason(ac)
        SubDebug(storeId, "03A", "visit " & visitId & " reason=" & ChkPreview(reason))
        If reason IsNot Nothing AndAlso reason.IndexOf("refer", StringComparison.OrdinalIgnoreCase) >= 0 Then
            SubDebug(storeId, "03A", "visit " & visitId & " skip refer")
            Return
        End If
        Dim portal = FhnReadPortalDiagnoses(ac)
        If portal Is Nothing Then
            SubDebug(storeId, "03A", "visit " & visitId & " diagnosis table not ready " & ChkPage(ac))
            Return
        End If
        SubDebug(storeId, "03A", "visit " & visitId & " portal=" & If(portal.Codes.Count = 0, "none", String.Join(",", portal.Codes)) & " next=" & portal.NextIndex.ToString() & " add=" & portal.MustAdd.ToString() & " text=" & portal.RawText)
        Dim claimId = FindReturnedClaimId(storeId, visitId, year, month)
        If claimId = 0 Then
            SubDebug(storeId, "03A", "visit " & visitId & " no 03A claim")
            Return
        End If
        Dim shell As New ManagedCareClaim()
        shell.ID = claimId
        Dim claim = shell.FullLoad()
        If claim Is Nothing Then
            SubDebug(storeId, "03A", "visit " & visitId & " claim " & claimId.ToString() & " did not load")
            Return
        End If
        Dim why = ""
        Dim diagList = BuildFhnDiagList(claim, why)
        If diagList Is Nothing Then
            SubDebug(storeId, "03A", "visit " & visitId & " claim " & claimId.ToString() & " " & why)
            Return
        End If
        Dim have As New HashSet(Of String)(portal.Codes, StringComparer.OrdinalIgnoreCase)
        Dim missing As New List(Of DiagnosisFHN)
        For Each diag In diagList
            If diag Is Nothing OrElse String.IsNullOrWhiteSpace(diag.Code) Then Continue For
            If Not have.Contains(diag.Code) Then missing.Add(diag)
        Next
        SubDebug(storeId, "03A", "visit " & visitId & " claim " & claimId.ToString() & " want=" & String.Join(",", diagList.Select(Function(d) d.Code)) & " missing=" & If(missing.Count = 0, "none", String.Join(",", missing.Select(Function(d) d.Code))))
        If missing.Count = 0 Then Return

        Dim index = portal.NextIndex
        Dim mustAdd = portal.MustAdd
        Dim added As New List(Of String)
        Dim hasChronic = False
        For Each diag In missing
            If mustAdd Then
                Dim rowAdded = FhnAddRow(ac, "diagCount", "diagDescr_" & index.ToString(), "visit.diagnosisList[" & index.ToString() & "].descr")
                SubDebug(storeId, "03A", "visit " & visitId & " add row " & index.ToString() & " " & rowAdded)
                If rowAdded <> "added" Then Return
            Else
                SubDebug(storeId, "03A", "visit " & visitId & " use empty row " & index.ToString())
            End If
            If Not FhnWriteDiagnosisAt(ac, claim, diag, index) Then
                SubDebug(storeId, "03A", "visit " & visitId & " write failed " & diag.Code & " index=" & index.ToString())
                Return
            End If
            added.Add(diag.Code)
            If diag.DiagType IsNot Nothing AndAlso diag.DiagType.Contains("Chronic") Then hasChronic = True
            mustAdd = True
            index += 1
        Next
        If hasChronic Then
            ac.selectDropOption(iType.Name, "visit.illType.value", "002")
            SubDebug(storeId, "03A", "visit " & visitId & " ill type 002")
        Else
            SubDebug(storeId, "03A", "visit " & visitId & " ill type unchanged")
        End If
        If Not FhnSaveThenSubmit(ac, storeId, visitId) Then Return
        SaveReturnedRemark(claimId, added)
        SubDebug(storeId, "03A", "visit " & visitId & " remark " & String.Join(", ", added))
    End Sub

    Private Function FhnReadPortalDiagnoses(ac As AspenChrome) As PortalDiagState
        For n = 1 To 20
            Dim raw = FhnJs(ac,
                "return (function(){" &
                "var box=document.getElementById('diagDescr_0');" &
                "if(!box) return '';" &
                "var nodes=document.querySelectorAll('input[id^=""diagDescr_""]');" &
                "var codes=[];" &
                "var shown=[];" &
                "var lastEmpty=true;" &
                "for(var i=0;i<nodes.length;i++){" &
                "var v=(nodes[i].value||'').replace(/\s+/g,' ').trim();" &
                "if(i===nodes.length-1) lastEmpty=!v;" &
                "if(!v) continue;" &
                "var parts=v.split(' / ');" &
                "if(parts.length>=2 && parts[1].trim()) codes.push(parts[1].trim());" &
                "else v='UNPARSED '+v;" &
                "shown.push(v);" &
                "}" &
                "var next=lastEmpty?Math.max(0,nodes.length-1):nodes.length;" &
                "return (lastEmpty?'use':'add')+'|'+next+'|'+codes.join(',')+'|'+shown.join(' || ');" &
                "})();")
            If raw IsNot Nothing AndAlso raw <> "" AndAlso Not raw.StartsWith("ERR ") Then
                Dim bits = raw.Split(New String() {"|"}, 4, StringSplitOptions.None)
                Dim state As New PortalDiagState()
                state.MustAdd = bits(0) = "add"
                If bits.Length > 1 Then Integer.TryParse(bits(1), state.NextIndex)
                If bits.Length > 2 AndAlso bits(2) <> "" Then state.Codes.AddRange(bits(2).Split(","c))
                If bits.Length > 3 Then state.RawText = bits(3)
                Return state
            End If
            If n = 1 OrElse n = 20 Then Debug.WriteLine("SubRet portal read " & n.ToString() & " " & If(raw, ""))
            If Not ac.IsOpen() Then Return Nothing
            AspenChrome.Sleep(5)
        Next
        Return Nothing
    End Function

    Private Class PortalDiagState
        Public MustAdd As Boolean
        Public NextIndex As Integer
        Public Codes As New List(Of String)
        Public RawText As String = ""
    End Class

    Private Function FhnWriteDiagnosisAt(ac As AspenChrome, claim As ManagedCareClaim, diag As DiagnosisFHN, index As Integer) As Boolean
        Dim wantChronic = diag.DiagType IsNot Nothing AndAlso diag.DiagType.Contains("Chronic")
        Dim probe = FhnProbeWriteDiagnosis(ac, index, diag.Code, wantChronic)
        Dim icdNow = ac.getValue(iType.Name, "visit.diagnosisList[" & index.ToString() & "].icdId")
        Dim committed = ""
        If String.IsNullOrWhiteSpace(icdNow) Then
            committed = FhnCommitAutocomplete(ac, "visit.diagnosisList[" & index.ToString() & "].descr", diag.Code, 1000)
            icdNow = ac.getValue(iType.Name, "visit.diagnosisList[" & index.ToString() & "].icdId")
        End If
        Dim descrNow = ac.getValue(iType.Name, "visit.diagnosisList[" & index.ToString() & "].descr")
        SubDebug(claim.StoreID, claim.Scheme, "write " & diag.Code & " index=" & index.ToString() & " chronic=" & wantChronic.ToString() & " probe=" & probe & If(committed = "", "", " fallback=" & committed) & " icdId=" & icdNow & " descr=" & descrNow)
        NoteFhn(ac, claim, "return-diag", "index=" & index.ToString() & " probe=" & probe & If(committed = "", "", " fallback=" & committed) & " icdId=" & icdNow, diag.Code)
        Return Not String.IsNullOrWhiteSpace(icdNow)
    End Function

    Private Function FhnSaveThenSubmit(ac As AspenChrome, storeId As Integer, visitId As String) As Boolean
        ac.scrollToBottomLeft()
        SubDebug(storeId, "03A", "visit " & visitId & " save")
        Dim saved = ac.click(iType.ID, "saveVisitButton")
        SubDebug(storeId, "03A", "visit " & visitId & " save click=" & saved.ToString() & " " & ChkPage(ac))
        Dim ready = False
        For n = 1 To 40
            Dim seen = FhnJs(ac, "return (function(){return document.getElementById('visitActionSubmit')?'yes':'';})();")
            If seen = "yes" Then
                ready = True
                Exit For
            End If
            If Not ac.IsOpen() Then Return False
            AspenChrome.Sleep(5)
        Next
        SubDebug(storeId, "03A", "visit " & visitId & " after save ready=" & ready.ToString() & " " & ChkPage(ac))
        If Not ready Then Return False
        ac.scrollToBottomLeft()
        SubDebug(storeId, "03A", "visit " & visitId & " submit")
        Dim submitted = ac.click(iType.ID, "visitActionSubmit")
        SubDebug(storeId, "03A", "visit " & visitId & " submit click=" & submitted.ToString() & " " & ChkPage(ac))
        Dim message = ""
        Dim lastMessage = ""
        For i = 0 To 30
            message = ac.getText(iType.XPath, "//*[@id='main']/table/tbody/tr/td/div[1]/ul/li/span")
            If message IsNot Nothing AndAlso message <> lastMessage AndAlso message <> "" Then
                SubDebug(storeId, "03A", "visit " & visitId & " submit poll " & i.ToString() & " " & ChkPreview(message))
                lastMessage = message
            End If
            If message IsNot Nothing AndAlso message.Contains("submitted successfully") Then
                SubDebug(storeId, "03A", "visit " & visitId & " submitted")
                Return True
            End If
            Sleep(5)
        Next
        SubDebug(storeId, "03A", "visit " & visitId & " submit failed " & ChkPreview(message))
        Return False
    End Function

    Private Function BuildFhnDiagList(claim As ManagedCareClaim, ByRef why As String) As List(Of DiagnosisFHN)
        why = ""
        If claim.Visit Is Nothing OrElse claim.Visit.VisitDiagnoses Is Nothing Then
            why = "no visit diagnoses"
            Return Nothing
        End If
        For Each d In claim.Visit.VisitDiagnoses
            If d.DiagnosisFHN Is Nothing Then
                why = "missing map " & d.DiagCode
                Return Nothing
            End If
        Next
        If claim.InvoiceItemEntries Is Nothing Then
            why = "no invoice lines"
            Return Nothing
        End If
        Dim claimableEntries = claim.InvoiceItemEntries.
            Where(Function(x) x.Item IsNot Nothing AndAlso Not unclaimableItemIDs.Contains(x.ItemID) AndAlso x.Item.IsManagedCare).ToList()
        Dim drugs = claimableEntries.Where(Function(x) x.ItemType = ItemType.Medication AndAlso x.Quantity > 0 AndAlso x.DrugFHN IsNot Nothing).ToList()
        Dim drugCodes = drugs.Where(Function(x) x.DrugFHN.Custom1 <> "").Select(Function(x) x.DrugFHN.Custom1).ToList()
        Dim visitCodes = claim.Visit.VisitDiagnoses.Select(Function(x) x.DiagnosisFHN.Code).ToList()
        Dim diagList As New List(Of DiagnosisFHN)
        Dim dropped As New List(Of String)
        For Each code In drugCodes.Concat(visitCodes).Distinct()
            Dim fd = GetFhnDiag(code)
            If fd Is Nothing Then
                dropped.Add(code)
            Else
                diagList.Add(fd)
            End If
        Next
        Debug.WriteLine("SubRet store=" & claim.StoreID.ToString() & " 03A claim=" & claim.ID.ToString() &
                         " lines=" & claimableEntries.Count.ToString() &
                         " drugs=" & drugs.Count.ToString() &
                         " drugCodes=" & If(drugCodes.Count = 0, "none", String.Join(",", drugCodes)) &
                         " visitCodes=" & If(visitCodes.Count = 0, "none", String.Join(",", visitCodes)) &
                         " dropped=" & If(dropped.Count = 0, "none", String.Join(",", dropped)) &
                         " list=" & If(diagList.Count = 0, "none", String.Join(",", diagList.Select(Function(d) d.Code))))
        Return diagList
    End Function

    Private Function FindReturnedClaimId(storeId As Integer, visitId As String, year As Integer, month As Integer) As Integer
        If year < 2000 OrElse month < 1 OrElse month > 12 Then
            Debug.WriteLine("SubRet store=" & storeId.ToString() & " 03A visit " & visitId & " bad month " & year.ToString() & "-" & month.ToString())
            Return 0
        End If
        Dim toDate = New DateTime(year, month, 1).AddMonths(1)
        Dim fromDate = toDate.AddMonths(-6)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using look As New SqlCommand("SELECT TOP 1 ID FROM med.ManagedCareClaim WHERE StoreID=@s AND Scheme=@scheme AND TPAID=@v AND VisitDate>=@fromDate AND VisitDate<@toDate ORDER BY ID DESC", cn)
                look.Parameters.Add("@s", SqlDbType.Int).Value = storeId
                look.Parameters.Add("@scheme", SqlDbType.NVarChar, 10).Value = "03A"
                look.Parameters.Add("@v", SqlDbType.NVarChar, 255).Value = visitId
                look.Parameters.Add("@fromDate", SqlDbType.DateTime).Value = fromDate
                look.Parameters.Add("@toDate", SqlDbType.DateTime).Value = toDate
                Dim found = look.ExecuteScalar()
                Dim claimId = 0
                If found IsNot Nothing AndAlso Not IsDBNull(found) Then claimId = Convert.ToInt32(found)
                Debug.WriteLine("SubRet store=" & storeId.ToString() & " 03A visit " & visitId & " lookup " & fromDate.ToString("yyyy-MM-dd") & ".." & toDate.ToString("yyyy-MM-dd") & " claim=" & claimId.ToString())
                Return claimId
            End Using
        End Using
    End Function

    Private Sub SaveReturnedRemark(claimId As Integer, codes As IList(Of String))
        Dim text = "Returned : Added Diagnoses " & String.Join(", ", codes)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("UPDATE med.ManagedCareClaim SET Remarks=@r WHERE ID=@id", cn)
                cm.Parameters.Add("@r", SqlDbType.NVarChar, -1).Value = text
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                Dim rows = cm.ExecuteNonQuery()
                Debug.WriteLine("SubRet claim=" & claimId.ToString() & " remark rows=" & rows.ToString() & " " & text)
            End Using
        End Using
    End Sub

    Private Const ChkProMarker As String = "CHKPRO_OLD_TPAID_"

    Public Function SubmitChkPro(ac As AspenChrome, storeId As Integer, scheme As String, progress As Action(Of Integer, Integer), keepGoing As Func(Of Integer, Integer, Boolean)) As Boolean
        ChkProDebug(storeId, scheme, "start")
        If Not KeepScanning(keepGoing, 0, 0) Then
            ChkProDebug(storeId, scheme, "stopped before claims")
            Return False
        End If
        If ac Is Nothing OrElse Not ac.IsOpen() Then
            ChkProDebug(storeId, scheme, "window closed before claims")
            Return False
        End If
        ChkProDebug(storeId, scheme, "wait login 1s " & ChkPage(ac))
        AspenChrome.Sleep(10)
        Dim claims = LoadChkProClaims(storeId, scheme)
        ChkProDebug(storeId, scheme, "claims=" & claims.Count.ToString())
        If progress IsNot Nothing Then progress(0, claims.Count)
        If claims.Count = 0 Then Return True
        For i = 0 To claims.Count - 1
            If Not KeepScanning(keepGoing, i, claims.Count) Then
                ChkProDebug(storeId, scheme, "paused or stopped at " & (i + 1).ToString() & "/" & claims.Count.ToString())
                Return False
            End If
            If Not ac.IsOpen() Then
                ChkProDebug(storeId, scheme, "window closed at " & (i + 1).ToString() & "/" & claims.Count.ToString())
                Return False
            End If
            Dim claim = claims(i)
            Dim proceed = True
            Try
                proceed = ResubmitChkPro(ac, storeId, scheme, claim)
            Catch ex As Exception
                ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " " & ex.GetType().Name & " " & ex.Message)
                ReleaseChkPro(claim.Id)
                proceed = ac IsNot Nothing AndAlso ac.IsOpen()
            End Try
            If Not proceed Then Return False
            If progress IsNot Nothing Then progress(i + 1, claims.Count)
        Next
        ChkProDebug(storeId, scheme, "clinic done")
        Return True
    End Function

    Private Function ResubmitChkPro(ac As AspenChrome, storeId As Integer, scheme As String, claim As ChkProClaim) As Boolean
        Dim current = If(claim.TpaId, "").Trim()
        Dim known = ChkProOldId(claim.Note)
        If known = "" Then known = ChkProOldId(claim.Remarks)
        If known <> "" AndAlso current <> "" AndAlso Not String.Equals(current, known, StringComparison.Ordinal) Then
            ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " already " & known & " -> " & current)
            AppendChkProRemark(claim.Id, known)
            FinishChkPro(claim.Id)
            Return True
        End If
        Dim oldId = If(known <> "", known, current)
        If oldId = "" Then
            ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " no visit")
            Return True
        End If
        Dim token = ChkProMarker & oldId
        If Not TakeChkPro(claim.Id, token) Then
            ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " not waiting")
            Return True
        End If
        ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " old=" & oldId)
        Dim shell As New ManagedCareClaim()
        shell.ID = claim.Id
        Dim full = shell.FullLoad()
        If full Is Nothing Then
            ReleaseChkPro(claim.Id)
            ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " did not load")
            Return True
        End If
        full.ForceNewVisit = True
        Dim result = full.Process(ac)
        If ac Is Nothing OrElse Not ac.IsOpen() Then
            ReleaseChkPro(claim.Id)
            ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " window closed during submit")
            Return False
        End If
        Dim savedTpa = ReadChkProTpa(claim.Id)
        ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " result=" & result.ToString() & " tpaid=" & savedTpa)
        If result = ClaimResult.Success AndAlso savedTpa <> "" AndAlso Not String.Equals(savedTpa, oldId, StringComparison.Ordinal) Then
            AppendChkProRemark(claim.Id, oldId)
            FinishChkPro(claim.Id)
            ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " done " & oldId & " -> " & savedTpa)
            Return True
        End If
        If savedTpa = "" Then RestoreChkProTpa(claim.Id, oldId)
        ReleaseChkPro(claim.Id)
        ChkProDebug(storeId, scheme, "claim " & claim.Id.ToString() & " left waiting")
        Return True
    End Function

    Private Function LoadChkProClaims(storeId As Integer, scheme As String) As List(Of ChkProClaim)
        Dim claims As New List(Of ChkProClaim)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                SELECT c.ID, ISNULL(c.TPAID, ''), ISNULL(c.Remarks, ''),
                       ISNULL((
                         SELECT TOP 1 t.Note FROM mnc.ClaimTrouble t
                         WHERE t.ClaimId = c.ID AND t.TroubleCode = 'CHKPRO'
                           AND t.Note IS NOT NULL AND t.Note <> ''
                         ORDER BY t.Id), '')
                FROM med.ManagedCareClaim c
                WHERE c.Inactive = 0 AND c.StoreID = @store AND c.Scheme = @scheme
                  AND c.TPAID IS NOT NULL AND LTRIM(RTRIM(c.TPAID)) <> ''
                  AND EXISTS (
                    SELECT 1 FROM mnc.ClaimTrouble t
                    WHERE t.ClaimId = c.ID AND t.TroubleCode = 'CHKPRO' AND t.Status = 'Waiting')
                ORDER BY c.VisitDate, c.ID", cn)
                cm.Parameters.Add("@store", SqlDbType.Int).Value = storeId
                cm.Parameters.Add("@scheme", SqlDbType.NVarChar, 20).Value = scheme
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        claims.Add(New ChkProClaim With {
                            .Id = rd.GetInt32(0),
                            .TpaId = rd.GetString(1).Trim(),
                            .Remarks = rd.GetString(2),
                            .Note = rd.GetString(3)
                        })
                    End While
                End Using
            End Using
        End Using
        Return claims
    End Function

    Private Function TakeChkPro(claimId As Integer, note As String) As Boolean
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                UPDATE mnc.ClaimTrouble
                SET Status = 'Taken', TakenAt = SYSDATETIME(), Note = @note
                WHERE ClaimId = @id AND TroubleCode = 'CHKPRO' AND Status = 'Waiting'", cn)
                cm.Parameters.Add("@note", SqlDbType.NVarChar, 500).Value = note
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                Return cm.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function

    Private Sub FinishChkPro(claimId As Integer)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                UPDATE mnc.ClaimTrouble
                SET Status = 'Done', DoneAt = SYSDATETIME()
                WHERE ClaimId = @id AND TroubleCode = 'CHKPRO' AND Status IN ('Taken', 'Waiting')", cn)
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                Dim rows = cm.ExecuteNonQuery()
                Debug.WriteLine("ChkPro claim=" & claimId.ToString() & " done rows=" & rows.ToString())
            End Using
        End Using
    End Sub

    Private Sub ReleaseChkPro(claimId As Integer)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                UPDATE mnc.ClaimTrouble
                SET Status = 'Waiting', TakenAt = NULL
                WHERE ClaimId = @id AND TroubleCode = 'CHKPRO' AND Status = 'Taken'", cn)
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Sub AppendChkProRemark(claimId As Integer, oldTpaId As String)
        Dim token = ChkProMarker & oldTpaId
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                UPDATE med.ManagedCareClaim
                SET Remarks = CASE
                    WHEN CHARINDEX(@token, ISNULL(Remarks, '')) > 0 THEN Remarks
                    WHEN Remarks IS NULL OR LTRIM(RTRIM(Remarks)) = '' THEN @token
                    ELSE RTRIM(Remarks) + ' ' + @token
                END
                WHERE ID = @id", cn)
                cm.Parameters.Add("@token", SqlDbType.NVarChar, 80).Value = token
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Function ReadChkProTpa(claimId As Integer) As String
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("SELECT ISNULL(TPAID, '') FROM med.ManagedCareClaim WHERE ID = @id", cn)
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                Dim found = cm.ExecuteScalar()
                If found Is Nothing OrElse IsDBNull(found) Then Return ""
                Return found.ToString().Trim()
            End Using
        End Using
    End Function

    Private Sub RestoreChkProTpa(claimId As Integer, oldTpaId As String)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                UPDATE med.ManagedCareClaim
                SET TPAID = @old
                WHERE ID = @id AND (TPAID IS NULL OR LTRIM(RTRIM(TPAID)) = '')", cn)
                cm.Parameters.Add("@old", SqlDbType.NVarChar, 255).Value = oldTpaId
                cm.Parameters.Add("@id", SqlDbType.Int).Value = claimId
                Dim rows = cm.ExecuteNonQuery()
                If rows > 0 Then Debug.WriteLine("ChkPro claim=" & claimId.ToString() & " restored " & oldTpaId)
            End Using
        End Using
    End Sub

    Private Function ChkProOldId(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim at = text.LastIndexOf(ChkProMarker, StringComparison.OrdinalIgnoreCase)
        If at < 0 Then Return ""
        Dim i = at + ChkProMarker.Length
        Dim n = i
        While n < text.Length AndAlso Char.IsDigit(text(n))
            n += 1
        End While
        If n = i Then Return ""
        Return text.Substring(i, n - i)
    End Function

    Private Sub ChkProDebug(storeId As Integer, scheme As String, message As String)
        Debug.WriteLine("ChkPro store=" & storeId.ToString() & " " & If(scheme, "") & " " & message)
    End Sub

    Private Class ChkProClaim
        Public Id As Integer
        Public TpaId As String
        Public Remarks As String
        Public Note As String
    End Class

    Private Sub SubDebug(storeId As Integer, scheme As String, message As String)
        Debug.WriteLine("SubRet store=" & storeId.ToString() & " " & If(scheme, "") & " " & message)
    End Sub

    Private Sub ChkDebug(storeId As Integer, scheme As String, message As String)
        Debug.WriteLine("ChkRet store=" & storeId.ToString() & " " & If(scheme, "") & " " & message)
    End Sub

    Private Function ChkPage(ac As AspenChrome) As String
        If ac Is Nothing Then Return "no driver"
        Try
            Dim raw = ac.jsExecute("return location.href + ' | ' + document.title;")
            If raw Is Nothing Then Return "no page"
            Return raw.ToString()
        Catch ex As Exception
            Return "page unread " & ex.Message
        End Try
    End Function

    Private Function ChkPreview(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim flat = text.Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        If flat.Length > 180 Then Return flat.Substring(0, 180)
        Return flat
    End Function

    Private Function KeepScanning(keepGoing As Func(Of Integer, Integer, Boolean), done As Integer, total As Integer) As Boolean
        If keepGoing Is Nothing Then Return True
        Try
            Return keepGoing(done, total)
        Catch
            Return False
        End Try
    End Function

    ' gridAction is gone after the first retrieve, so each visit is its own post.
    Private Sub FhnOpenReturnedVisit(ac As AspenChrome, visitId As String)
        Try
            CType(ac.chrome, OpenQA.Selenium.IJavaScriptExecutor).ExecuteScript(
                "var f=document.createElement('form');" &
                "f.method='POST';" &
                "f.action='/visit_retrieve';" &
                "var i=document.createElement('input');" &
                "i.type='hidden';" &
                "i.name='visit.visitId';" &
                "i.value=arguments[0];" &
                "f.appendChild(i);" &
                "(document.body||document.documentElement).appendChild(f);" &
                "f.submit();",
                visitId)
        Catch ex As Exception
            Debug.WriteLine("Returned open visit " & visitId & " " & ex.GetType().Name & " " & ex.Message)
        End Try
    End Sub

    Private Function FhnWaitReturnReason(ac As AspenChrome) As String
        Dim reason = ""
        For n = 1 To 60
            reason = FhnReadReturnReason(ac)
            If reason <> "" AndAlso Not reason.StartsWith("ERR ") Then Return reason
            If Not ac.IsOpen() Then Return ""
            AspenChrome.Sleep(5)
        Next
        If reason.StartsWith("ERR ") Then Return ""
        Return reason
    End Function

    Private Function FhnReadReturnReason(ac As AspenChrome) As String
        Return FhnJs(ac,
            "return (function(){" &
            "var rows=document.getElementsByTagName('tr');" &
            "for(var i=0;i<rows.length;i++){" &
            "var label=rows[i].querySelector('td.tdLabel');" &
            "if(!label) continue;" &
            "var text=(label.textContent||'').replace(/\s+/g,' ').trim();" &
            "if(text!=='Reason for Returning') continue;" &
            "var spans=rows[i].querySelectorAll('span.alertMessage');" &
            "var parts=[];" &
            "for(var s=0;s<spans.length;s++){" &
            "var t=(spans[s].textContent||'').replace(/\s+/g,' ').trim();" &
            "if(t) parts.push(t);" &
            "}" &
            "return parts.length?parts.join(' | '):'empty';" &
            "}" &
            "return '';" &
            "})();")
    End Function

    Private Sub ReportReturn(progress As Action(Of Integer, Integer), done As Integer, total As Integer)
        If progress Is Nothing Then Return
        Try
            progress(done, total)
        Catch
        End Try
    End Sub

    Private Shared Function JStr(o As JObject, ParamArray names As String()) As String
        If o Is Nothing Then Return ""
        For Each name In names
            Dim token = o(name)
            If token Is Nothing OrElse token.Type = JTokenType.Null Then Continue For
            Dim value = token.ToString().Trim()
            If value <> "" Then Return value
        Next
        Return ""
    End Function

    Private Sub InsertReturnCall(storeId As Integer, scheme As String, visitId As String,
                                 phase As String, status As String,
                                 patient As String, company As String, visitDate As String, natlId As String,
                                 reasonBody As String, note As String,
                                 seq As Integer, hitCount As Integer, url As String)
        If fhnLogBroken Then Return
        Try
            Using cn As New SqlConnection(connPROD)
                cn.Open()
                Dim claimId As Object = DBNull.Value
                If visitId <> "" Then
                    Try
                        Using look As New SqlCommand("SELECT TOP 1 ID FROM med.ManagedCareClaim WHERE StoreID=@s AND TPAID=@v ORDER BY ID DESC", cn)
                            look.Parameters.Add("@s", SqlDbType.Int).Value = storeId
                            look.Parameters.Add("@v", SqlDbType.VarChar, 50).Value = visitId
                            Dim found = look.ExecuteScalar()
                            If found IsNot Nothing AndAlso Not IsDBNull(found) Then claimId = found
                        End Using
                    Catch
                    End Try
                End If
                Using cm As New SqlCommand("
                    INSERT INTO mnc.FHNPageCall
                        (StoreId, Scheme, ClaimId, VisitId, Seq, Kind, Phase, Url, NameQuery, DrugId, Qty,
                         EffectDate, PartnerId, CompanyId, Currency, Rate, ActiveElement, InFlight, Keyups,
                         DurationMs, Status, HitCount, ContractPrice, Price, DrugName, Unit, ResponseBytes, Keys, Note, Body)
                    VALUES
                        (@StoreId, @Scheme, @ClaimId, @VisitId, @Seq, @Kind, @Phase, @Url, @NameQuery, @DrugId, @Qty,
                         @EffectDate, @PartnerId, @CompanyId, @Currency, @Rate, @ActiveElement, @InFlight, @Keyups,
                         @DurationMs, @Status, @HitCount, @ContractPrice, @Price, @DrugName, @Unit, @ResponseBytes, @Keys, @Note, @Body)", cn)
                    cm.Parameters.Add("@StoreId", SqlDbType.Int).Value = storeId
                    cm.Parameters.AddWithValue("@Scheme", DbStr(scheme, 10))
                    cm.Parameters.AddWithValue("@ClaimId", claimId)
                    cm.Parameters.AddWithValue("@VisitId", DbStr(visitId, 32))
                    cm.Parameters.AddWithValue("@Seq", DbInt(If(seq < 0, "", seq.ToString())))
                    cm.Parameters.AddWithValue("@Kind", "filler")
                    cm.Parameters.AddWithValue("@Phase", DbStr(phase, 40))
                    cm.Parameters.AddWithValue("@Url", DbStr(url, 1200))
                    cm.Parameters.AddWithValue("@NameQuery", DbStr(company, 400))
                    cm.Parameters.AddWithValue("@DrugId", DBNull.Value)
                    cm.Parameters.AddWithValue("@Qty", DBNull.Value)
                    cm.Parameters.AddWithValue("@EffectDate", DbStr(visitDate, 40))
                    cm.Parameters.AddWithValue("@PartnerId", DBNull.Value)
                    cm.Parameters.AddWithValue("@CompanyId", DBNull.Value)
                    cm.Parameters.AddWithValue("@Currency", DBNull.Value)
                    cm.Parameters.AddWithValue("@Rate", DBNull.Value)
                    cm.Parameters.AddWithValue("@ActiveElement", DBNull.Value)
                    cm.Parameters.AddWithValue("@InFlight", DBNull.Value)
                    cm.Parameters.AddWithValue("@Keyups", DBNull.Value)
                    cm.Parameters.AddWithValue("@DurationMs", DBNull.Value)
                    cm.Parameters.AddWithValue("@Status", DbStr(status, 40))
                    cm.Parameters.AddWithValue("@HitCount", DbInt(If(hitCount < 0, "", hitCount.ToString())))
                    cm.Parameters.AddWithValue("@ContractPrice", DBNull.Value)
                    cm.Parameters.AddWithValue("@Price", DBNull.Value)
                    cm.Parameters.AddWithValue("@DrugName", DbStr(patient, 400))
                    cm.Parameters.AddWithValue("@Unit", DbStr(natlId, 80))
                    cm.Parameters.AddWithValue("@ResponseBytes", DBNull.Value)
                    cm.Parameters.AddWithValue("@Keys", DBNull.Value)
                    cm.Parameters.AddWithValue("@Note", DbStr(note, 500))
                    cm.Parameters.AddWithValue("@Body", DbStr(reasonBody, 4000))
                    cm.ExecuteNonQuery()
                End Using
            End Using
        Catch ex As Exception
            fhnLogBroken = True
            Logger.Log(If(String.IsNullOrWhiteSpace(scheme), "03", scheme), storeId, "FHNPageCall insert failed. " & ex.Message)
        End Try
    End Sub

    Private Function FuzzyMatch(portalName As String, claimName As String) As Boolean
        If String.IsNullOrWhiteSpace(portalName) OrElse String.IsNullOrWhiteSpace(claimName) Then Return False
        Dim p = portalName.ToUpper().Trim()
        Dim c = claimName.ToUpper().Trim()
        Return p.Contains(c) OrElse c.Contains(p) OrElse p.Split(" "c).Intersect(c.Split(" "c)).Count() >= 2
    End Function

End Class