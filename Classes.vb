Imports System.Data.SqlClient
Imports System.Text
Imports ManCareGrindr.AspenChrome




Partial Public Class Claim
    Public Property dxs As List(Of ClaimDx)
    Public Property txes As List(Of ClaimTxe)

    Public Sub InitData()
        Using db As New ManagedCareEntities()
            Dim mcg As Integer = CInt(ManagedCareNumber.Left(2))
            dxs = db.Database.SqlQuery(Of ClaimDx)("[get_Diagnosis] @mcg, @sid, @aid",
                                                    New SqlParameter("@mcg", mcg),
                                                    New SqlParameter("@sid", StoreID),
                                                    New SqlParameter("@aid", AppointmentID)).ToList
            txes = db.Database.SqlQuery(Of ClaimTxe)("[get_Transaction] @mcg, @sid, @txn",
                                                     New SqlParameter("@mcg", mcg),
                                                     New SqlParameter("@sid", StoreID),
                                                     New SqlParameter("@txn", TransactionNumber)).ToList
        End Using
    End Sub
    Public Function MarkClaimDone() As Boolean
        Using db As New ManagedCareEntities()
            Dim result As Integer = db.set_ClaimDone(StoreID, ID, ClaimAmount, ManagedCareVisitID, ClaimRemarks)
            Return (result > 0)
        End Using
    End Function

    Public Function MarkClaimNotDone(err As String) As Boolean
        Dim newRemarks As New StringBuilder(err)
        newRemarks.Replace(vbCrLf, " ").Replace("<br>", "").Replace("</br>", "").Replace("Remark(s):", "")
        Do While newRemarks.Replace("  ", " ").Length < newRemarks.Length : Loop

        Using db As New ManagedCareEntities()
            Dim result As Integer = db.set_ClaimNotDone(StoreID, ID, newRemarks.ToString)
            Return (result > 0)
        End Using
    End Function
    Public Function ChangeScheme(schemeToChangeTo As String) As Boolean
        Using db As New ManagedCareEntities()
            Dim result As Integer = db.set_ClaimNotDone(StoreID, ID, schemeToChangeTo.ToString)
            Return (result > 0)
        End Using
    End Function

    Public Function FillClaim_MHC(ByRef ACB As AspenChrome) As Integer
        Dim dateVisit As Date = dTime
        Dim daysMC As Integer = 0
        Dim dateMCStart As Date
        Dim standardClaim As Decimal

        If ACB.getValue(iType.Name, "totalClaim") Is Nothing Then
            Return 0
        Else
            standardClaim = CDec(ACB.getValue(iType.Name, "totalClaim"))
        End If

        'Dim standardClaim As Decimal = CDec(ACB.getValue(iType.Name, "mhcTotalClaim"))
        'Dim isAIA As Boolean = (ACB.getText(iType.XPath, "//*[@id='visit_form']/table/tbody/tr[2]/td/table/tbody/tr[4]/td[2]").RemoveWhiteSpace.Substring(0, 3) = "AIA")

        If MCDate.Trim <> "" Then
            Dim strMC As String() = MCDate.Replace("(", "").Replace(")", "").Split(vbLf)
            daysMC = CInt(strMC(0))
            dateMCStart = CDate($"{strMC(1)} {DatePart(DateInterval.Year, dateVisit)}")

            Dim relStart As Integer = (dateMCStart.Date - dateVisit.Date).Days
            If relStart > 1 Then dateMCStart = DateAdd(DateInterval.Day, 1, dateVisit.Date)
            If relStart < 0 Then dateMCStart = dateVisit.Date
        End If

        Dim diagID As String = Nothing
        Dim diagDesc As String = Nothing

        For Each diag In dxs
            If Not IsDBNull(diag.Code) Then
                diagID = diag.Code
                diagDesc = diag.Description
            End If
        Next

        If diagID Is Nothing Then diagID = "M791"
        If diagDesc Is Nothing Then diagDesc = "Myalgia"

        ACB.setValue(iType.Name, "capturedNric", NRIC)
        ACB.setValue(iType.Name, "visitDateAsString", dateVisit.ToString("dd'/'MM'/'yyyy"))
        ACB.AcceptAlert()

        Dim hasNonStandard As Boolean = ACB.selectDropOption(iType.Name, "subType", 2)

        ACB.setValueJSE(iType.Name, "mcDay", daysMC)
        If daysMC > 0 Then
            ACB.selectDropOption(iType.Name, "mcReasonIdTemp", "5_Fatique/Weakness/Malaise")
            ACB.setValue(iType.Name, "mcStartDateAsString", dateMCStart.ToString("dd'/'MM'/'yyyy"))
        End If

        ACB.click(iType.Name, "diagnosisPriIdTemp")
        ACB.setValue(iType.Name, "diagnosisPriIdTemp", diagID)
        ACB.setValueJSE(iType.Name, "diagnosisPriId", diagID)

        Dim ri As Integer = 2
        Dim missingStuff As String = ""

        Dim flexPrice As Boolean = Not ACB.findElement(iType.Name, "drug_unitPrice").GetAttribute("class").Contains("display")
        Dim ourPrice As Decimal
        Dim itemPrice As Decimal
        Dim qty As Integer


        If hasNonStandard Then
            Dim isFirstProcedure As Boolean = True
            For Each txe In txes
                If txe.mcName Is Nothing OrElse txe.mcName = "" Then missingStuff &= $"MISSING : {txe.ItemCode} - {txe.ItemName}{vbCrLf}" : Continue For
                If txe.ItemType = 0 AndAlso txe.ItemName.Substring(0, 3) = "Inj" Then
                    MHCAddSpecialProcedure(ACB, "INJECT", ri)
                    Continue For
                End If
                If txe.ItemType <> 9 Then Continue For
                If Not isFirstProcedure Then ACB.click(iType.XPath, "//*[@id='procedureSeparator']/td/input[1]")
                ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[1]", txe.mcName)
                ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[2]", txe.mcCode)
                ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[7]", txe.mcCustom1)
                ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[8]", txe.mcMaxPrice)
                ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[3]/input[5]", txe.mcUnitPrice)
                ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[3]/input[1]", txe.mcUnitPrice.ToString)
                ' need to click / cancel a new procedure to trigger update of claimamount
                MHCPostProcedureAdjustment(ACB, ri)
                isFirstProcedure = False
                ri += 1
            Next

            If IsPubHol(dateVisit) Or IsLateHours(dateVisit) Then
                If Not isFirstProcedure Then ACB.click(iType.XPath, "//*[@id='procedureSeparator']/td/input[1]")
                If IsPubHol(dateVisit) Then MHCAddSpecialProcedure(ACB, "PUBHOL", ri) Else MHCAddSpecialProcedure(ACB, "LATEHR", ri)
            End If

            ri = 2

            Dim isFirstMed As Boolean = True

            For Each txe In txes
                If txe.mcName Is Nothing OrElse txe.mcName = "" Then missingStuff &= $"MISSING : {txe.ItemCode} - {txe.ItemName}{vbCrLf}" : Continue For
                If txe.ItemType <> 0 Then Continue For
                If txe.Quantity Is Nothing OrElse txe.Quantity = 0 Then Continue For

                Dim convQty As Integer = txe.Quantity * txe.Conversion
                Dim convPrice As Decimal = txe.Price / txe.Conversion

                If Not isFirstMed Then ACB.click(iType.XPath, "//*[@id='drugSeparator']/td/input[1]")

                If flexPrice Then
                    ourPrice = RoundUpCent(convPrice * 1.15)
                    itemPrice = MaxOf(ourPrice, txe.mcUnitPrice)
                Else
                    itemPrice = txe.mcUnitPrice
                End If

                qty = MinOf(txe.mcMaxQty, convQty)

                Dim xpRow As String = $"//*[@id='drugTable']/tbody/tr[{ri}]"
                Dim checkstr As String = $"{-1},{txe.mcMinPrice}"
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_drugCode", txe.mcCode)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_drugName", txe.mcName)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_unit", txe.mcUOM)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_maxUnitPrice", txe.mcMaxPrice)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_maxQty", txe.mcMaxQty)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_checkStr", checkstr)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_eligibleForAdjusted", txe.mcCustom1)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_eligibleForAdjusted2", txe.mcCustom2)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_defaultUnitPrice", "0.0")
                If isFirstMed Then ACB.jsExecute($"updateDrugMultiplier(0)")

                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_unitPrice", itemPrice)
                ACB.setValueJSE(iType.XPath, xpRow, iType.Name, "drug_quantity", qty.ToString)
                ACB.jsExecute($"doDrugQuantityChange({ri - 1})")
                isFirstMed = False
                ri += 1
            Next
        End If

        ClaimAmount = CDec(ACB.getValue(iType.Name, "totalClaim"))
        If ClaimAmount < (standardClaim + 3) Then
            ACB.selectDropOption(iType.Name, "subType", 1)
            ACB.click(iType.Name, "acknowledge")
        End If

        'claimamount = CDec(ACB.getValue(iType.Name, "mhcTotalClaim"))
        ClaimAmount = CDec(ACB.getValue(iType.Name, "totalClaim"))

        ' SOMPO Insurance extra questions
        ACB.selectDropOption(iType.Name, "paLastTreatment", "Y")
        ACB.selectDropOption(iType.Name, "paCondImproved", "Y")

        ' SaveButton
        ACB.click(iType.Name, "SubmitDraftAction")
        ACB.AcceptAlert()

        ' Some policies have an extra popup with checkbox and Save
        ACB.click(iType.XPath, "//*[@id='comfirmSave']", True)

        ACB.click(iType.XPath, "/html/body/div[2]/div[3]/div/button[1]", True)

        Dim err As String = ACB.getText(iType.XPath, "//*[@id='content']/p")

        If ACB.chrome.PageSource.Contains("System has encountered an unexpected error!") Then err = "System has encountered an unexpected error!"

        If err = "" Then err = ACB.getText(iType.XPath, "/html/body/table/tbody/tr[2]/td[2]/p")
        If err.Contains("Total Mc day") Then
            ACB.setValue(iType.Name, "mcDay", 0)
            ACB.click(iType.Name, "OkAction")
            err = ACB.getText(iType.XPath, "//*[@id='content']/p")
        End If

        If err.Trim = "" Or err.Contains("employee visit added") Then
            ManagedCareVisitID = GetVisitNumber(ACB)
            ClaimRemarks &= missingStuff
            MarkClaimDone()
            Return 1
        Else
            MarkClaimNotDone(err)
            Return 0
        End If

        Return 0

    End Function

    Public Function GetVisitNumber(ByRef ACB As AspenChrome) As String
        Dim vn As String


        Dim lt As String
        Select Case ManagedCareNumber
            Case "01G" : lt = "Edit/View AIA Visits"
            Case Else : lt = "Edit/View Visits"
        End Select



        ACB.click(iType.LinkText, lt)

        MHC_setSearchDate(ACB, dTime, dTime)
        ACB.selectDropOption(iType.Name, "key", "patientNric")
        ACB.setValueQuick(iType.Name, "keyValue", NRIC)
        ACB.click(iType.Name, "SearchAction")
        Sleep(2)
        If ManagedCareNumber = "01B" Then
            vn = ACB.getText(iType.XPath, "/html/body/table/tbody/tr[2]/td/table/tbody/tr/td[2]/form/table[1]/tbody/tr[5]/td/table/tbody/tr[2]/td[2]/a").RemoveWhiteSpace
        Else
            vn = ACB.getText(iType.XPath, "//*[@id='content']/form/table[1]/tbody/tr[5]/td/table/tbody/tr[2]/td[2]/a").RemoveWhiteSpace
        End If
        If vn <> "" Then Return vn

        ACB.setValue(iType.Name, "keyValue", CustomerName)
        ACB.selectDropOption(iType.Name, "key", "patientName")
        ACB.click(iType.Name, "SearchAction")
        Sleep(2)
        vn = ACB.getText(iType.XPath, "//*[@id='content']/form/table[1]/tbody/tr[5]/td/table/tbody/tr[2]/td[2]/a").RemoveWhiteSpace
        If vn <> "" Then Return vn

        ACB.setValue(iType.Name, "keyValue", "")
        ACB.selectDropOption(iType.Name, "key", "patientName")
        ACB.click(iType.Name, "SearchAction")
        Sleep(2)

        For i As Integer = 0 To 14
            Dim v As String = ACB.getText(iType.XPath, $"//*[@id='content']/form/table[1]/tbody/tr[5]/td/table/tbody/tr[{2 + i}]/td[2]/a").RemoveWhiteSpace
            Dim n As String = ACB.getText(iType.XPath, $"//*[@id='content']/form/table[1]/tbody/tr[5]/td/table/tbody/tr[{2 + i}]/td[4]/a").RemoveWhiteSpace
            Dim a As String = ACB.getText(iType.XPath, $"//*[@id='content']/form/table[1]/tbody/tr[5]/td/table/tbody/tr[{2 + i}]/td[6]/a").RemoveWhiteSpace
            If v = "" Then Exit For
            If FuzzyMatch(Me, n, a) Then
                vn = v
                Exit For
            End If
        Next

        Return vn
    End Function

    Private Sub MHC_setSearchDate(ByRef ACB As AspenChrome, startDate As Date, endDate As Date)
        ACB.setValueQuick(iType.Name, "fromDateDay", DatePart(DateInterval.Day, startDate))
        ACB.setValueQuick(iType.Name, "fromDateMonth", DatePart(DateInterval.Month, startDate))
        ACB.setValueQuick(iType.Name, "fromDateYear", DatePart(DateInterval.Year, startDate))
        ACB.setValueQuick(iType.Name, "toDateDay", DatePart(DateInterval.Day, endDate))
        ACB.setValueQuick(iType.Name, "toDateMonth", DatePart(DateInterval.Month, endDate))
        ACB.setValueQuick(iType.Name, "toDateYear", DatePart(DateInterval.Year, endDate))
        'ACB.click(iType.Name, "SearchAction")
    End Sub

    Private Sub MHCPostProcedureAdjustment(ByRef ACB As AspenChrome, ri As Integer)
        ' need to click / cancel a new procedure to trigger update of claimamount
        ACB.click(iType.XPath, "//*[@id='procedureSeparator']/td/input[1]")
        ACB.click(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri + 1}]", iType.Name, "ClearProcedure")
        'ACB.click(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri + 1}]/td[{If(mcc.ManagedCareNumber.IsOneOf("01A", "01D", "01E", "01I", "01J"), 4, 3)}]/input{If(mcc.ManagedCareNumber.IsOneOf("01B", "01C", "01G"), "[6]", "")}")
    End Sub

    Private Sub MHCAddSpecialProcedure(ByRef ACB As AspenChrome, type As String, ri As Integer)
        Dim arr(5) As String
        Select Case type
            Case "INJECT" : arr = {"INJECTION S/C, IM OR IV (EXCLUDES DRUGS) (GP)", "SGP_INJEC_1297", "N", "10.0000", "10.0000", "10.0000"}
            Case "LATEHR" : arr = {"SURCHARGE NORMAL  (SINGAPORE GP ONLY)", "SGP_SURCH_1107", "N", "10.0000", "10.0000", "10.0000"}
            Case "PUBHOL" : arr = {"SURCHARGE FESTIVE SEASON  (SINGAPORE GP ONLY)", "SGP_SURCH_1877", "", "30.0000", "30.0000", "30.0000"}
        End Select
        ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[1]", arr(0))
        ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[2]", arr(1))
        ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[7]", arr(2))
        ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[2]/input[8]", arr(3))
        ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[3]/input[5]", arr(4))
        ACB.setValueJSE(iType.XPath, $"//*[@id='procedureTable']/tbody/tr[{ri}]/td[3]/input[1]", arr(5))
        MHCPostProcedureAdjustment(ACB, ri)
    End Sub



    Public Function FHN_SelectPatient(ByRef ACB As AspenChrome) As Boolean

        ACB.Nav("https://doctor.fhn3.com/patient_list")

        Dim patientIDs As String() = {NRIC, MemberID}
        Dim errMsg As String = ""

        For Each pID In patientIDs
            If pID = "" Then Continue For
            ACB.setValue(iType.Name, "patient.idn", pID)
            ACB.click(iType.XPath, "//*[@id='ui-datepicker-div']/div[3]/button[2]")
            ACB.setValueJSE(iType.Name, "patient.visitDateTimeStr", dTime.ToString("dd MMM yyyy HH:mm"))
            ACB.click(iType.ID, "patientSearch_0")

            If ACB.elementExists(iType.ID, "patientRetrieve_0") Then
                Dim coylist As New List(Of String)
                Dim regDone As Boolean = False
                For i As Integer = 0 To 9
                    Dim coy As String = ACB.getText(iType.XPath, $"//*[@id='patientRetrieve']/table/tbody/tr[2]/td/table/tbody/tr[{i + 2}]/td[4]")
                    If coy.Trim.ToUpper = CompanyName.Trim.ToUpper Then
                        ACB.click(iType.XPath, $"//*[@id='patientRetrieve']/table/tbody/tr[2]/td/table/tbody/tr[{i + 2}]/td[8]/div/input")
                        regDone = True
                        Exit For
                    End If
                    coylist.Add(coy)
                Next
                If Not regDone Then
                    For Each coy In coylist
                        If FuzzyMatch(coy, CompanyName) Then
                            ACB.click(iType.ID, $"patientRetrieve_{Array.IndexOf(coylist.ToArray, coy)}")
                            Exit For
                        End If
                    Next
                End If
            End If

            If ACB.click(iType.ID, "visitRegister2_0", True) Then
                'ACB.click(iType.XPath, "/html/body/div[8]/div[3]/div/button[1]")
                Dim dupe As String = ACB.getText(iType.ID, "duplicatePatientCheckDialog")
                If dupe.Contains("duplicate") Then
                    Dim dupeVisitNumber As String = dupe.RegexFirstCapGrp("\[(.*?)\]").Split(",")(0)
                    Dim retrieveURL As String = $"https://doctor.fhn3.com/visit_retrieve?visit.visitId={dupeVisitNumber}"
                    ACB.Nav(retrieveURL)
                End If

                Dim title As String = ACB.getText(iType.ID, "pageTitle")
                If title.Contains("Edit Visit") Then
                    Return True
                ElseIf title.Contains("View Visit") Then
                    ManagedCareVisitID = ACB.getText(iType.ID, "pageTitle").RegexFirstCapGrp("View Visit: (.*)").RemoveWhiteSpace
                    ClaimAmount = getFHNClaimAmount(ACB)
                    MarkClaimDone()
                    Return False
                Else
                    Return False
                End If

            Else
                errMsg &= ACB.getTextParseTags(iType.ClassName, "errorMessage")
                Continue For
            End If
        Next

        If errMsg = "" Then errMsg = "Unknown Error"
        MarkClaimNotDone(errMsg)
        Return False
    End Function

    Private Function getFHNClaimAmount(ByRef ACB As AspenChrome) As Decimal
        Dim tables = ACB.getElements(iType.TagName, "table")
        For Each tbl In tables
            Dim str As String = tbl.GetAttribute("innerHTML").Replace(vbCrLf, "").Replace(" ", "")
            Dim amount As String = str.RegexFirstCapGrp("ClaimAmount<\/td><tdclass=""tdValueR"">(.*?)<\/td>")
            If IsNumeric(amount) Then Return CDec(amount)
        Next
        Return 0D
    End Function


    Public Function FHN_FillClaim(ByRef ACB As AspenChrome) As Integer
        Dim haveUpload As Boolean = ACB.elementExists(iType.ID, "visitUpload_0")
        If haveUpload Then MarkClaimNotDone("Need Card Upload") : Return 0

        InitData()

        Dim isBNPP As Boolean = CompanyName.Contains("BNP")
        Dim drugs As List(Of ClaimTxe)
        Dim procs As List(Of ClaimTxe)


        ' MISSINGS + CLAIMABLES
        Dim missing As String = "Not Claimable - "
        If isBNPP Then
            missing &= getStrMissing(txes.Where(Function(x) x.ItemType = 0 And x.Quantity > 0 And (x.mcID = 0 And Not x.mcName.Contains("BNPP"))).ToList)
            drugs = txes.Where(Function(x) x.ItemType = 0 And x.Quantity > 0 And (x.mcID <> 0 Or x.mcName.Contains("BNPP"))).ToList
        Else
            missing &= getStrMissing(txes.Where(Function(x) x.ItemType = 0 And x.Quantity > 0 And x.mcID = 0).ToList)
            drugs = txes.Where(Function(x) x.ItemType = 0 And x.Quantity > 0 And x.mcID <> 0).ToList
        End If
        missing &= getStrMissing(txes.Where(Function(x) {5, 9}.Contains(x.ItemType) And x.Quantity > 0 And x.mcID = 0).ToList)
        procs = txes.Where(Function(x) (x.ItemType = 5 Or x.ItemType = 9) And x.Quantity > 0 And x.mcID <> 0).ToList

        Dim diagList As New List(Of FHN_Diagnosis)
        Dim drugDiags = drugs.Where(Function(x) x.mcCustom1 <> "").Select(Function(x) x.mcCustom1)
        Dim diagDiags = dxs.Select(Function(x) x.Code)
        For Each diag In drugDiags.Concat(diagDiags).Distinct
            Dim fd As FHN_Diagnosis = getFHNDiag(diag)
            diagList.Add(fd)
        Next

        Dim success As Boolean = False
        For retry As Integer = 1 To 3
            Dim failures As Integer = 0
            FHN_fillDiagnosis(ACB, diagList)
            If Not FHN_fillDrugs(ACB, drugs) Then failures += 1
            If Not FHN_fillProcedures(ACB, procs) Then failures += 1
            If failures > 0 Then
                ACB.Refresh()
            Else
                success = True
                Exit For
            End If
        Next

        If Not success Then Return False

        ' CHECK IF SUBTOTALS MAKE SENSE
        Dim conTotal As Decimal = ACB.getValue(iType.ID, "patientContractConsultPrice")
        Dim medTotal As Decimal = FHN_getDrugTotal(ACB, drugs.Count)
        Dim prcTotal As Decimal = FHN_getProcTotal(ACB, procs.Count)
        If conTotal + medTotal + prcTotal < 12 Then
            ACB.Refresh()
            Dim zeroConsultSelected As Boolean = False
            While Not zeroConsultSelected
                zeroConsultSelected = ACB.selectDropOption(iType.ID, "patientContractConsultPrice", "0")
            End While
            FHN_fillDiagnosis(ACB, diagList)
            ' SET CONSULTATION ONLY
            ACB.setValue(iType.Name, $"visit.inHseSvcList[0].name", "Consultation Only", True)
            ACB.setValue(iType.Name, $"visit.inHseSvcList[0].contractCost", 12)
        End If

        ' Save then Submit Button
        ACB.scrollToBottom()
        ACB.click(iType.ID, "saveVisitButton")
        ACB.scrollToBottom()
        ACB.click(iType.ID, "visitActionSubmit")

        Dim message As String = ACB.getText(iType.XPath, "//*[@id='main']/table/tbody/tr/td/div[1]/ul/li/span")
        If message.Contains("submitted successfully") Then
            ManagedCareVisitID = ACB.getText(iType.ID, "pageTitle").RegexFirstCapGrp("View Visit: (.*)").RemoveWhiteSpace
            ClaimAmount = getFHNClaimAmount(ACB)
            If missing <> "Not Claimable - " Then
                ClaimRemarks &= missing
            End If
            MarkClaimDone()
        Else
            Dim notice As String = ACB.getTextParseTags(iType.ClassName, "noticeMessage")
            If notice <> "" Then
                MarkClaimNotDone(notice)
                Return 0
            End If
        End If

        Application.DoEvents()
        Return 1
    End Function


    Private Sub FHN_fillDiagnosis(ByRef ACB As AspenChrome, diagList As List(Of FHN_Diagnosis))
        Dim hasChronic As Boolean = False
        Dim firstDiag As Boolean = True
        For i = 0 To diagList.Count - 1
            If Not firstDiag Then ACB.click(iType.XPath, $"//*[@id='addRowButton']")
            If diagList(i).DiagType.Contains("Chronic") Then hasChronic = True
            ACB.setValue(iType.Name, $"visit.diagnosisList[{i}].descr", diagList(i).Code, True)
            firstDiag = False
        Next
        If hasChronic Then ACB.selectDropOption(iType.Name, "visit.illType.value", "002")
    End Sub

    Private Function FHN_fillDrugs(ByRef ACB As AspenChrome, drugs As List(Of ClaimTxe)) As Boolean
        Dim isDrugFormulary As Boolean = ACB.getValue(iType.ID, "isDrugFormulary")
        Dim isBlue As Boolean = If(ACB.getValue(iType.Name, "visit.scheme.contractColour") = "#4096EE", True, False)
        Dim firstDrug As Boolean = True
        'Dim drugsDone As Integer = 0

        Dim drugsDone As New List(Of ClaimTxe)

        For Each drug In drugs
            If drugsDone.Any(Function(d) d.mcName = drug.mcName) Then Continue For
            Dim unitprice As Decimal = MaxOf(drug.mcUnitPrice, drug.Price / drug.Conversion) * If(isBlue, 1.15, 1.0)
            Dim totalQty As Integer = drugs.Where(Function(d) d.mcName = drug.mcName).Sum(Function(d) d.Quantity)
            Dim correctedQty As Integer = FHNQty(drug.ItemCode, totalQty, drug.Conversion)
            Dim subTotal As Decimal = Math.Floor(unitprice * correctedQty * 10) / 10

            If correctedQty = 0 Then Continue For

            If drugsDone.Count > 0 Then ACB.click(iType.XPath, $"/html/body/div[2]/table/tbody/tr/td/form[1]/table[1]/tbody/tr[24]/td/table/tbody/tr[{2 + drugsDone.Count}]/td/input")
            ACB.setValue(iType.Name, $"visit.drugList[{drugsDone.Count}].name", drug.mcName, True)
            ACB.setValue(iType.Name, $"visit.drugList[{drugsDone.Count}].qty", correctedQty)
            If Not isDrugFormulary Then ACB.setValue(iType.Name, $"visit.drugList[{drugsDone.Count}].contractCost", subTotal)

            Dim sleepcount As Integer = 0
            While ACB.getValue(iType.Name, $"visit.drugList[{drugsDone.Count}].contractCost") = "" And sleepcount <= 100
                Sleep(1)
                sleepcount += 1
            End While
            If sleepcount >= 100 Then Return False
            drugsDone.Add(drug)
        Next


        'For i = 0 To drugs.Count - 1

        '    Dim unitprice As Decimal = MaxOf(drugs(i).mcUnitPrice, drugs(i).Price) * If(isBlue, 1.1, 1.0)
        '    Dim qty As Integer = FHNQty(drugs(i))
        '    Dim subTotal As Decimal = Math.Floor(unitprice * qty * 10) / 10
        '    If qty = 0 Then Continue For
        '    If Not firstDrug Then
        '        ACB.click(iType.XPath, $"/html/body/div[2]/table/tbody/tr/td/form[1]/table[1]/tbody/tr[24]/td/table/tbody/tr[{2 + drugsDone.Count}]/td/input")
        '    End If
        '    ACB.setValue(iType.Name, $"visit.drugList[{drugsDone.Count}].name", drugs(i).mcName, True)
        '    ACB.setValue(iType.Name, $"visit.drugList[{drugsDone.Count}].qty", qty)
        '    If Not isDrugFormulary Then ACB.setValue(iType.Name, $"visit.drugList[{drugsDone.Count}].contractCost", subTotal)

        '    Dim sleepcount As Integer = 0
        '    While ACB.getValue(iType.Name, $"visit.drugList[{drugsDone.Count}].contractCost") = "" And sleepcount <= 200
        '        Sleep(1)
        '        sleepcount += 1
        '    End While
        '    If sleepcount >= 200 Then Return False
        '    drugsDone.Add(drugs(i))
        '    firstDrug = False
        'Next
        Return True
    End Function


    Private Function FHNQty(itemCode As String, qty As Integer, conv As Decimal) As Integer
        Dim convQty As Decimal = qty * conv
        Dim floor As Integer = 0
        Select Case itemCode
            Case "FLU600" : floor = 10
            Case "FEDA" : floor = 20
            Case "DANZ" : floor = 20
            Case "MAXO" : floor = 20
            Case "ARC120" : floor = 10
            Case "ALV120" : floor = 10
            Case "CEL200" : floor = 10
            Case "TEL180" : floor = 20
            Case "TELD" : floor = 20
            Case "ATRI" : floor = 20
            Case "ADEZ" : floor = 20
            Case "DMP" : floor = 20
            Case "POLY" : floor = 6
            Case "PIRI" : floor = 20
        End Select
        If convQty <= floor Then convQty = floor
        Return convQty
    End Function
    Private Function FHN_fillProcedures(ByRef ACB As AspenChrome, procs As List(Of ClaimTxe)) As Boolean
        Dim isBlue As Boolean = If(ACB.getValue(iType.Name, "visit.scheme.contractColour") = "#4096EE", True, False)
        Dim firstProc As Boolean = True
        For i = 0 To procs.Count - 1
            If Not firstProc Then ACB.click(iType.XPath, $"/html/body/div[2]/table/tbody/tr/td/form[1]/table[1]/tbody/tr[26]/td/table/tbody/tr[{2 + i}]/td/input")
            Dim unitprice As Decimal = MaxOf(procs(i).mcUnitPrice, procs(i).Price) * If(isBlue, 1.15, 1.1)
            Dim subTotal As Decimal = Math.Floor(unitprice * CInt(procs(i).Quantity) * 100) / 100
            If procs(i).mcName = "Dressing" Then
                ACB.setValue(iType.Name, $"visit.inHseSvcList[{i}].name", procs(i).mcName, 3)
            ElseIf procs(i).mcName = "Influenza Rapid Test" Then
                ACB.setValue(iType.Name, $"visit.inHseSvcList[{i}].name", "Influenza Test", True)
            Else
                ACB.setValue(iType.Name, $"visit.inHseSvcList[{i}].name", procs(i).mcName, True)
            End If
            If isBlue Then ACB.setValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost", subTotal)

            Dim sleepcount As Integer = 0
            'Dim fluBail As Boolean = False
            While ACB.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost") = ""
                Sleep(1)
                sleepcount += 1

                'If sleepcount > 50 AndAlso procs(i).fItemName = "Influenza Rapid Test" AndAlso fluBail = False Then
                '    ACB.setValue(iType.Name, $"visit.inHseSvcList[{i}].name", "Influenza Test", True)
                '    fluBail = True
                'End If

            End While
            If sleepcount >= 200 Then Return False

            firstProc = False
        Next
        Return True
    End Function
    Private Function FHN_getDrugTotal(ByRef ACB As AspenChrome, count As Integer) As Decimal
        Dim total As Decimal = 0
        For i = 0 To count - 1
            Dim price As String = ACB.getValue(iType.Name, $"visit.drugList[{i}].contractCost")
            If IsNumeric(price) Then total += CDec(price)
        Next
        Return total
    End Function
    Private Function FHN_getProcTotal(ByRef ACB As AspenChrome, count As Integer) As Decimal
        Dim total As Decimal = 0
        For i = 0 To count - 1
            total += CDec(ACB.getValue(iType.Name, $"visit.inHseSvcList[{i}].contractCost"))
        Next
        Return total
    End Function
    Private Function getStrMissing(things As IEnumerable) As String
        Dim str As String = ""
        Try
            For Each thing In things
                str &= $"{thing.ItemCode}; "
            Next
        Catch ex As Exception

        End Try
        Return str
    End Function
    Private Function getFHNDiag(icd10 As String) As FHN_Diagnosis
        Using db As New ManagedCareEntities()
            Dim FHNDiag As FHN_Diagnosis
            FHNDiag = db.FHN_Diagnosis.Where(Function(x) x.Code = icd10).FirstOrDefault
            Return FHNDiag
        End Using
    End Function



End Class
