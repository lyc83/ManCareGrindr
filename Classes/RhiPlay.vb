Imports System.Data.SqlClient
Imports System.Globalization
Imports System.Text.RegularExpressions
Imports Microsoft.Playwright

' Headed Chrome for scheme 08B. MHC, FHN, and PWS stay on Selenium.
Public Class RhiPlay
    Private Const URL_LOGIN As String = "https://rafflesone.rafflesmedical.com/ACBilling/Login"
    Private Const URL_SEARCH As String = "https://rafflesone.rafflesmedical.com/ACBilling/TPA/Search/Patient"

    Private Shared _playwright As IPlaywright
    Private Shared ReadOnly _gate As New Object()

    Private _browser As IBrowser
    Private _page As IPage
    Public LoadedPortal As String
    ' 1-based worker. Dialogs arrive off the worker thread.
    Public LogWorker As Integer
    Private _logStore As Integer
    Private _lastDialog As String = ""
    Private ReadOnly _dialogGate As New Object()

    Public ReadOnly Property IsOpen As Boolean
        Get
            Return _page IsNot Nothing AndAlso Not _page.IsClosed
        End Get
    End Property

    Public Shared Function Launch(x As Integer, y As Integer, width As Integer, height As Integer, workerIndex As Integer) As RhiPlay
        Dim session As New RhiPlay()
        session.Open(x, y, width, height, PlayDriver.DebugPort(workerIndex))
        Return session
    End Function

    Public Shared Sub DisposeShared()
        SyncLock _gate
            If _playwright Is Nothing Then Return
            Try
                _playwright.Dispose()
            Catch
            End Try
            _playwright = Nothing
        End SyncLock
    End Sub

    Public Sub Close()
        Try
            If _browser IsNot Nothing Then _browser.CloseAsync().GetAwaiter().GetResult()
        Catch
        End Try
        _browser = Nothing
        _page = Nothing
        LoadedPortal = ""
    End Sub

    Public Function Login(loginInfo As ManagedCareLogin) As Boolean
        If loginInfo Is Nothing OrElse Not IsOpen Then Return False
        Dim toLoad = If(loginInfo.ManagedCareNumber, "")
        If toLoad <> "" AndAlso LoadedPortal = toLoad Then Return True

        Dim detail = loginInfo.Scheme?.ManagedCareDetail
        Dim url = If(detail Is Nothing OrElse String.IsNullOrWhiteSpace(detail.LoginURL), URL_LOGIN, detail.LoginURL.Trim())
        Go(url)
        PassCertificateWarning()

        Dim userName = ElementName(detail?.LoginIDElement, "UserName")
        Dim password = ElementName(detail?.LoginPwdElement, "Password")
        Dim submit = ElementName(detail?.LoginSubmitElement, "btnLogin")
        If loginInfo.UserID <> "" Then Fill("input[name='" & userName & "']", loginInfo.UserID)
        If loginInfo.Password <> "" Then Fill("input[name='" & password & "']", loginInfo.Password)
        Click("#" & submit)

        Dim deadline = DateTime.UtcNow.AddSeconds(15)
        Do
            Dim err = Eval("() => { var n=document.querySelector('.field-validation-error'); return n ? (n.textContent||'') : ''; }")
            If err.Trim() <> "" Then Return False
            Dim href = SafeUrl()
            If href <> "" AndAlso href.IndexOf("/ACBilling/Login", StringComparison.OrdinalIgnoreCase) < 0 Then
                LoadedPortal = toLoad
                Return True
            End If
            Threading.Thread.Sleep(250)
        Loop While DateTime.UtcNow < deadline
        Return False
    End Function

    Public Function SelectPatient(claim As ManagedCareClaim) As SelectPatientResult
        If Not IsOpen OrElse claim Is Nothing OrElse String.IsNullOrWhiteSpace(claim.NRIC) Then Return SelectPatientResult.Fail
        Dim nric = claim.NRIC.Trim().ToUpperInvariant()
        Go(URL_SEARCH)
        Fill("#SearchParameter_NRIC", nric)
        Click("#btnSearch")

        Dim listed As Boolean = False
        Dim deadline = DateTime.UtcNow.AddSeconds(20)
        Do
            Dim href = SafeUrl()
            If href.IndexOf("/TPA/Search/PatientList", StringComparison.OrdinalIgnoreCase) >= 0 Then
                Dim links = Eval("() => String(document.querySelectorAll('#myTable a.lnkNewClaim').length)")
                If links <> "" AndAlso links <> "0" Then
                    listed = True
                    Exit Do
                End If
            End If
            Threading.Thread.Sleep(250)
        Loop While DateTime.UtcNow < deadline
        If Not listed Then Return SelectPatientResult.Fail

        Dim rows = _page.Locator("#myTable tbody tr")
        Dim count = rows.CountAsync().GetAwaiter().GetResult()
        Dim clicked As Boolean = False
        For i = 0 To count - 1
            Dim row = rows.Nth(i)
            Dim id = row.Locator("td").Nth(1).InnerTextAsync().GetAwaiter().GetResult()
            id = If(id, "").Replace(" ", "").ToUpperInvariant()
            If id <> nric Then Continue For
            row.Locator("a.lnkNewClaim").ClickAsync().GetAwaiter().GetResult()
            clicked = True
            Exit For
        Next
        If Not clicked AndAlso count = 1 Then
            rows.Nth(0).Locator("a.lnkNewClaim").ClickAsync().GetAwaiter().GetResult()
            clicked = True
        End If
        If Not clicked Then Return SelectPatientResult.Fail

        deadline = DateTime.UtcNow.AddSeconds(20)
        Do
            If SafeUrl().IndexOf("NewOutpatientClaim", StringComparison.OrdinalIgnoreCase) >= 0 Then
                FillPubDoctor()
                Return SelectPatientResult.Success
            End If
            Threading.Thread.Sleep(250)
        Loop While DateTime.UtcNow < deadline
        Return SelectPatientResult.Fail
    End Function

    ' PUB requires a doctor. The list only offers Others, which opens Other Doctor Name.
    Private Sub FillPubDoctor()
        Dim contract = Eval("() => { var n=document.getElementById('PatientInfo_Contract'); return n ? (n.value||'') : ''; }")
        If Not String.Equals(contract.Trim(), "PUB", StringComparison.OrdinalIgnoreCase) Then Return
        Dim doctor = _page.Locator("#ClaimDetail_DoctorMCR")
        doctor.SelectOptionAsync(New SelectOptionValue With {.Label = "Others"}).GetAwaiter().GetResult()
        Dim other = _page.Locator("#ClaimDetail_OtherDoctorName")
        other.FillAsync("NA").GetAwaiter().GetResult()
    End Sub

    Public Function SubmitClaim(claim As ManagedCareClaim, clinicCode As String) As Boolean
        If claim Is Nothing Then Return Fail(Nothing, "no claim")
        _logStore = claim.StoreID
        If Not IsOpen Then Return Fail(claim, "browser is not open")
        If String.IsNullOrWhiteSpace(claim.NRIC) Then Return Fail(claim, "NRIC is blank")
        EnsureCatalog()
        Dim nric = claim.NRIC.Trim().ToUpperInvariant()
        Dim visit = claim.VisitDate.ToString("yyyy-MM-dd")
        Logger.Log(claim.Scheme, claim.StoreID, "RhiStart " & claim.ID.ToString() & " " & nric & " " & visit)
        Dim prior = VisitClaim(nric, claim.VisitDate, clinicCode)
        If prior = "ERR" Then Return Fail(claim, "claim history could not be read")
        If prior.StartsWith("BLOCK|") Then Return Fail(claim, "claim history blocked " & prior.Substring(6))
        If prior.StartsWith("DONE|") Then Return RecordFinished(claim, prior.Substring(5))
        If prior.StartsWith("PENDING|") Then Return SubmitPending(claim, prior.Substring(8), clinicCode)

        Dim membership = MembershipId(nric)
        If membership = "" Then Return Fail(claim, "no membership for " & nric)
        Go("https://rafflesone.rafflesmedical.com/ACBilling/TPA/OutpatientClaim/NewOutpatientClaim?membershipId=" &
           membership & "&selectedClinic=" & clinicCode & "&serviceType=GP&SearchVisitDate=" & visit)
        Dim expected = visit.Substring(8, 2) & "/" & visit.Substring(5, 2) & "/" & visit.Substring(0, 4)
        If Not WaitForValue("#AdmittedOn", expected) Then Return Fail(claim, "new claim page did not open for " & expected & " " & PageStamp())
        If Not FillOpened(claim, clinicCode) Then Return False
        Return SaveProceedAndRecord(claim)
    End Function

    ' A portal row for this visit is not filed again. A finished row is written to Julius.
    ' A pending row is confirmed, or edited and then confirmed.
    Private Function SubmitPending(claim As ManagedCareClaim, claimNo As String, clinicCode As String) As Boolean
        Go("https://rafflesone.rafflesmedical.com/ACBilling/TPA/OutpatientClaim/ClaimConfirmation?claimNo=" & claimNo)
        If OnConfirmation() AndAlso ConfirmationStatus().Equals("PENDING", StringComparison.OrdinalIgnoreCase) Then
            Dim shown = ReadClaimNumber()
            If Not shown.Equals(claimNo, StringComparison.OrdinalIgnoreCase) Then Return Fail(claim, "pending summary shows " & shown & " expected " & claimNo)
            Return ConfirmAndRecord(claim)
        End If
        Go("https://rafflesone.rafflesmedical.com/ACBilling/TPA/OutpatientClaim/EditOutPatientClaim?claimNo=" & claimNo)
        Dim visit = claim.VisitDate.ToString("yyyy-MM-dd")
        Dim expected = visit.Substring(8, 2) & "/" & visit.Substring(5, 2) & "/" & visit.Substring(0, 4)
        If Not WaitForValue("#AdmittedOn", expected) Then Return Fail(claim, "pending claim " & claimNo & " did not open for " & expected & " " & PageStamp())
        If Not FillOpened(claim, clinicCode) Then Return False
        Return SaveProceedAndRecord(claim)
    End Function

    Private Function FillOpened(claim As ManagedCareClaim, clinicCode As String) As Boolean
        If ClaimLineCount() > 0 Then Return True
        If DiagnosisCount() = 0 Then
            Dim codes = DiagnosisCodes(claim)
            If codes.Count = 0 Then Logger.Log(claim.Scheme, claim.StoreID, "RhiNote " & claim.ID.ToString() & " no mapped diagnosis")
            For Each code In codes
                If Not AddDiagnosis(code) Then Return Fail(claim, "diagnosis " & code & " was not added")
            Next
        End If
        If Not FillCertificate(claim) Then Return Fail(claim, "MC dates did not stick")
        FillPubDoctor()

        Dim contract = Eval("() => { var n=document.getElementById('PatientInfo_Contract'); return n ? (n.value||'') : ''; }").Trim()
        Dim consult = ConsultationPrice(contract, JuliusConsultPrice(claim), clinicCode)
        Dim consultCode = If(contract.StartsWith("DBS", StringComparison.OrdinalIgnoreCase), "X900026", "X900004")
        If consult <= 0D Then Return Fail(claim, "consultation price is 0 for contract " & contract)
        If Not AddPricedItem("CONS", consultCode, consult, 1D, "") Then Return Fail(claim, "consultation " & consultCode & " was not added at " & consult.ToString("0.00", CultureInfo.InvariantCulture))

        For Each line In BillableLines(claim)
            If line.Kind = LineKind.Drug Then
                If Not AddDrug(line) Then Return Fail(claim, "drug " & line.PortalCode & " was not added")
            ElseIf line.Kind = LineKind.Consumable Then
                If Not AddConsumable(line) Then Return Fail(claim, "consumable " & line.ItemName & " was not added")
            ElseIf line.Kind = LineKind.Test Then
                If Not AddProcedure(line) Then Return Fail(claim, "procedure " & line.ItemName & " was not added")
            End If
        Next
        Return True
    End Function

    Private Function VisitClaim(nric As String, visit As Date, clinicCode As String) As String
        Dim iso = visit.ToString("yyyy-MM-dd")
        Dim stamp = visit.ToString("dd-MMM-yy", CultureInfo.InvariantCulture).ToUpperInvariant()
        Dim raw = Eval("async () => { try { const r = await fetch('/ACBilling/TPA/ClaimHistory?idNumber=" & nric & "&clinicCode=" & clinicCode & "', {credentials:'same-origin'}); if (!r.ok) return 'ERR'; const doc = new DOMParser().parseFromString(await r.text(), 'text/html'); if (!doc.querySelector('table')) return 'ERR'; const rows = [...doc.querySelectorAll('tr')].filter(tr => [...tr.querySelectorAll('td')].some(td => (td.getAttribute('data-order')||'')==='" & iso & "' && (td.textContent||'').toUpperCase().indexOf('" & stamp & "')>=0)); const known = ['PENDING','SUBMITTED','APPROVED','PAID','TOPAY','AWAITINGDOCUMENT','REJECTED','CANCELLED','REJECTFORAMENDMENT','REJECTBYFINANCE']; const found = rows.map(tr => { const no = ((tr.querySelector('a')||{}).textContent||'').replace(/\s/g,'').trim(); const status = [...tr.querySelectorAll('td')].map(td => (td.innerText||'').replace(/\s/g,'').toUpperCase()).find(t => known.indexOf(t)>=0) || ''; return no + '|' + status; }).filter(x => x.split('|')[0]); return found.length ? found.join(';') : 'NONE'; } catch (e) { return 'ERR'; } }")
        If raw = "" OrElse raw = "ERR" Then Return "ERR"
        If raw = "NONE" Then Return ""
        Dim doneNo = ""
        Dim pendingNo = ""
        Dim doneCount = 0
        Dim pendingCount = 0
        Dim other = 0
        For Each item In raw.Split(";"c)
            Dim bits = item.Split("|"c)
            If bits.Length < 2 OrElse bits(0) = "" Then Continue For
            Dim status = bits(1)
            If status = "PENDING" Then
                pendingCount += 1
                pendingNo = bits(0)
            ElseIf status = "SUBMITTED" OrElse status = "APPROVED" OrElse status = "PAID" OrElse status = "TOPAY" OrElse status = "AWAITINGDOCUMENT" Then
                doneCount += 1
                doneNo = bits(0)
            Else
                other += 1
            End If
        Next
        If doneCount = 1 AndAlso pendingCount = 0 AndAlso other = 0 Then Return "DONE|" & doneNo
        If doneCount = 0 AndAlso pendingCount = 1 AndAlso other = 0 Then Return "PENDING|" & pendingNo
        If doneCount = 0 AndAlso pendingCount = 0 AndAlso other = 0 Then Return ""
        Return "BLOCK|" & raw
    End Function

    Private Function RecordFinished(claim As ManagedCareClaim, claimNo As String) As Boolean
        Go("https://rafflesone.rafflesmedical.com/ACBilling/TPA/OutpatientClaim/ClaimConfirmation?claimNo=" & claimNo)
        If Not OnConfirmation() Then Return Fail(claim, "saved claim " & claimNo & " did not open " & PageStamp())
        If Not WaitForSummaryAmount() Then Return Fail(claim, "saved claim " & claimNo & " subtotal not ready " & SummaryState())
        Dim shown = ReadClaimNumber()
        If Not shown.Equals(claimNo, StringComparison.OrdinalIgnoreCase) Then Return Fail(claim, "saved claim shows " & shown & " expected " & claimNo)
        Return WriteDone(claim, claimNo, ReadSubTotal())
    End Function

    Private Function SaveProceedAndRecord(claim As ManagedCareClaim) As Boolean
        ClearDialog()
        ClickJs("#saveProceed")
        If Not WaitForSavedSummary(claim) Then Return False
        Return ConfirmAndRecord(claim)
    End Function

    Private Function ConfirmAndRecord(claim As ManagedCareClaim) As Boolean
        If Not WaitForSummaryReady(claim) Then Return False
        Dim claimNo = ReadClaimNumber()
        Dim amount = ReadSubTotal()
        If claimNo = "" OrElse amount <= 0D Then Return Fail(claim, "summary claim " & claimNo & " amount " & amount.ToString("0.00", CultureInfo.InvariantCulture) & " " & SummaryState())
        ClearDialog()
        ClickJs("#confirm")
        If Not WaitForSubmitted(claim) Then Return False
        Return WriteDone(claim, claimNo, amount)
    End Function

    ' Save posts about 900 KB and only then alerts and navigates. The tab stays idle until both have happened.
    Private Function WaitForSavedSummary(claim As ManagedCareClaim) As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(90)
        Do
            Dim saved = LastDialog().Equals("The claim has been saved, kindly proceed to submit the claim.", StringComparison.Ordinal)
            Dim onPage = SafeUrl().IndexOf("ClaimConfirmation", StringComparison.OrdinalIgnoreCase) >= 0
            If saved AndAlso onPage Then Return True
            Threading.Thread.Sleep(300)
        Loop While DateTime.UtcNow < deadline
        Logger.Log(claim.Scheme, claim.StoreID, "RhiFail " & claim.ID.ToString() & " " & claim.NRIC & " save not finished dialog=" & LastDialog() & " " & PageStamp())
        Return False
    End Function

    ' Claim Summary is a multi-megabyte page. Submit stays disabled behind its own spinner until the detail request finishes.
    Private Function WaitForSummaryReady(claim As ManagedCareClaim) As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(60)
        Do
            Dim ready = Eval("() => { const blocked = document.querySelector('.blockUI, .blockOverlay'); const btn = document.getElementById('confirm'); const label = btn ? (btn.innerText||'').replace(/\s+/g,' ').trim().toUpperCase() : ''; const sub = document.getElementById('ClaimItemSummary_SubTotal'); const amount = sub ? parseFloat(sub.value) : NaN; return (!blocked && label==='SUBMIT' && amount > 0) ? 'yes' : ''; }")
            If ready = "yes" Then Return True
            Threading.Thread.Sleep(300)
        Loop While DateTime.UtcNow < deadline
        Logger.Log(claim.Scheme, claim.StoreID, "RhiFail " & claim.ID.ToString() & " " & claim.NRIC & " summary not ready " & SummaryState())
        Return False
    End Function

    Private Function WaitForSummaryAmount() As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(60)
        Do
            Dim ready = Eval("() => { const blocked = document.querySelector('.blockUI, .blockOverlay'); const sub = document.getElementById('ClaimItemSummary_SubTotal'); const amount = sub ? parseFloat(sub.value) : NaN; return (!blocked && amount > 0) ? 'yes' : ''; }")
            If ready = "yes" Then Return True
            Threading.Thread.Sleep(300)
        Loop While DateTime.UtcNow < deadline
        Return False
    End Function

    ' Submit posts about 1.7 MB. Patient Search is reached only after that post and the submitted alert.
    Private Function WaitForSubmitted(claim As ManagedCareClaim) As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(90)
        Do
            If SafeUrl().IndexOf("/TPA/Search/Patient", StringComparison.OrdinalIgnoreCase) >= 0 AndAlso
               LastDialog().Equals("The claim has been submitted.", StringComparison.Ordinal) Then Return True
            Threading.Thread.Sleep(300)
        Loop While DateTime.UtcNow < deadline
        Logger.Log(claim.Scheme, claim.StoreID, "RhiFail " & claim.ID.ToString() & " " & claim.NRIC & " not submitted dialog=" & LastDialog() & " " & PageStamp())
        Return False
    End Function

    Private Function WriteDone(claim As ManagedCareClaim, claimNo As String, amount As Decimal) As Boolean
        If claimNo = "" OrElse amount <= 0D Then Return False
        claim.TPAID = claimNo
        claim.Amount = amount
        If Not claim.MarkClaimDone() Then Return Fail(claim, "Julius update failed for " & claimNo)
        Logger.Log(claim.Scheme, claim.StoreID, "RhiSubmit " & claim.ID.ToString() & " " & claim.NRIC & " " & claimNo & " " & amount.ToString("0.00", CultureInfo.InvariantCulture))
        Return True
    End Function

    Private Function MembershipId(nric As String) As String
        Go(URL_SEARCH)
        Fill("#SearchParameter_NRIC", nric)
        Click("#btnSearch")
        Dim deadline = DateTime.UtcNow.AddSeconds(20)
        Do
            Dim id = Eval("() => { const rows=[...document.querySelectorAll('#myTable tbody tr')]; const row=rows.find(r => ((r.cells[1]||{}).innerText||'').replace(/\\s/g,'').toUpperCase()==='" & nric & "') || (rows.length===1 ? rows[0] : null); const a=row && row.querySelector('a.lnkNewClaim'); return a ? (a.getAttribute('data-membership')||'') : ''; }")
            If id <> "" Then Return id
            Threading.Thread.Sleep(250)
        Loop While DateTime.UtcNow < deadline
        Return ""
    End Function

    Private Function AddDiagnosis(code As String) As Boolean
        Fill("#DiagnosisSearchText", code)
        Click("#btndiagnosisSearch")
        Dim deadline = DateTime.UtcNow.AddSeconds(12)
        Do
            Dim hit = Eval("() => document.querySelector('#diagnosisSearchResult li[code=""" & code & """]') ? 'yes' : ''")
            If hit = "yes" Then
                _page.Locator("#diagnosisSearchResult li[code=""" & code & """]").ClickAsync().GetAwaiter().GetResult()
                Return True
            End If
            Threading.Thread.Sleep(200)
        Loop While DateTime.UtcNow < deadline
        Return False
    End Function

    Private Function FillCertificate(claim As ManagedCareClaim) As Boolean
        Dim mc = claim.MedicalCertificates.Where(Function(x) x.ActiveTill > DateTime.Now).OrderBy(Function(x) x.DateStart).FirstOrDefault()
        If mc Is Nothing Then Return True
        Dim days = (mc.DateEnd.Date - mc.DateStart.Date).Days + 1
        If days < 1 Then days = 1
        Dim startText = mc.DateStart.ToString("dd/MM/yyyy")
        Dim endText = mc.DateEnd.ToString("dd/MM/yyyy")
        ' The MC boxes are datepickers. Typing appends onto the date their change handler already wrote.
        Dim got = Eval("() => { const days='" & days.ToString() & "'; const start='" & startText & "'; const end='" & endText & "'; const d=document.getElementById('TPAMC_MCDays'); const s=document.getElementById('TPAMC_MCStartOn'); const e=document.getElementById('TPAMC_MCEndOn'); if(!d||!s||!e) return ''; d.value=days; s.value=start; e.value=end; return d.value+'|'+s.value+'|'+e.value; }")
        Return got = days.ToString() & "|" & startText & "|" & endText
    End Function

    Private Function ConsultationPrice(contract As String, juliusPrice As Decimal, clinicCode As String) As Decimal
        Dim raw = Eval("async () => { const body=new URLSearchParams({contractCode:(window.dataCollectOutPatientClaim&&dataCollectOutPatientClaim.PatientInfoContract)||'', clinicCode:'" & clinicCode & "', isCashless:(document.getElementById('IsCashlessClaim')||{}).value||'True', visitDate:document.getElementById('AdmittedOn').value, serviceType:(document.getElementById('ServiceTypeCode')||{}).value||'GP'}); const data=await (await fetch('/ACBilling/TPA/OutpatientClaim/GetACConsultationFeeRule',{method:'POST',headers:{'Content-Type':'application/x-www-form-urlencoded; charset=UTF-8'},body,credentials:'same-origin'})).json(); return String(data.ConsultationAmountCapped||''); }")
        Dim cap As Decimal
        If Decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, cap) AndAlso cap > 0D Then Return cap
        If contract.Equals("PUB", StringComparison.OrdinalIgnoreCase) Then Return 17D
        If juliusPrice > 0D Then Return juliusPrice
        Return 0D
    End Function

    Private Function AddDrug(line As RhiLine) As Boolean
        If Not AddPricedItem("PHARM", line.PortalCode, 0D, line.Quantity, "") Then Return False
        Dim unit = ReadLastUnit(line.PortalCode)
        Dim qty = AdjustedQuantity(line, unit)
        SetLastQuantity(line.PortalCode, qty)
        Return True
    End Function

    Private Function AddConsumable(line As RhiLine) As Boolean
        If Not AddOpenItem("MEDC", "X900010", line.ItemName, line.UnitPrice) Then Return False
        SetLastQuantityByName(line.ItemName, line.Quantity)
        SetLastRemarks(line.ItemName, line.PublishName)
        Return True
    End Function

    Private Function AddProcedure(line As RhiLine) As Boolean
        Dim price = If(line.ItemCode = "P-5IN1", 35D, line.UnitPrice)
        If Not AddOpenItem("PROC", "X900017", line.ItemName, price) Then Return False
        SetLastRemarks(line.ItemName, If(line.PublishName, line.ItemName))
        Return True
    End Function

    Private Function AddPricedItem(group As String, code As String, price As Decimal, qty As Decimal, remarks As String) As Boolean
        SetGroup(group)
        If group = "PHARM" OrElse Not WaitItem(code) Then
            Eval("() => { const box=document.getElementById('OutpatientClaimItemSearchText'); if(box){ box.style.display=''; box.value='" & code & "'; } const b=document.getElementById('btnoutpatientClaimItemSearch'); if(b){ b.style.display=''; b.click(); } }")
            If Not WaitItem(code) Then Return False
        End If
        Eval("() => { const row=[...document.querySelectorAll('#divClaimDetailIndexContent tbody tr')].find(tr => ((tr.querySelector('.ItemCode')||{}).value)==='" & code & "'); if(!row) return ''; row.querySelector('.addClaimItem').click(); return 'ok'; }")
        If price > 0D Then SetLastPrice(code, price)
        If qty > 0D AndAlso qty <> 1D Then SetLastQuantity(code, qty)
        If remarks <> "" Then SetLastRemarksByCode(code, remarks)
        Return True
    End Function

    Private Function AddOpenItem(group As String, code As String, description As String, price As Decimal) As Boolean
        SetGroup(group)
        If Not WaitItem(code) Then Return False
        Dim safeName = description.Replace("\", "\\").Replace("'", "\'")
        Eval("() => { const row=[...document.querySelectorAll('#divClaimDetailIndexContent tbody tr')].find(tr => ((tr.querySelector('.ItemCode')||{}).value)==='" & code & "'); if(!row) return ''; const d=row.querySelector('.Description'); const p=row.querySelector('.ItemUnitPrice'); if(d) d.value='" & safeName & "'; if(p) p.value='" & price.ToString("0.00", CultureInfo.InvariantCulture) & "'; row.querySelector('.addClaimItem').click(); return 'ok'; }")
        Return WaitText(description)
    End Function

    Private Function AdjustedQuantity(line As RhiLine, portalUnit As Decimal) As Decimal
        If line.Uom = "ML" Then Return line.Quantity
        Dim qty = line.Quantity
        If qty >= 20D Then Return qty
        Dim portalLine = portalUnit * qty
        If portalLine >= line.JuliusTotal - 0.009D Then Return qty
        If portalUnit > 2.2D Then Return qty
        If qty < 10D Then Return 10D
        Return 20D
    End Function

    Private Sub SetGroup(code As String)
        Eval("() => { const s=document.getElementById('BillingGroupCode'); try { jQuery(s).selectpicker('val','" & code & "'); } catch(e) { s.value='" & code & "'; } jQuery(s).trigger('change'); }")
    End Sub

    Private Function WaitItem(code As String) As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(8)
        Do
            Dim hit = Eval("() => [...document.querySelectorAll('#divClaimDetailIndexContent tbody tr')].some(tr => ((tr.querySelector('.ItemCode')||{}).value)==='" & code & "') ? 'yes' : ''")
            If hit = "yes" Then Return True
            Threading.Thread.Sleep(200)
        Loop While DateTime.UtcNow < deadline
        Return False
    End Function

    Private Function WaitText(description As String) As Boolean
        Dim needle = description.Replace("'", "\'")
        Dim deadline = DateTime.UtcNow.AddSeconds(8)
        Do
            Dim hit = Eval("() => [...document.querySelectorAll('#ClaimItemList .Description')].some(el => (el.value||'')==='" & needle & "') ? 'yes' : ''")
            If hit = "yes" Then Return True
            Threading.Thread.Sleep(200)
        Loop While DateTime.UtcNow < deadline
        Return False
    End Function

    Private Function WaitForValue(selector As String, expected As String) As Boolean
        Dim deadline = DateTime.UtcNow.AddSeconds(15)
        Do
            Dim value = Eval("() => { const n=document.querySelector('" & selector & "'); return n ? (n.value||'') : ''; }")
            If value = expected Then Return True
            Threading.Thread.Sleep(200)
        Loop While DateTime.UtcNow < deadline
        Return False
    End Function

    Private Function ReadLastUnit(code As String) As Decimal
        Dim raw = Eval("() => { const rows=[...document.querySelectorAll('#ClaimItemList .ClaimItemDetail')].filter(el => ((el.querySelector('.ItemCode')||{}).value)==='" & code & "'); const row=rows[rows.length-1]; const p=row && row.querySelector('.UnitPrice'); return p ? p.value : ''; }")
        Dim n As Decimal
        If Decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, n) Then Return n
        Return 0D
    End Function

    Private Sub SetLastQuantity(code As String, qty As Decimal)
        Eval("() => { const rows=[...document.querySelectorAll('#ClaimItemList .ClaimItemDetail')].filter(el => ((el.querySelector('.ItemCode')||{}).value)==='" & code & "'); const row=rows[rows.length-1]; const q=row && row.querySelector('.Quantity'); if(!q) return; q.value='" & qty.ToString("0.##", CultureInfo.InvariantCulture) & "'; jQuery(q).trigger('change'); }")
    End Sub

    Private Sub SetLastQuantityByName(description As String, qty As Decimal)
        Dim needle = description.Replace("'", "\'")
        Eval("() => { const rows=[...document.querySelectorAll('#ClaimItemList .ClaimItemDetail')].filter(el => ((el.querySelector('.Description')||{}).value)==='" & needle & "'); const row=rows[rows.length-1]; const q=row && row.querySelector('.Quantity'); if(!q) return; q.value='" & qty.ToString("0.##", CultureInfo.InvariantCulture) & "'; jQuery(q).trigger('change'); }")
    End Sub

    Private Sub SetLastPrice(code As String, price As Decimal)
        Eval("() => { const rows=[...document.querySelectorAll('#ClaimItemList .ClaimItemDetail')].filter(el => ((el.querySelector('.ItemCode')||{}).value)==='" & code & "'); const row=rows[rows.length-1]; const p=row && row.querySelector('.UnitPrice'); if(!p) return; p.value='" & price.ToString("0.00", CultureInfo.InvariantCulture) & "'; jQuery(p).trigger('change'); }")
    End Sub

    Private Sub SetLastRemarks(description As String, publishName As String)
        If String.IsNullOrWhiteSpace(publishName) Then Return
        Dim needle = description.Replace("'", "\'")
        Dim note = publishName.Trim().Replace("'", "\'")
        Eval("() => { const rows=[...document.querySelectorAll('#ClaimItemList .ClaimItemDetail')].filter(el => ((el.querySelector('.Description')||{}).value)==='" & needle & "'); const row=rows[rows.length-1]; const r=row && row.querySelector('.Remarks'); if(!r) return; const cur=(r.value||'').trim(); r.value = cur && cur.toUpperCase()!=='" & note.ToUpperInvariant() & "' ? (cur+' " & note & "') : '" & note & "'; }")
    End Sub

    Private Sub SetLastRemarksByCode(code As String, publishName As String)
        Dim note = publishName.Trim().Replace("'", "\'")
        Eval("() => { const rows=[...document.querySelectorAll('#ClaimItemList .ClaimItemDetail')].filter(el => ((el.querySelector('.ItemCode')||{}).value)==='" & code & "'); const row=rows[rows.length-1]; const r=row && row.querySelector('.Remarks'); if(!r) return; r.value='" & note & "'; }")
    End Sub

    Private Function OnConfirmation() As Boolean
        Return SafeUrl().IndexOf("ClaimConfirmation", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Function ConfirmationStatus() As String
        Return Eval("() => { const n=document.getElementById('hfClaimConfirmationData'); if(!n) return ''; try { return JSON.parse(n.getAttribute('data-value')).FinalExtClaimStatusCode || ''; } catch(e) { return ''; } }").Trim()
    End Function

    Private Function ReadClaimNumber() As String
        Return Eval("() => { const a=document.querySelector('#ConfirmForm #ClaimNumber') || document.getElementById('ClaimNumber'); if (a && a.value) return a.value.trim(); const b=document.querySelector('b.p-num'); return b ? (b.textContent||'').trim() : ''; }").Trim()
    End Function

    Private Function ReadSubTotal() As Decimal
        Dim raw = Eval("() => { const n=document.getElementById('ClaimItemSummary_SubTotal'); return n ? (n.value||'') : ''; }")
        Dim amount As Decimal
        If Decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, amount) Then Return amount
        Return 0D
    End Function

    Private Function ClaimLineCount() As Integer
        Dim raw = Eval("() => String(document.querySelectorAll('#ClaimItemList .ClaimItemDetail').length)")
        Dim count As Integer
        If Integer.TryParse(raw, count) Then Return count
        Return 0
    End Function

    Private Function DiagnosisCount() As Integer
        Dim raw = Eval("() => String(document.querySelectorAll('[name$="".DiagnosisCode""]').length)")
        Dim count As Integer
        If Integer.TryParse(raw, count) Then Return count
        Return 0
    End Function

    Private Sub ClickJs(selector As String)
        Eval("() => { const n=document.querySelector('" & selector.Replace("'", "\'") & "'); if(n) n.click(); return 'ok'; }")
    End Sub

    Private Shared _drugs As Dictionary(Of Integer, RhiDrug)
    Private Shared _diagMap As Dictionary(Of String, String)
    Private Shared _diagBare As Dictionary(Of String, String)

    Private Shared Sub EnsureCatalog()
        If _drugs IsNot Nothing Then Return
        Dim drugs As New Dictionary(Of Integer, RhiDrug)
        Dim diagMap As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim bareCount As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Dim bareCode As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("SELECT m.ItemID, m.Conversion, d.ItemCode, d.UOM FROM mnc.DrugRHIMap m JOIN mnc.DrugRHI d ON d.Id = m.RHIID", cn)
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        drugs(rd.GetInt32(0)) = New RhiDrug With {
                            .Code = rd.GetString(2),
                            .Conversion = If(rd.IsDBNull(1), 1D, rd.GetDecimal(1)),
                            .Uom = If(rd.IsDBNull(3), "", rd.GetString(3))
                        }
                    End While
                End Using
            End Using
            Using cm As New SqlCommand("SELECT m.DiagCode, d.DiagnosisCode FROM mnc.DiagnosisRHIMap m JOIN mnc.DiagnosisRHI d ON d.Id = m.RHIID", cn)
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        diagMap(rd.GetString(0)) = rd.GetString(1)
                    End While
                End Using
            End Using
            Using cm As New SqlCommand("SELECT DiagnosisCode FROM mnc.DiagnosisRHI", cn)
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        Dim code = rd.GetString(0)
                        Dim bare = code.Replace(".", "")
                        If bareCount.ContainsKey(bare) Then
                            bareCount(bare) += 1
                        Else
                            bareCount(bare) = 1
                            bareCode(bare) = code
                        End If
                    End While
                End Using
            End Using
        End Using
        Dim unique As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each pair In bareCount
            If pair.Value = 1 Then unique(pair.Key) = bareCode(pair.Key)
        Next
        _drugs = drugs
        _diagMap = diagMap
        _diagBare = unique
    End Sub

    Private Shared Function DiagnosisCodes(claim As ManagedCareClaim) As List(Of String)
        Dim codes As New List(Of String)
        If claim.Visit Is Nothing OrElse claim.Visit.VisitDiagnoses Is Nothing Then Return codes
        For Each vd In claim.Visit.VisitDiagnoses
            If vd.Void.GetValueOrDefault() OrElse vd.REF_Diagnosis Is Nothing Then Continue For
            Dim raw = If(vd.REF_Diagnosis.Code, "").Trim()
            If raw = "" Then Continue For
            Dim mapped = ""
            If _diagMap.ContainsKey(raw) Then
                mapped = _diagMap(raw)
            ElseIf _diagBare.ContainsKey(raw.Replace(".", "")) Then
                mapped = _diagBare(raw.Replace(".", ""))
            End If
            If mapped <> "" AndAlso Not codes.Contains(mapped) Then codes.Add(mapped)
        Next
        Return codes
    End Function

    Private Shared Function JuliusConsultPrice(claim As ManagedCareClaim) As Decimal
        Dim line = BillableSource(claim).FirstOrDefault(Function(inv) inv.ItemID = 1679)
        If line Is Nothing Then Return 0D
        Return If(line.UnitPrice, 0D)
    End Function

    Private Shared Function BillableLines(claim As ManagedCareClaim) As List(Of RhiLine)
        Dim lines As New List(Of RhiLine)
        For Each inv In BillableSource(claim)
            If unclaimableItemIDs.Contains(inv.ItemID) Then Continue For
            If inv.Inactive.GetValueOrDefault() Then Continue For
            Dim item = inv.Item
            Dim kind = If(item Is Nothing, ItemType.Medication, item.ItemType)
            If kind = ItemType.Investigation Then
                Dim poc = item IsNot Nothing AndAlso item.DeptCategoryDetailID = 35
                If Not poc AndAlso Not String.Equals(inv.ItemCode, "P-5IN1", StringComparison.OrdinalIgnoreCase) Then Continue For
                lines.Add(New RhiLine With {
                    .Kind = LineKind.Test,
                    .ItemCode = inv.ItemCode,
                    .ItemName = If(inv.ItemName, inv.ItemCode),
                    .PublishName = If(inv.PublishName, inv.ItemName),
                    .UnitPrice = If(inv.UnitPrice, 0D),
                    .Quantity = If(inv.Quantity, 0D)
                })
            ElseIf kind = ItemType.Medication OrElse item Is Nothing Then
                Dim qty = If(inv.Quantity, 0D)
                Dim julius = inv.SubTotal
                If julius <= 0D Then julius = qty * If(inv.UnitPrice, 0D)
                If _drugs.ContainsKey(inv.ItemID) Then
                    Dim drug = _drugs(inv.ItemID)
                    lines.Add(New RhiLine With {
                        .Kind = LineKind.Drug,
                        .PortalCode = drug.Code,
                        .Uom = drug.Uom,
                        .Quantity = qty * If(drug.Conversion = 0D, 1D, drug.Conversion),
                        .JuliusTotal = julius,
                        .UnitPrice = If(inv.UnitPrice, 0D)
                    })
                Else
                    lines.Add(New RhiLine With {
                        .Kind = LineKind.Consumable,
                        .ItemCode = inv.ItemCode,
                        .ItemName = If(inv.ItemName, inv.ItemCode),
                        .PublishName = If(inv.PublishName, ""),
                        .Quantity = qty,
                        .UnitPrice = If(inv.UnitPrice, 0D),
                        .JuliusTotal = julius
                    })
                End If
            End If
        Next
        Return lines
    End Function

    Private Shared Function BillableSource(claim As ManagedCareClaim) As IEnumerable(Of InvoiceItemEntry)
        If claim.BatchVisitInvoice Is Nothing OrElse claim.BatchVisitInvoice.InvoiceItemEntries Is Nothing Then
            Return Enumerable.Empty(Of InvoiceItemEntry)()
        End If
        Return claim.BatchVisitInvoice.InvoiceItemEntries
    End Function

    Private Enum LineKind
        Drug
        Consumable
        Test
    End Enum

    Private Class RhiDrug
        Public Code As String
        Public Conversion As Decimal
        Public Uom As String
    End Class

    Private Class RhiLine
        Public Kind As LineKind
        Public ItemCode As String
        Public ItemName As String
        Public PublishName As String
        Public PortalCode As String
        Public Uom As String
        Public Quantity As Decimal
        Public UnitPrice As Decimal
        Public JuliusTotal As Decimal
    End Class

    Private Sub Open(x As Integer, y As Integer, width As Integer, height As Integer, debugPort As Integer)
        Dim pw = SharedPlaywright()
        Dim opts As New BrowserTypeLaunchOptions With {
            .Headless = False,
            .Channel = "chrome",
            .Args = New String() {
                "--disable-popup-blocking",
                "--disable-notifications",
                "--remote-debugging-port=" & debugPort.ToString(),
                "--window-position=" & x.ToString() & "," & y.ToString(),
                "--window-size=" & Math.Max(400, width).ToString() & "," & Math.Max(300, height).ToString()
            }
        }
        _browser = pw.Chromium.LaunchAsync(opts).GetAwaiter().GetResult()
        _page = _browser.NewPageAsync(New BrowserNewPageOptions With {
            .ViewportSize = ViewportSize.NoViewport
        }).GetAwaiter().GetResult()
        _page.SetDefaultTimeout(20000)
        AddHandler _page.Dialog, AddressOf AcceptDialog
        Place(x, y, width, height)
    End Sub

    Public Sub Place(x As Integer, y As Integer, width As Integer, height As Integer)
        If Not IsOpen Then Return
        Dim cdp = _page.Context.NewCDPSessionAsync(_page).GetAwaiter().GetResult()
        Try
            Dim info = cdp.SendAsync("Browser.getWindowForTarget").GetAwaiter().GetResult()
            Dim windowId = info.Value.GetProperty("windowId").GetInt32()
            Dim bounds As New Dictionary(Of String, Object) From {
                {"left", x},
                {"top", y},
                {"width", Math.Max(400, width)},
                {"height", Math.Max(300, height)},
                {"windowState", "normal"}
            }
            cdp.SendAsync("Browser.setWindowBounds", New Dictionary(Of String, Object) From {
                {"windowId", windowId},
                {"bounds", bounds}
            }).GetAwaiter().GetResult()
        Finally
            cdp.DetachAsync().GetAwaiter().GetResult()
        End Try
    End Sub

    Private Sub AcceptDialog(sender As Object, dialog As IDialog)
        Dim message = ""
        Try
            message = If(dialog.Message, "").Trim()
        Catch
        End Try
        NoteDialog(message)
        If message.Equals("The claim has been saved, kindly proceed to submit the claim.", StringComparison.Ordinal) OrElse
           message.Equals("The claim has been submitted.", StringComparison.Ordinal) Then
            Try
                dialog.AcceptAsync()
            Catch
            End Try
        Else
            Try
                If LogWorker > 0 Then
                    Logger.LogToWorker(LogWorker, "08B", _logStore, "RhiAlert " & message)
                Else
                    Logger.Log("08B", _logStore, "RhiAlert " & message)
                End If
            Catch
            End Try
        End If
    End Sub

    Private Sub NoteDialog(message As String)
        SyncLock _dialogGate
            _lastDialog = If(message, "")
        End SyncLock
    End Sub

    Private Sub ClearDialog()
        SyncLock _dialogGate
            _lastDialog = ""
        End SyncLock
    End Sub

    Private Function LastDialog() As String
        SyncLock _dialogGate
            Return If(_lastDialog, "")
        End SyncLock
    End Function

    Private Function Fail(claim As ManagedCareClaim, reason As String) As Boolean
        Dim scheme = "08B"
        Dim store = _logStore
        Dim id = "?"
        Dim nric = ""
        If claim IsNot Nothing Then
            If Not String.IsNullOrWhiteSpace(claim.Scheme) Then scheme = claim.Scheme
            store = claim.StoreID
            id = claim.ID.ToString()
            nric = If(claim.NRIC, "")
        End If
        Logger.Log(scheme, store, "RhiFail " & id & " " & nric & " " & reason)
        Return False
    End Function

    Private Function PageStamp() As String
        Dim admitted = Eval("() => { const n=document.getElementById('AdmittedOn'); return n ? (n.value||'') : ''; }")
        Return "admitted=" & admitted & " url=" & SafeUrl()
    End Function

    Private Function SummaryState() As String
        Return Eval("() => { const blocked=!!document.querySelector('.blockUI, .blockOverlay'); const btn=document.getElementById('confirm'); const label=btn?(btn.innerText||'').replace(/\s+/g,' ').trim():''; const sub=document.getElementById('ClaimItemSummary_SubTotal'); const amount=sub?(sub.value||''):''; return 'blocked='+blocked+' label='+label+' sub='+amount+' url='+location.href; }")
    End Function

    Private Shared Function SharedPlaywright() As IPlaywright
        SyncLock _gate
            If _playwright Is Nothing Then _playwright = Microsoft.Playwright.Playwright.CreateAsync().GetAwaiter().GetResult()
            Return _playwright
        End SyncLock
    End Function

    Private Sub Go(url As String)
        _page.GotoAsync(url, New PageGotoOptions With {.WaitUntil = WaitUntilState.DOMContentLoaded}).GetAwaiter().GetResult()
    End Sub

    Private Sub PassCertificateWarning()
        Dim details = _page.Locator("#details-button")
        If details.CountAsync().GetAwaiter().GetResult() = 0 Then Return
        If Not details.IsVisibleAsync().GetAwaiter().GetResult() Then Return
        details.ClickAsync().GetAwaiter().GetResult()
        Dim proceed = _page.Locator("#proceed-link")
        If proceed.IsVisibleAsync().GetAwaiter().GetResult() Then proceed.ClickAsync().GetAwaiter().GetResult()
    End Sub

    Private Sub Fill(selector As String, value As String)
        _page.Locator(selector).FillAsync(If(value, "")).GetAwaiter().GetResult()
    End Sub

    Private Sub Click(selector As String)
        _page.Locator(selector).ClickAsync().GetAwaiter().GetResult()
    End Sub

    Private Function Eval(script As String) As String
        Try
            Dim raw = _page.EvaluateAsync(Of String)(script).GetAwaiter().GetResult()
            Return If(raw, "")
        Catch
            Return ""
        End Try
    End Function

    Private Function SafeUrl() As String
        Try
            Return If(_page.Url, "")
        Catch
            Return ""
        End Try
    End Function

    Private Shared Function ElementName(stored As String, fallback As String) As String
        If String.IsNullOrWhiteSpace(stored) OrElse stored.Length < 3 Then Return fallback
        Return stored.Substring(2)
    End Function
End Class
