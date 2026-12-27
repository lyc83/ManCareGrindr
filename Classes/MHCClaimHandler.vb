Imports OpenQA.Selenium
Imports System.Data.SqlClient
Imports System.Diagnostics
Imports System.Globalization
Imports Newtonsoft.Json.Linq
Imports ManCareGrindr.AspenChrome

Public Class MhcClaimHandler
    Implements IClaimHandler

    Private Const MaxMhcDiagnoses As Integer = 2
    Private Const DefaultMhcDiagnosisCode As String = "M791"

    Private Shared ReadOnly MhcDiagnosisFields As String(,) = {
        {"diagnosisPriIdTemp", "diagnosisPriId"},
        {"diagnosisSecIdTemp", "diagnosisSecId"}
    }

    Public ReadOnly Property SchemePrefix As String Implements IClaimHandler.SchemePrefix
        Get
            Return "01"
        End Get
    End Property

    Public Function CanHandle(schemeNumber As String) As Boolean Implements IClaimHandler.CanHandle
        Return schemeNumber IsNot Nothing AndAlso schemeNumber.StartsWith("01")
    End Function

    Public Function Login(ac As AspenChrome, loginInfo As ManagedCareLogin) As Boolean Implements IClaimHandler.Login
        ' TODO: move MHC login sequence here
        Return True
    End Function

    Public Function SelectPatient(ac As AspenChrome, claim As ManagedCareClaim) As SelectPatientResult Implements IClaimHandler.SelectPatient
        Return SelectPatient(New SeleniumMhcPage(ac), claim)
    End Function

    Public Function SelectPatient(page As IMhcPage, claim As ManagedCareClaim) As SelectPatientResult
        Try
            claim.Watch?.CheckAbort()
            Dim result As MHCSelectPatientResult = SelectMhcPatient(page, claim)
            Select Case result
                Case MHCSelectPatientResult.Success : Return SelectPatientResult.Success
                Case MHCSelectPatientResult.ChangeScheme : Return SelectPatientResult.ChangeScheme
                Case MHCSelectPatientResult.FailHard : Return SelectPatientResult.FailHard
                Case Else : Return SelectPatientResult.Fail
            End Select
        Catch ex As ClaimWatchHalted
            Throw
        Catch ex As Exception
            NoteMhc(claim, "SelectPatient", ex)
            Throw
        End Try
    End Function

    Public Function FillClaim(ac As AspenChrome, claim As ManagedCareClaim) As ClaimResult Implements IClaimHandler.FillClaim
        Return FillClaim(New SeleniumMhcPage(ac), claim)
    End Function

    Public Function FillClaim(page As IMhcPage, claim As ManagedCareClaim) As ClaimResult
        Try
            Dim code As Integer = FillMhcClaimInternal(page, claim)
            Select Case code
                Case 1 : Return ClaimResult.Success
                Case 3 : Return ClaimResult.Stopped
                Case 0 : Return ClaimResult.Failed
                Case Else : Return ClaimResult.PartialSuccess
            End Select
        Catch ex As ClaimWatchHalted
            Throw
        Catch ex As Exception
            NoteMhc(claim, "FillClaim", ex)
            Throw
        End Try
    End Function

    Public Function IngestSubmittedVisit(page As IMhcPage, claim As ManagedCareClaim) As Boolean
        If Not OpenMhcSubmittedList(page) Then
            Logger.Log(If(claim.Scheme, "01"), claim.StoreID, "Ingest " & claim.ID.ToString() & " list-did-not-open")
            Return False
        End If
        Return IngestVisitId(page, claim)
    End Function

    Public Function IngestVisitId(ac As AspenChrome, claim As ManagedCareClaim) As Boolean Implements IClaimHandler.IngestVisitId
        Return IngestVisitId(New SeleniumMhcPage(ac), claim)
    End Function

    Private Function IngestVisitId(page As IMhcPage, claim As ManagedCareClaim) As Boolean
        Try
            Dim vn As String = GetMhcVisitNumber(page, claim)
            If String.IsNullOrWhiteSpace(vn) Then Return False
            claim.TPAID = vn
            Return claim.SaveTpaId()
        Catch ex As Exception
            NoteMhc(claim, "IngestVisitId", ex)
            Throw
        End Try
    End Function

    Private _keepClaim As Boolean

    Friend Function OpenCatalogueVisit(ac As AspenChrome, claim As ManagedCareClaim) As Boolean
        _keepClaim = True
        Try
            Dim portal As IMhcPage = New SeleniumMhcPage(ac)
            If SelectMhcPatientNormalVisit(portal, claim) <> MHCSelectPatientResult.Success Then Return False
            portal.Choose("name", "subType", "2")
            Return True
        Finally
            _keepClaim = False
        End Try
    End Function

    Private Sub NoteMhc(claim As ManagedCareClaim, source As String, ex As Exception)
        Dim storeId As Integer = 0
        Dim scheme As String = ""
        Dim claimId As Integer? = Nothing
        If claim IsNot Nothing Then
            storeId = claim.StoreID
            scheme = claim.Scheme
            claimId = claim.ID
        End If
        Logger.LogError("MhcClaimHandler." & source, storeId, scheme, claimId, ex)
    End Sub

    Private Function MhcCsrfPage(page As IMhcPage) As Boolean
        Dim msg = If(page.TextOf("class", "LastMsg"), "")
        Return msg.IndexOf("csrf detected", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ' The post already dropped the session. Stop this claim so the retry can log in again.
    Private Function LeaveForCsrf(page As IMhcPage, claim As ManagedCareClaim) As Boolean
        If Not MhcCsrfPage(page) Then Return False
        TrialLog(claim, "csrf page")
        If Not _keepClaim Then claim.MarkClaimFailed("csrf detected")
        Return True
    End Function

    Private Function MhcResetPage(page As IMhcPage) As Boolean
        Dim url = If(page.Url(), "")
        If url.IndexOf("chrome-error", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
        Dim source = If(page.PageSource(), "")
        Return source.IndexOf("ERR_CONNECTION_RESET", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
            source.IndexOf("connection was reset", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ' Chrome replaced the claim form with its connection-reset page. Stop before drug lookups and submit retries.
    Private Function LeaveForReset(page As IMhcPage, claim As ManagedCareClaim) As Boolean
        If Not MhcResetPage(page) Then Return False
        TrialLog(claim, "connection reset")
        If Not _keepClaim Then claim.MarkClaimFailed("connection reset")
        Return True
    End Function

#Region "Patient Selection"

    Private Function SelectMhcPatient(page As IMhcPage, claim As ManagedCareClaim) As MHCSelectPatientResult
        Dim result As MHCSelectPatientResult = SelectMhcPatientQrVisit(page, claim)
        If result <> MHCSelectPatientResult.Success Then
            result = SelectMhcPatientNormalVisit(page, claim)
        End If
        Return result
    End Function

    Private Function SelectMhcPatientQrVisit(page As IMhcPage, claim As ManagedCareClaim) As MHCSelectPatientResult
        claim.Watch?.CheckAbort()
        Select Case claim.Scheme
            Case "01B", "01C", "01G" : Return MHCSelectPatientResult.Fail
        End Select

        If Not page.ClickLink("Add QR Visit") Then Return MHCSelectPatientResult.Fail

        page.SetDatePart("fromDate", "Day", claim.VisitDate.ToString("dd"))
        page.SetDatePart("fromDate", "Month", claim.VisitDate.ToString("MM"))
        page.SetDatePart("fromDate", "Year", claim.VisitDate.ToString("yyyy"))
        page.SetDatePart("toDate", "Day", claim.VisitDate.ToString("dd"))
        page.SetDatePart("toDate", "Month", claim.VisitDate.ToString("MM"))
        page.SetDatePart("toDate", "Year", claim.VisitDate.ToString("yyyy"))

        For Each sType In {SearchType.NRIC, SearchType.Name}
            page.Choose("name", "key", If(sType = SearchType.Name, "patientName", "patientNric"))
            Select Case sType
                Case SearchType.Name : page.SetField("name", "keyValue", claim.PatientName)
                Case SearchType.NRIC : page.SetField("name", "keyValue", MhcNricBoxValue(claim))
            End Select
            page.Click("name", "SearchAction")
            If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail
            Sleep(5)

            Dim tableRows = page.Rows("label", "Scanned Date")
            If tableRows.Count <= 1 Then Continue For
            Dim upper As New List(Of String)
            For i = 1 To tableRows.Count - 1
                upper.Add(String.Join(" ", tableRows(i)).ToUpperInvariant())
            Next
            Dim pick = MhcPickQrIndex(upper)
            If pick < 0 Then Continue For
            If Not page.ClickRowHref("label", "Scanned Date", pick, "EmpOpenVisitNewAction") Then Continue For
            If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail
            page.Choose("name", "visitType", "0")
            If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail
            If page.Click("name", "OkAction") Then
                If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail
                Return MHCSelectPatientResult.Success
            End If
        Next

        Return MHCSelectPatientResult.Fail
    End Function

    Private Function MhcPickQrIndex(upper As List(Of String)) As Integer
        If upper Is Nothing OrElse upper.Count = 0 Then Return -1
        Dim eagle = upper.Any(Function(t) t.Contains("ESA-DIRECT") OrElse t.Contains("EAGLE SERVICES ASIA"))
        If Not eagle Then Return 0
        For i = 0 To upper.Count - 1
            If upper(i).Contains("EMPLOYEE") AndAlso Not upper(i).Contains("ESA-DIRECT") Then Return i
        Next
        Return -1
    End Function

    Private Function SelectMhcPatientNormalVisit(page As IMhcPage, claim As ManagedCareClaim) As MHCSelectPatientResult
        claim.Watch?.CheckAbort()
        Dim lt As String = If(claim.Scheme = "01G", "Add AIA Visit", "Add Normal Visit")
        If Not page.ClickLink(lt) Then Return MHCSelectPatientResult.FailHard
        If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail

        If claim.Scheme.IsOneOf("01D", "01G") Then page.Click("xpath", "//*[@id='ctr_block']/div[1]/img")
        Sleep(5)

        Dim idenProgramType As String = If(claim.Scheme = "01G", "aiaProgram", "otherProgram")
        page.Click("name", idenProgramType, True)

        If claim.Scheme.IsOneOf("01B", "01C") Then
            page.SetBare("id", "visitDateAsString", claim.VisitDate.ToString("dd'/'MM'/'yyyy"))
        Else
            page.SetBare("name", "asOfDateAsString", claim.VisitDate.ToString("dd'/'MM'/'yyyy"))
        End If

        Dim searchOrder = {SearchType.MemberID, SearchType.NRIC, SearchType.Name}
        Dim lastReason As String = ""

        For index = 0 To searchOrder.Length - 1
            claim.Watch?.CheckAbort()
            Dim search = searchOrder(index)
            If Not MhcSearch(page, claim, search) Then Continue For
            If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail
            Dim pageNote = MhcPageParagraph(page)
            If TryMoveByPortalText(claim, pageNote) Then Return MHCSelectPatientResult.ChangeScheme
            Dim lastSearch = index = searchOrder.Length - 1
            If Not MhcPatientTableHasRows(page) Then
                If pageNote <> "" Then lastReason = pageNote
                Continue For
            End If

            Dim failReason As String = ""
            Dim selectResult = SelectPatientSchemeNew(page, claim, search, lastSearch, failReason)
            If failReason <> "" Then lastReason = failReason
            If selectResult = MHCSelectPatientResult.Success Then
                Dim banner As String = MhcSearchErrorText(page)
                If banner = "" Then
                    page.AcceptDialog()
                    Return MHCSelectPatientResult.Success
                End If
                Return FailSelect(claim, "search error: " & banner)
            End If
            If selectResult <> MHCSelectPatientResult.Fail OrElse lastSearch Then Return selectResult
        Next

        Dim errortext As String
        Select Case claim.Scheme
            Case "01C" : errortext = page.TextOf("xpath", "/html/body/table/tbody/tr[2]/td[2]/p[2]").RemoveWhiteSpace
            Case "01G" : errortext = page.TextOf("xpath", "//*[@id='content']/p[2]").RemoveWhiteSpace
            Case Else : errortext = page.TextOf("xpath", "//*[@id='content']/p[1]").RemoveWhiteSpace
        End Select

        If errortext <> "" AndAlso TryMoveByPortalText(claim, errortext) Then Return MHCSelectPatientResult.ChangeScheme
        Dim reason = If(lastReason <> "", lastReason, errortext)
        If reason = "" Then reason = "no patient match"
        Return FailSelect(claim, reason)
    End Function

    Friend Sub OpenAddNormalVisitFirstSearch(ac As AspenChrome, claim As ManagedCareClaim)
        OpenAddNormalVisitFirstSearch(New SeleniumMhcPage(ac), claim)
    End Sub

    Friend Sub OpenAddNormalVisitFirstSearch(page As IMhcPage, claim As ManagedCareClaim)
        Dim lt As String = If(claim.Scheme = "01G", "Add AIA Visit", "Add Normal Visit")
        If Not page.ClickLink(lt) Then Throw New InvalidOperationException(lt & " did not open.")

        If claim.Scheme.IsOneOf("01D", "01G") Then page.Click("xpath", "//*[@id='ctr_block']/div[1]/img")
        Sleep(5)

        Dim idenProgramType As String = If(claim.Scheme = "01G", "aiaProgram", "otherProgram")
        page.Click("name", idenProgramType, True)

        If claim.Scheme.IsOneOf("01B", "01C") Then
            page.SetBare("id", "visitDateAsString", claim.VisitDate.ToString("dd'/'MM'/'yyyy"))
        Else
            page.SetBare("name", "asOfDateAsString", claim.VisitDate.ToString("dd'/'MM'/'yyyy"))
        End If

        Dim first As SearchType
        Select Case claim.Scheme
            Case "01G" : first = SearchType.MemberID
            Case Else : first = SearchType.NRIC
        End Select
        If Not MhcSearch(page, claim, first) Then Throw New InvalidOperationException("Nothing to put in the first search box.")
    End Sub

    Private Function MhcSearch(page As IMhcPage, claim As ManagedCareClaim, type As SearchType) As Boolean
        Dim mce As ManagedCareDetail = details.Where(Function(x) x.Number = claim.Scheme).FirstOrDefault
        If mce Is Nothing OrElse mce.LoginURL Is Nothing Then Return False

        Dim weNRIC As New ManagedCareWebElement(mce.NRICTextElement)
        Dim weNRICSub As New ManagedCareWebElement(mce.NRICSubmitElement)
        Dim weMBID As New ManagedCareWebElement(mce.MemberIDTextElement)
        Dim weMBID_Sub As New ManagedCareWebElement(mce.MemberIDSubmitElement)
        Dim weName As New ManagedCareWebElement(mce.NameTextElement)
        Dim weName_Sub As New ManagedCareWebElement(mce.NameSubmitElement)

        Select Case type
            Case SearchType.NRIC
                Dim idValue = MhcNricBoxValue(claim)
                If claim.Scheme = "01I" AndAlso String.IsNullOrWhiteSpace(idValue) Then Return False
                page.SetField(MhcKind(weNRIC.Type), weNRIC.Name, idValue)
                page.Click(MhcKind(weNRICSub.Type), weNRICSub.Name)
            Case SearchType.MemberID
                If String.IsNullOrWhiteSpace(claim.MemberID) Then Return False
                page.SetField(MhcKind(weMBID.Type), weMBID.Name, claim.MemberID)
                page.Click(MhcKind(weMBID_Sub.Type), weMBID_Sub.Name)
            Case SearchType.Name
                If weName.Name Is Nothing Then Return False
                page.SetField(MhcKind(weName.Type), weName.Name, claim.PatientName.Substring(0, MinOf(30, claim.PatientName.Length)))
                page.Click(MhcKind(weName_Sub.Type), weName_Sub.Name)
        End Select
        Return True
    End Function

    Private Function MhcSearchErrorText(page As IMhcPage) As String
        Dim xPaths As New List(Of String) From {
            "//*[@id='content']/p[1]",
            "//*[@id='content']/div/p[1]",
            "//*[@id='content']/p[2]",
            "//*[@id='content']/div/p[2]",
            "/html/body/table/tbody/tr[2]/td/table/tbody/tr/td[2]/p[2]",
            "/html/body/table/tbody/tr[2]/td/table/tbody/tr/td[2]/div[2]/p[2]",
            "/html/body/table/tbody/tr[2]/td[2]/p[2]",
            "/html/body/table/tbody/tr[2]/td[2]/p[1]",
            "/html/body/table/tbody/tr[2]/td[2]/div[2]/p[1]"}
        For Each xPath In xPaths
            Dim err As String = page.TextOf("xpath", xPath).RemoveWhiteSpace
            If String.IsNullOrWhiteSpace(err) Then Continue For
            Select Case True
                Case err.Contains("Please search with full NRIC/MemberID") : Return err
                Case err.Contains("not eligible") : Return err
                Case err.Contains("not found") : Return err
                Case err.Contains("Member benefit not") : Return err
            End Select
        Next
        Return ""
    End Function

    Private Function TryMoveByPortalText(claim As ManagedCareClaim, text As String) As Boolean
        Dim note = If(text, "")
        Dim target = ""
        If note.Contains("PHI system") Then
            target = "01I"
        ElseIf note.Contains("PCPCare") Then
            target = "01B"
        ElseIf note.Contains("QBE Primary Care") Then
            target = "01E"
        ElseIf note.Contains("MHC Medical Network") Then
            target = "01A"
        ElseIf note.Contains("Singlife Global 8") Then
            target = "01C"
        ElseIf note.Contains("aiaclinic") Then
            target = "01G"
        End If
        If target = "" OrElse _keepClaim Then Return False
        claim.MoveScheme(target)
        Return True
    End Function

    Private Function MhcPatientTableHasRows(page As IMhcPage) As Boolean
        Dim rows = page.Rows("header", "Patient ID")
        Return rows.Skip(1).Any(Function(r) r.Length > 0)
    End Function

    Private Shared Function MhcKind(kind As AspenChrome.iType) As String
        Select Case kind
            Case AspenChrome.iType.ID : Return "id"
            Case AspenChrome.iType.XPath : Return "xpath"
            Case AspenChrome.iType.ClassName : Return "class"
            Case AspenChrome.iType.LinkText : Return "link"
            Case Else : Return "name"
        End Select
    End Function

    Private Function FailSelect(claim As ManagedCareClaim, reason As String) As MHCSelectPatientResult
        If Not _keepClaim Then claim.MarkClaimFailed("SelectPatient FAIL - " & reason)
        Return MHCSelectPatientResult.Fail
    End Function

    Private Function MhcPageParagraph(page As IMhcPage) As String
        Dim xPaths As New List(Of String) From {
            "//*[@id='content']/p[1]",
            "//*[@id='content']/div/p[1]",
            "//*[@id='content']/p[2]",
            "//*[@id='content']/div/p[2]",
            "/html/body/table/tbody/tr[2]/td/table/tbody/tr/td[2]/p[2]",
            "/html/body/table/tbody/tr[2]/td/table/tbody/tr/td[2]/div[2]/p[2]",
            "/html/body/table/tbody/tr[2]/td[2]/p[2]",
            "/html/body/table/tbody/tr[2]/td[2]/p[1]",
            "/html/body/table/tbody/tr[2]/td[2]/div[2]/p[1]"}
        For Each xPath In xPaths
            Dim err As String = page.TextOf("xpath", xPath).RemoveWhiteSpace
            If Not String.IsNullOrWhiteSpace(err) Then Return ClipNote(err)
        Next
        Return ""
    End Function

    Private Shared Function ParseMhcDate(text As String, ByRef parsed As Date) As Boolean
        Dim formats = {"dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "d/M/yy"}
        Return Date.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, parsed)
    End Function

    Private Shared Function CoverNote(visit As Date, startText As String, endText As String) As String
        Dim startShown = If(String.IsNullOrWhiteSpace(startText), "blank", startText.Trim())
        Dim endShown = If(String.IsNullOrWhiteSpace(endText), "blank", endText.Trim())
        Return "visit " & visit.ToString("dd/MM/yyyy") & " outside " & startShown & "-" & endShown
    End Function

    Private Shared Function ClipNote(text As String) As String
        Dim flat = If(text, "").Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        Do While flat.Contains("  ")
            flat = flat.Replace("  ", " ")
        Loop
        If flat.Length > 240 Then flat = flat.Substring(0, 240)
        Return flat
    End Function

    Private Function SelectPatientSchemeNew(page As IMhcPage, claim As ManagedCareClaim, search As SearchType, commit As Boolean, ByRef failReason As String) As MHCSelectPatientResult
        Dim tableRows = page.Rows("header", "Patient ID")
        If tableRows.Count = 0 Then Return SoftSelect(claim, "no patient table", commit, failReason)

        If claim.CompanyName IsNot Nothing AndAlso claim.CompanyName.Contains("(EHS)") Then
            FailSelect(claim, "EHS company, patient list skipped")
            Return MHCSelectPatientResult.FailHard
        End If

        Dim upperHeaders As List(Of String) = tableRows(0).Select(Function(h) If(h, "").Trim().ToUpperInvariant()).ToList()

        Dim colPatientID As Integer = upperHeaders.IndexOf("PATIENT ID")
        Dim colPatientName As Integer = upperHeaders.IndexOf("PATIENT NAME")
        Dim colCompanyName As Integer = upperHeaders.IndexOf("COMPANY NAME")
        Dim colStartDate As Integer = FindColumnIndex(upperHeaders, "Start Date", "Start Dat", "Start")
        Dim colTermDate As Integer = FindColumnIndex(upperHeaders, "Term. Date", "Term Date", "Termination Date", "Term")

        If colPatientID = -1 OrElse
            colPatientName = -1 OrElse
            colCompanyName = -1 OrElse
            colStartDate = -1 Then
            Throw New Exception("Required columns not found in patient list table")
        End If

        Dim visitDateParsed As Date = claim.VisitDate

        Dim candidates As New List(Of Integer)
        Dim memberCover As New List(Of Integer)
        Dim seen As Integer = 0
        Dim outsideNotes As New List(Of String)
        Dim unreadableNotes As New List(Of String)

        For i = 1 To tableRows.Count - 1
            Dim cells = tableRows(i)
            If cells.Length = 0 Then Continue For
            seen += 1

            Dim ptID As String = CellText(cells, colPatientID)
            Dim ptName As String = CellText(cells, colPatientName)

            Dim idMatches As Boolean = ptID.ToUpper() = claim.NRIC.ToUpper() OrElse
                                       ptID.ToUpper() = claim.MemberID.ToUpper()
            Dim nameMatches As Boolean = ptName.ToUpper() = claim.PatientName.ToUpper() OrElse FuzzyMatch(ptName, claim.PatientName)
            Dim strict = idMatches OrElse nameMatches
            Dim near = search = SearchType.MemberID AndAlso NearNameMatch(ptName, claim.PatientName)
            If Not strict AndAlso search <> SearchType.MemberID Then Continue For

            If strict AndAlso claim.Scheme = "01I" AndAlso ptID.ToUpper() <> claim.MemberID.ToUpper() Then
                claim.Remarks = $"MemberID In Portal : {ptID}"
                claim.SaveRemarks()
            End If

            Dim startText As String = CellText(cells, colStartDate)
            Dim endText As String = CellText(cells, colTermDate)
            Dim startDate As Date
            Dim endDate As Date
            Dim startBlank = startText = ""
            Dim endBlank = endText = ""
            Dim startParsed = startBlank OrElse ParseMhcDate(startText, startDate)
            Dim endParsed = endBlank OrElse ParseMhcDate(endText, endDate)
            Dim note = CoverNote(visitDateParsed, startText, endText)

            Dim afterEnd = endParsed AndAlso Not endBlank AndAlso visitDateParsed.Date > endDate.Date
            Dim beforeStart = startParsed AndAlso Not startBlank AndAlso visitDateParsed.Date < startDate.Date
            If afterEnd OrElse beforeStart Then
                If strict OrElse near Then outsideNotes.Add(note)
                Continue For
            End If
            If Not startParsed OrElse Not endParsed Then
                If strict OrElse near Then unreadableNotes.Add(note)
                Continue For
            End If

            If search = SearchType.MemberID Then memberCover.Add(i)
            If strict Then candidates.Add(i)
        Next

        If candidates.Count = 0 AndAlso memberCover.Count = 1 Then
            Dim onlyName = CellText(tableRows(memberCover(0)), colPatientName)
            If NearNameMatch(onlyName, claim.PatientName) Then candidates.Add(memberCover(0))
        End If

        If candidates.Count = 0 Then
            If outsideNotes.Count > 0 Then Return SoftSelect(claim, "patient found, visit outside cover (" & outsideNotes.Count.ToString() & "): " & ClipNote(String.Join("; ", outsideNotes)), commit, failReason)
            If unreadableNotes.Count > 0 Then Return SoftSelect(claim, "patient found, cover date unreadable (" & unreadableNotes.Count.ToString() & "): " & ClipNote(String.Join("; ", unreadableNotes)), commit, failReason)
            If seen = 0 Then
                Dim pageNote = MhcPageParagraph(page)
                If pageNote = "" Then pageNote = ClipNote(String.Join(" ", tableRows.SelectMany(Function(r) r)))
                If pageNote = "" Then pageNote = "patient table empty"
                Return SoftSelect(claim, pageNote, commit, failReason)
            End If
            Return SoftSelect(claim, "no patient match (" & seen.ToString() & " rows)", commit, failReason)
        End If

        Dim rowToClick As Integer

        If candidates.Count = 1 Then
            rowToClick = candidates(0)
        Else
            Dim exactCompanyMatches = candidates.Where(Function(r)
                                                           Dim coy As String = CellText(tableRows(r), colCompanyName)
                                                           Return coy.Equals(claim.CompanyName.Trim, StringComparison.OrdinalIgnoreCase)
                                                       End Function).ToList()

            If exactCompanyMatches.Count >= 1 Then
                rowToClick = exactCompanyMatches(0)
            Else
                rowToClick = candidates(0)
            End If
        End If

        Dim portalId As String = CellText(tableRows(rowToClick), colPatientID)
        If search = SearchType.NRIC AndAlso portalId <> "" AndAlso Not SameId(portalId, claim.MemberID) Then
            SavePortalMemberID(claim, portalId)
        End If
        If Not page.ClickRow("header", "Patient ID", rowToClick - 1, colPatientName) Then
            FailSelect(claim, "patient row has no name link")
            Return MHCSelectPatientResult.FailHard
        End If
        If LeaveForCsrf(page, claim) Then Return MHCSelectPatientResult.Fail

        Dim alert As String = page.AcceptDialog()
        Dim error2 As String = page.TextOf("class", "errorText2")

        If alert = "" AndAlso error2 = "" Then
            Return MHCSelectPatientResult.Success
        Else
            If alert.Contains("Please note that the member benefit only cover") Then
                Dim limitdate As Date = CDate(alert.RegexFirstCapGrp("till (\d{2}\/\d{2}\/\d{4})"))
                If visitDateParsed > limitdate Then
                    FailSelect(claim, alert.Trim())
                    Return MHCSelectPatientResult.FailHard
                Else
                    Return MHCSelectPatientResult.Success
                End If
            ElseIf alert.Contains("QR") Then
                Return MHCSelectPatientResult.Success
            ElseIf TryMoveByPortalText(claim, alert & " " & error2) Then
                Return MHCSelectPatientResult.ChangeScheme
            End If

            FailSelect(claim, (alert & " " & error2).Trim())
            Return MHCSelectPatientResult.FailHard
        End If
    End Function

    Private Function SoftSelect(claim As ManagedCareClaim, reason As String, commit As Boolean, ByRef failReason As String) As MHCSelectPatientResult
        failReason = reason
        If commit Then Return FailSelect(claim, reason)
        Return MHCSelectPatientResult.Fail
    End Function

    Private Shared Function SameId(a As String, b As String) As Boolean
        Return String.Equals(If(a, "").Trim(), If(b, "").Trim(), StringComparison.OrdinalIgnoreCase)
    End Function

    Private Sub SavePortalMemberID(claim As ManagedCareClaim, portalId As String)
        claim.MemberID = portalId
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("
                UPDATE med.Customer_ManagedCare
                SET MemberID = @MemberID
                WHERE CustomerULID = @CustomerULID AND ManagedCareNumber = @ManagedCareNumber", cn)
                cm.Parameters.AddWithValue("@MemberID", portalId)
                cm.Parameters.AddWithValue("@CustomerULID", claim.CustomerULID)
                cm.Parameters.AddWithValue("@ManagedCareNumber", claim.Scheme)
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
        claim.Save()
    End Sub

#End Region

#Region "Fill Claim"

    Private Function FillMhcClaimInternal(page As IMhcPage, claim As ManagedCareClaim) As Integer
        claim.Watch?.CheckAbort()
        If claim.Watch Is Nothing Then Sleep(10) Else Sleep(1)
        page.AcceptDialog()
        page.AcceptDialog()
        If LeaveForCsrf(page, claim) Then Return 0
        If LeaveForReset(page, claim) Then Return 0

        Dim claimable = claim.InvoiceItemEntries.
            Where(Function(x) Not unclaimableItemIDs.Contains(x.ItemID) AndAlso x.CorpClaimable).ToList()

        Dim drugs = claimable.Where(Function(x) x.ItemType = ItemType.Medication AndAlso x.DrugMHC IsNot Nothing).ToList()
        Dim procs = claimable.Where(Function(x) (x.ItemType = ItemType.Procedure Or x.ItemType = ItemType.Investigation) AndAlso x.ProcMHC IsNot Nothing).ToList()
        Dim consultOnly = MhcConsultOnly(page)

        If Not consultOnly Then
            Dim checked = claimable.Where(Function(x) x.ItemType <> ItemType.Procedure AndAlso x.ItemType <> ItemType.Investigation).ToList()
            Dim missing = ProcessMhcMissingItems(checked)
            If missing <> "" Then
                TrialLog(claim, "missing items " & missing.Replace(vbCrLf, " | "))
                claim.MarkClaimFailed(missing)
                Return 0
            End If
        End If

        If claim.Visit.VisitDiagnoses Is Nothing OrElse claim.Visit.VisitDiagnoses.Count = 0 Then
            TrialLog(claim, "no diagnoses")
            claim.MarkClaimFailed("No Diagnoses Selected in Julius")
            Return 0
        End If

        If page.Read("name", "totalClaim") Is Nothing Then
            TrialLog(claim, "totalClaim missing")
            claim.MarkClaimFailed("totalClaim field missing")
            Return 0
        End If

        Dim standardClaimAmount As Decimal = ReadMhcAmount(page, "totalClaim")

        Dim hasNonStandard, hasStandard, subTypeHidden As Boolean
        CheckMhcStandardNonStandard(page, hasStandard, hasNonStandard, subTypeHidden)

        FillMhcVisitDateAndMc(page, claim)
        If LeaveForCsrf(page, claim) Then Return 0
        If LeaveForReset(page, claim) Then Return 0
        FillMhcDiagnosis(page, claim)

        Try
            TrialLog(claim, "standard " & standardClaimAmount.ToString("0.00") & " subType " & page.Read("name", "subType") & " procedures " & procs.Count.ToString() & " drugs " & drugs.Count.ToString() & " consultOnly " & consultOnly.ToString() & " nonStandard " & hasNonStandard.ToString() & " hiddenSubtype " & subTypeHidden.ToString())
            If consultOnly Then
                LogMhcProcedureDecision(claim, "skip-consult", procs, drugs, "consult-only")
                TrialLog(claim, "consult only, surcharge not attempted")
                If hasStandard AndAlso Not subTypeHidden Then page.Choose("name", "subType", "1")
            ElseIf hasNonStandard Or subTypeHidden Then
                If subTypeHidden Then
                    LogMhcProcedureDecision(claim, "skip-notable", procs, drugs, "hidden-subtype")
                    TrialLog(claim, "hidden subtype, procedures not attempted")
                Else
                    Dim choseNonStandard = page.Choose("name", "subType", "2")
                    TrialLog(claim, "choose non-standard " & choseNonStandard.ToString() & " subType " & page.Read("name", "subType"))
                    If LeaveForCsrf(page, claim) Then Return 0

                    If WatchStop(claim, "Procedures") Then Return 3
                    Dim procedureTable = page.Has("id", "procedureTable", 5)
                    TrialLog(claim, "procedureTable after non-standard " & procedureTable.ToString())
                    If procedureTable Then
                        Dim procedureItems = claimable.Where(Function(x) x.ItemType = ItemType.Procedure Or x.ItemType = ItemType.Investigation).ToList()
                        Dim missingProcs = ProcessMhcMissingItems(procedureItems)
                        If missingProcs <> "" Then
                            TrialLog(claim, "missing procedures " & missingProcs.Replace(vbCrLf, " | "))
                            claim.MarkClaimFailed(missingProcs)
                            Return 0
                        End If
                        LogMhcProcedureDecision(claim, "enter", procs, drugs, "procedure-table")
                        If LeaveForCsrf(page, claim) Then Return 0
                        Dim procedureProblems = MhcDoProcedures(page, claim, drugs, procs)
                        If Not String.IsNullOrEmpty(procedureProblems) Then
                            TrialLog(claim, "procedure result " & procedureProblems.Replace(vbCrLf, " | "))
                            claim.MarkClaimFailed(procedureProblems)
                            Return 0
                        End If
                    Else
                        LogMhcProcedureDecision(claim, "skip-notable", procs, drugs, "no-procedure-table")
                        TrialLog(claim, "no procedure table, surcharge not attempted")
                    End If
                End If

                If WatchStop(claim, "Drugs") Then Return 3
                If LeaveForCsrf(page, claim) Then Return 0
                Dim drugProblems = MhcDoDrugs(page, claim, drugs)

                Dim isIgnored = drugProblems.ToUpper.Contains("LEFTOSE") OrElse drugProblems.ToUpper.Contains("NEUROFORTE")
                If Not String.IsNullOrEmpty(drugProblems) Then
                    TrialLog(claim, "drug result " & If(isIgnored, "ignored ", "") & drugProblems.Replace(vbCrLf, " | "))
                End If
                If Not String.IsNullOrEmpty(drugProblems) AndAlso Not isIgnored Then
                    claim.MarkClaimFailed(drugProblems)
                    Return 0
                End If
            Else
                LogMhcProcedureDecision(claim, "skip-std", procs, drugs, "standard")
                TrialLog(claim, "non-standard not offered, surcharge not attempted")
                If WatchStop(claim, "Procedures") OrElse WatchStop(claim, "Drugs") Then Return 3
            End If

            Dim switchedToStandard = False
            claim.Amount = ReadMhcAmount(page, "totalClaim")
            Dim need = standardClaimAmount + 3
            If claim.Amount < need Then
                If Not subTypeHidden Then
                    Dim choseStandard = page.Choose("name", "subType", "1")
                    switchedToStandard = True
                    TrialLog(claim, "below 3 choose standard " & choseStandard.ToString() & " subType " & page.Read("name", "subType") & " total " & claim.Amount.GetValueOrDefault().ToString("0.00") & " standard " & standardClaimAmount.ToString("0.00") & " need " & need.ToString("0.00"))
                    If LeaveForCsrf(page, claim) Then Return 0
                Else
                    TrialLog(claim, "below 3 subtype hidden total " & claim.Amount.GetValueOrDefault().ToString("0.00") & " standard " & standardClaimAmount.ToString("0.00") & " need " & need.ToString("0.00"))
                End If
                page.Click("name", "acknowledge", True)
                Sleep(10)
            Else
                TrialLog(claim, "keep non-standard total " & claim.Amount.GetValueOrDefault().ToString("0.00") & " standard " & standardClaimAmount.ToString("0.00") & " need " & need.ToString("0.00") & " subType " & page.Read("name", "subType"))
            End If

            claim.Amount = ReadMhcAmount(page, "totalClaim")

            If page.Has("name", "paLastTreatment") Then
                page.Choose("name", "paLastTreatment", "Y")
            Else
                TrialLog(claim, "paLastTreatment absent")
            End If
            If page.Has("name", "paCondImproved") Then
                page.Choose("name", "paCondImproved", "Y")
            Else
                TrialLog(claim, "paCondImproved absent")
            End If

            If WatchStop(claim, "Submit") Then Return 3
            If LeaveForCsrf(page, claim) Then Return 0
            Dim computeWatch = Diagnostics.Stopwatch.StartNew()
            TrialLog(claim, "compute click")
            Dim computed = page.Click("name", "ComputeAction", True)
            TrialLog(claim, "compute click " & computed.ToString() & " " & computeWatch.ElapsedMilliseconds.ToString() & "ms " & LogUrl(page.Url()))
            If claim.Trial OrElse claim.BeforeSubmit IsNot Nothing OrElse Not String.IsNullOrWhiteSpace(claim.TrialName) Then
                LogTrialProcedureCompare(page, claim, procs, drugs, switchedToStandard, standardClaimAmount, claim.Amount)
            End If
            If claim.Trial Then Return 3
            If claim.BeforeSubmit IsNot Nothing AndAlso Not claim.BeforeSubmit.Invoke() Then Return 3
            Dim err = MhcSubmitClaim(page, claim)
            TrialLog(claim, "submit result " & OneLogLine(err))

            If err.Contains("employee visit added") OrElse err.Contains("Same day duplicate") Then
                Dim vn As String = GetMhcVisitNumber(page, claim)
                If Not String.IsNullOrWhiteSpace(vn) Then claim.TPAID = vn
                If consultOnly Then
                    claim.Remarks = ConsultOnlyRemark(claim)
                    claim.SaveRemarks()
                End If
                Return 1
            End If

            TrialLog(claim, "submit " & err)
            claim.MarkClaimFailed(err)
            Return 0

        Catch ex As ClaimWatchHalted
            Throw
        Catch ex As Exception
            TrialLog(claim, "fill error " & ex.Message)
            claim.MarkClaimFailed(ex.Message)
            NoteMhc(claim, "FillMhcClaim", ex)
            Return 0
        End Try
    End Function

    Private Function MhcConsultOnly(portal As IMhcPage) As Boolean
        Dim source As String = ""
        Try
            source = portal.PageSource()
        Catch
        End Try
        Return source.IndexOf("GP: ONLY CONSULTATION IS COVERED", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Function ConsultOnlyRemark(claim As ManagedCareClaim) As String
        Dim parts = claim.InvoiceItemEntries.
            Where(Function(x) Not x.Inactive.HasValue OrElse Not x.Inactive.Value).
            Select(Function(x) (If(x.ItemName, "")).Trim() & " x " & QtyText(x.Quantity))
        Return "Consult Claimed Only : " & String.Join("; ", parts)
    End Function

    Private Shared Function QtyText(qty As Decimal?) As String
        If Not qty.HasValue Then Return "0"
        Return qty.Value.ToString("0.##", CultureInfo.InvariantCulture)
    End Function

    Private Sub TrialLog(claim As ManagedCareClaim, message As String)
        If claim Is Nothing Then Return
        Dim named = Not String.IsNullOrWhiteSpace(claim.TrialName)
        Dim stepped = claim.BeforeSubmit IsNot Nothing
        If Not claim.Trial AndAlso Not stepped AndAlso Not named Then Return
        Dim name = If(named, claim.TrialName, If(stepped, "TrialPw", "Trial"))
        Dim tag = name & " "
        Logger.Log(If(claim.Scheme, "01"), claim.StoreID, tag & claim.ID.ToString() & " " & message)
    End Sub

    Private Sub LogTrialProcedureCompare(page As IMhcPage, claim As ManagedCareClaim, procs As List(Of InvoiceItemEntry), drugs As List(Of InvoiceItemEntry), switchedToStandard As Boolean, standardAmount As Decimal, totalAmount As Decimal)
        Dim expected As New List(Of String)
        If drugs.Any(Function(d) d.ItemName IsNot Nothing AndAlso d.ItemName.Length >= 3 AndAlso d.ItemName.Substring(0, 3) = "Inj") Then expected.Add("INJECTION")
        If claim.Scheme <> "01E" Then
            If IsPubHol(claim.VisitDate) Then
                expected.Add("PUBLIC HOLIDAY SURCHARGE")
            ElseIf IsWeekend(claim.VisitDate) Then
                expected.Add("WEEKEND SURCHARGE")
            ElseIf MhcIsLate(claim) Then
                expected.Add("LATE SURCHARGE")
            End If
        End If
        For Each proc In procs
            expected.Add(proc.ItemCode & " " & proc.ProcMHC.ProcName)
        Next
        Dim filled = MhcFilledProcedureNames(page)
        TrialLog(claim, "expect " & If(expected.Count = 0, "(none)", String.Join(" | ", expected)))
        TrialLog(claim, "filled " & If(filled.Count = 0, "(none)", String.Join(" | ", filled)))
        Dim absent = expected.Where(Function(item) Not FilledCovers(filled, item)).ToList()
        Dim absentText = If(absent.Count = 0, "(none)", String.Join(" | ", absent))
        TrialLog(claim, "standard-switch " & If(switchedToStandard, "yes", "no") &
                 " total " & totalAmount.ToString("0.00") &
                 " standard " & standardAmount.ToString("0.00") &
                 " absent " & absentText)
    End Sub

    Private Function FilledCovers(filled As List(Of String), expected As String) As Boolean
        Dim blob = String.Join(" ", filled).ToUpperInvariant()
        Dim item = If(expected, "").ToUpperInvariant()
        If item.Contains("WEEKEND") Then Return blob.Contains("WEEKEND")
        If item.Contains("PUBLIC HOLIDAY") Then Return blob.Contains("PUBLIC HOLIDAY")
        If item.Contains("LATE") Then Return blob.Contains("AFTER HOURS")
        If item = "INJECTION" Then Return blob.Contains("INJECTION")
        Dim name = item
        Dim space = item.IndexOf(" ")
        If space > 0 Then name = item.Substring(space + 1)
        Return name <> "" AndAlso blob.Contains(name)
    End Function

    Private Function MhcFilledProcedureNames(page As IMhcPage) As List(Of String)
        Sleep(5)
        Dim names As New List(Of String)
        For row = 2 To 13
            Dim xp = "//*[@id='procedureTable']/tbody/tr[" & row.ToString() & "]"
            Dim value = page.Read("xpath", xp, "name", "procedure_procedureName")
            If String.IsNullOrWhiteSpace(value) Then value = page.Read("name", "procedure_procedureName[" & (row - 2).ToString() & "]")
            If String.IsNullOrWhiteSpace(value) Then Continue For
            Dim trimmed = value.Trim()
            If trimmed <> "" AndAlso Not names.Contains(trimmed) Then names.Add(trimmed)
        Next
        If names.Count = 0 Then
            Dim bare = page.Read("name", "procedure_procedureName")
            If Not String.IsNullOrWhiteSpace(bare) Then names.Add(bare.Trim())
        End If
        Return names
    End Function

    Private Function MhcIsLate(claim As ManagedCareClaim) As Boolean
        If claim Is Nothing OrElse claim.Visit Is Nothing Then Return False
        Return IsLateHours(claim.Visit.DateCreated)
    End Function

    Private Function WatchStop(claim As ManagedCareClaim, stage As String) As Boolean
        If claim Is Nothing OrElse claim.Watch Is Nothing Then Return False
        Return claim.Watch.Hold(stage)
    End Function

    Private Function MhcDoProcedures(page As IMhcPage, claim As ManagedCareClaim, drugs As List(Of InvoiceItemEntry), procs As List(Of InvoiceItemEntry)) As String
        Dim rowIndex As Integer = 1
        Dim listResults As New List(Of String)

        If MhcCsrfPage(page) Then Return "csrf detected"
        If drugs.Any(Function(d) d.ItemName.Length >= 3 AndAlso d.ItemName.Substring(0, 3) = "Inj") Then
            Dim added = MhcAddProcedure(page, claim, rowIndex, "XXX_INJ")
            TrialLog(claim, "procedure XXX_INJ " & If(String.IsNullOrEmpty(added), "ok", added))
            listResults.Add(added)
        End If
        If MhcCsrfPage(page) Then Return "csrf detected"

        Dim surcharge = ""
        If claim.Scheme <> "01E" Then
            If IsPubHol(claim.VisitDate) Then
                surcharge = "XXX_PHOL"
            ElseIf IsWeekend(claim.VisitDate) Then
                surcharge = "XXX_WKND"
            ElseIf MhcIsLate(claim) Then
                surcharge = "XXX_LATE"
            End If
        End If
        If surcharge <> "" Then
            Dim added = MhcAddProcedure(page, claim, rowIndex, surcharge)
            TrialLog(claim, "procedure " & surcharge & " " & If(String.IsNullOrEmpty(added), "ok", added))
            listResults.Add(added)
        Else
            TrialLog(claim, "surcharge none")
        End If
        If MhcCsrfPage(page) Then Return "csrf detected"

        For Each proc In procs
            claim.Watch?.CheckAbort()
            If MhcCsrfPage(page) Then Return "csrf detected"
            Dim added = MhcAddProcedure(page, claim, rowIndex, proc.ProcMHC.ProcName)
            TrialLog(claim, "procedure " & proc.ItemCode & " " & proc.ProcMHC.ProcName & " " & If(String.IsNullOrEmpty(added), "ok", added))
            listResults.Add(added)
        Next

        Return String.Join(vbCrLf, listResults.Where(Function(e) Not String.IsNullOrEmpty(e)))
    End Function

    ' Adds mapped procedure and drug rows. The visit subtype and the $3 rule stay in FillMhcClaimInternal.
    Friend Function PlayAddLines(page As IMhcPage, claim As ManagedCareClaim, includeProcedures As Boolean) As String
        Dim claimable = claim.InvoiceItemEntries.
            Where(Function(x) x IsNot Nothing AndAlso x.Item IsNot Nothing AndAlso
                              Not unclaimableItemIDs.Contains(x.ItemID) AndAlso x.CorpClaimable()).ToList()
        Dim drugs = claimable.Where(Function(x) x.ItemType = ItemType.Medication AndAlso x.DrugMHC() IsNot Nothing).ToList()
        Dim procs = claimable.Where(Function(x) (x.ItemType = ItemType.Procedure OrElse x.ItemType = ItemType.Investigation) AndAlso x.ProcMHC() IsNot Nothing).ToList()
        If includeProcedures Then
            Dim missingProcs = ProcessMhcMissingItems(claimable.Where(Function(x) x.ItemType = ItemType.Procedure OrElse x.ItemType = ItemType.Investigation).ToList())
            If missingProcs <> "" Then Return missingProcs
            Dim procedureProblems = MhcDoProcedures(page, claim, drugs, procs)
            If Not String.IsNullOrEmpty(procedureProblems) Then Return procedureProblems
        End If
        Dim drugProblems = MhcDoDrugs(page, claim, drugs)
        Dim ignored = drugProblems.ToUpper().Contains("LEFTOSE") OrElse drugProblems.ToUpper().Contains("NEUROFORTE")
        If Not String.IsNullOrEmpty(drugProblems) AndAlso Not ignored Then Return drugProblems
        Return ""
    End Function

    Friend Function MissingDrugMaps(claim As ManagedCareClaim) As String
        Dim claimable = claim.InvoiceItemEntries.
            Where(Function(x) x IsNot Nothing AndAlso x.Item IsNot Nothing AndAlso
                              Not unclaimableItemIDs.Contains(x.ItemID) AndAlso x.CorpClaimable() AndAlso
                              x.ItemType <> ItemType.Procedure AndAlso x.ItemType <> ItemType.Investigation).ToList()
        Return ProcessMhcMissingItems(claimable)
    End Function

    Friend Function MoveSchemeFromPage(claim As ManagedCareClaim, text As String) As Boolean
        Return TryMoveByPortalText(claim, text)
    End Function

    Friend Function CaptureVisitNumber(page As IMhcPage, claim As ManagedCareClaim) As String
        Return GetMhcVisitNumber(page, claim)
    End Function

    Friend Function ConsultOnlyNote(claim As ManagedCareClaim) As String
        Return ConsultOnlyRemark(claim)
    End Function

    Private Function MhcAddProcedure(page As IMhcPage, claim As ManagedCareClaim, ByRef rowIndex As Integer, name As String) As String
        Dim listToSearch As New List(Of String)
        If name.Length >= 3 AndAlso name.Left(3) = "XXX" Then
            listToSearch.AddRange(MhcProcedureNames(name))
            If listToSearch.Count = 0 Then Return $"MHC_AddProcedure - no substitute for {name}"
        Else
            listToSearch.Add(name)
            For Each extra In MhcProcedureNames(name)
                If Not listToSearch.Contains(extra) Then listToSearch.Add(extra)
            Next
        End If

        ' Temporary TrialPW test: open the catalogue popup first. CLAIM and TrialSL still probe.
        If String.Equals(If(claim.TrialName, ""), "TrialPw", StringComparison.OrdinalIgnoreCase) Then
            Return MhcAddProcedureByPopup(page, rowIndex, If(listToSearch.Count = 0, name, listToSearch(0)), listToSearch, False)
        End If

        Dim rowAlreadyAdded As Boolean = False
        For Each searchString In listToSearch
            Dim payload As JObject = ProbeMhcProcedure(page, searchString, rowIndex)
            If payload Is Nothing Then
                payload = New JObject()
                payload("note") = "no result"
            End If
            payload("searchName") = searchString
            Debug.WriteLine("MHC procedure probe: " & ProbeText(payload, "note") & " " & ProbeText(payload, "code") & " | " & ProbeText(payload, "name") & " | " & ProbeText(payload, "maxUnitPrice") & " hits " & ProbeText(payload, "hitCount"))
            Dim wrote As Boolean = False
            If MhcCanWriteProcedure(payload) Then wrote = MhcWriteProbedProcedure(page, payload, rowIndex, rowAlreadyAdded)
            payload("path") = If(wrote, "write", "fallback")
            SaveMhcProcedureProbe(claim, payload)
            If wrote Then
                rowIndex += 1
                Return ""
            End If
        Next

        Return MhcAddProcedureByPopup(page, rowIndex, If(listToSearch.Count = 0, name, listToSearch(0)), listToSearch, rowAlreadyAdded)
    End Function

    Private Function MhcProcedureNames(procName As String) As List(Of String)
        Dim names As New List(Of String)
        If String.IsNullOrWhiteSpace(procName) Then Return names
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("
                    SELECT AlternateName
                    FROM mnc.MHCAlternateProcedure
                    WHERE Inactive = 0 AND ProcName = @ProcName
                    ORDER BY Sort, Id", cn)
                cm.Parameters.AddWithValue("@ProcName", procName.Trim())
                cn.Open()
                Using dr = cm.ExecuteReader()
                    While dr.Read()
                        If dr.IsDBNull(0) Then Continue While
                        Dim found = dr.GetString(0).Trim()
                        If found <> "" Then names.Add(found)
                    End While
                End Using
            End Using
        End Using
        Return names
    End Function

    Private Function MhcCanWriteProcedure(o As JObject) As Boolean
        If ProbeText(o, "note") <> "one" Then Return False
        If ProbeText(o, "code") = "" OrElse ProbeText(o, "name") = "" Then Return False
        Dim maxPrice As Decimal
        Return Decimal.TryParse(ProbeText(o, "maxUnitPrice"), NumberStyles.Any, CultureInfo.InvariantCulture, maxPrice) AndAlso maxPrice > 0
    End Function

    Private Function MhcWriteProbedProcedure(page As IMhcPage, o As JObject, rowIndex As Integer, ByRef rowAlreadyAdded As Boolean) As Boolean
        Try
            If rowIndex > 1 AndAlso Not rowAlreadyAdded Then
                If Not page.ClickJs("xpath", "//*[@id='procedureSeparator']/td/input[1]") Then Return False
                rowAlreadyAdded = True
            End If

            Dim xpRow As String = $"//*[@id='procedureTable']/tbody/tr[{rowIndex + 1}]"
            Dim row As IWebElement = page.Find("xpath", xpRow)
            If row Is Nothing Then Return False

            Dim amountB4 As String = ProbeText(o, "maxUnitPrice")
            If ProbeText(o, "setPrice") = "N" Then
                Dim maxPrice As Decimal
                If Not Decimal.TryParse(amountB4, NumberStyles.Any, CultureInfo.InvariantCulture, maxPrice) OrElse maxPrice <= 0 Then Return False
                amountB4 = maxPrice.ToString(CultureInfo.InvariantCulture)
            End If

            Dim script As String =
                "var row = arguments[0];" &
                "if (!row || !row.getElementsByTagName) return false;" &
                "function setField(name, value, readOnly) {" &
                "  var inputs = row.getElementsByTagName('input');" &
                "  for (var i = 0; i < inputs.length; i++) {" &
                "    var n = inputs[i].name || '';" &
                "    if (n === name || n.indexOf(name + '[') === 0) {" &
                "      if (readOnly === false) inputs[i].readOnly = false;" &
                "      inputs[i].value = value == null ? '' : String(value);" &
                "      if (readOnly === true) inputs[i].readOnly = true;" &
                "      inputs[i].dispatchEvent(new Event('change', {bubbles:true}));" &
                "      return true;" &
                "    }" &
                "  }" &
                "  return false;" &
                "}" &
                "var values = arguments;" &
                "var required = ['procedure_procedureCode','procedure_procedureName','procedure_amount','procedure_isProcedure','procedure_maxUnitPrice','procedure_amountB4Copay'];" &
                "var requiredValues = [values[1], values[2], values[3], values[4], values[5], values[6]];" &
                "for (var r = 0; r < required.length; r++) { if (!setField(required[r], requiredValues[r], required[r] === 'procedure_amountB4Copay' ? values[10] === 'Y' : false)) return false; }" &
                "setField('procedure_isDelivery', values[7]);" &
                "setField('procedure_procLimitCopayment', values[8]);" &
                "setField('procedure_procLimitCopaymentType', values[9]);" &
                "try { if (typeof doProcedureAmountChange === 'function') doProcedureAmountChange(values[11]); } catch (e) {}" &
                "try { if (typeof updateProcedureTotal === 'function') updateProcedureTotal(); } catch (e) {}" &
                "return true;"

            Dim wrote = page.Run(
                script,
                row,
                ProbeText(o, "code"),
                ProbeText(o, "name"),
                "0",
                ProbeText(o, "isProcedure"),
                ProbeText(o, "maxUnitPrice"),
                amountB4,
                ProbeText(o, "isDelivery"),
                If(ProbeText(o, "copay") = "", "0", ProbeText(o, "copay")),
                If(ProbeText(o, "copayType") = "", "$", ProbeText(o, "copayType")),
                ProbeText(o, "setPrice"),
                rowIndex)

            Return wrote IsNot Nothing AndAlso CBool(wrote)
        Catch ex As Exception
            Debug.WriteLine("MHC procedure write ERR " & ex.Message)
            NoteMhc(Nothing, "MhcWriteProbedProcedure", ex)
            Return False
        End Try
    End Function

    Private Function MhcAddProcedureByPopup(page As IMhcPage, ByRef rowIndex As Integer, nameToSearch As String, listToSearch As List(Of String), rowAlreadyAdded As Boolean) As String
        If rowIndex > 1 AndAlso Not rowAlreadyAdded Then page.Click("xpath", "//*[@id='procedureSeparator']/td/input[1]")

        Sleep(1)
        If Not page.OpenSearchTab($"//input[contains(@onclick,'doSelectMasterProcedure({rowIndex})')]") Then
            Return $"MHC_AddProcedure - Failed to find {String.Join("; ", listToSearch)}"
        End If
        Sleep(6)

        Dim selectSuccess As Boolean = False
        For Each searchString In listToSearch
            page.SetField("name", "keyValue", searchString)
            page.Click("name", "SearchAction")
            Sleep(3)
            selectSuccess = page.Click("xpath", "/html/body/table/tbody/tr/td[2]/form/table/tbody/tr[4]/td/table/tbody/tr[2]/td[2]/a")
            If selectSuccess Then Exit For
        Next

        page.CloseSearchTab()
        Sleep(1)

        If Not selectSuccess Then Return $"MHC_AddProcedure - Failed to find {String.Join("; ", listToSearch)}"

        Dim xpRow As String = $"//*[@id='procedureTable']/tbody/tr[{rowIndex + 1}]"
        Dim unitPrice As Decimal = page.Read("xpath", xpRow, "name", "procedure_amountB4Copay")
        If unitPrice = 0 Then
            Dim maxPrice As Decimal = page.Read("xpath", xpRow, "name", "procedure_maxUnitPrice")
            If maxPrice > 0 Then
                page.SetEvents("xpath", xpRow, "name", "procedure_amountB4Copay", maxPrice.ToString())
            Else
                page.Run($"doClearProcedure({rowIndex})")
                Return $"MHC_AddProcedure - {nameToSearch} unit price = 0"
            End If
        End If

        rowIndex += 1
        Return ""
    End Function

    Private Sub LogMhcProcedureDecision(claim As ManagedCareClaim, path As String, procs As List(Of InvoiceItemEntry), drugs As List(Of InvoiceItemEntry), detail As String)
        Dim surcharge = "none"
        If claim.Scheme <> "01E" Then
            If IsPubHol(claim.VisitDate) Then
                surcharge = "XXX_PHOL"
            ElseIf IsWeekend(claim.VisitDate) Then
                surcharge = "XXX_WKND"
            ElseIf MhcIsLate(claim) Then
                surcharge = "XXX_LATE"
            End If
        End If
        Dim inj = drugs.Any(Function(d) d.ItemName IsNot Nothing AndAlso d.ItemName.Length >= 3 AndAlso d.ItemName.Substring(0, 3) = "Inj")
        Dim clock = If(claim.Visit Is Nothing, claim.VisitDate, claim.Visit.DateCreated)
        Dim note = detail & "; clinic " & clock.ToString("dd/MM/yyyy HH:mm") & "; surcharge " & surcharge & "; procs " & procs.Count.ToString() & "; inj " & If(inj, "Y", "N")
        If note.Length > 200 Then note = note.Substring(0, 200)
        If path IsNot Nothing AndAlso path.Length > 12 Then path = path.Substring(0, 12)
        Debug.WriteLine("MHC procedure decision: " & path & " " & note)
        Dim o As New JObject()
        o("searchName") = "(decision)"
        o("note") = note
        o("path") = path
        o("hitCount") = procs.Count.ToString(CultureInfo.InvariantCulture)
        SaveMhcProcedureProbe(claim, o)
    End Sub

    Private Sub SaveMhcProcedureProbe(claim As ManagedCareClaim, o As JObject)
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("
                    INSERT INTO mnc.MHCProcedureProbe
                        (StoreId, Scheme, ClaimId, SearchName, ProcCode, ProcName, UnitPrice, MaxUnitPrice, IsProcedure, IsDelivery, SetPrice, Copay, CopayType, HitCount, Note, Path)
                    VALUES
                        (@StoreId, @Scheme, @ClaimId, @SearchName, @ProcCode, @ProcName, @UnitPrice, @MaxUnitPrice, @IsProcedure, @IsDelivery, @SetPrice, @Copay, @CopayType, @HitCount, @Note, @Path)", cn)
                    cm.Parameters.AddWithValue("@StoreId", claim.StoreID)
                    cm.Parameters.AddWithValue("@Scheme", If(claim.Scheme, CType(DBNull.Value, Object)))
                    cm.Parameters.AddWithValue("@ClaimId", claim.ID)
                    AddProbeStr(cm, "@SearchName", o, "searchName")
                    AddProbeStr(cm, "@ProcCode", o, "code")
                    AddProbeStr(cm, "@ProcName", o, "name")
                    AddProbeDec(cm, "@UnitPrice", o, "unitPrice")
                    AddProbeDec(cm, "@MaxUnitPrice", o, "maxUnitPrice")
                    AddProbeStr(cm, "@IsProcedure", o, "isProcedure")
                    AddProbeStr(cm, "@IsDelivery", o, "isDelivery")
                    AddProbeStr(cm, "@SetPrice", o, "setPrice")
                    AddProbeStr(cm, "@Copay", o, "copay")
                    AddProbeStr(cm, "@CopayType", o, "copayType")
                    AddProbeInt(cm, "@HitCount", o, "hitCount")
                    AddProbeStr(cm, "@Note", o, "note")
                    AddProbeStr(cm, "@Path", o, "path")
                    cn.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
        Catch ex As Exception
            Debug.WriteLine("MHC procedure probe save " & ex.Message)
            NoteMhc(claim, "SaveMhcProcedureProbe", ex)
        End Try
    End Sub

    Private Function ProbeMhcProcedure(page As IMhcPage, searchName As String, rowIndex As Integer) As JObject
        Try


            Dim result = page.RunAsync(MhcProcedureProbeScript, If(searchName, ""), rowIndex)
            If result Is Nothing Then Return Nothing
            Return JObject.Parse(result.ToString())
        Catch ex As Exception
            NoteMhc(Nothing, "ProbeMhcProcedure", ex)
            Return Nothing
        End Try
    End Function

    Private Shared ReadOnly MhcProcedureProbeScript As String =
"var done = arguments[arguments.length - 1];" &
"var searchName = arguments[0] || '';" &
"var rowIndex = parseInt(arguments[1], 10) || 1;" &
"var row = rowIndex - 1;" &
"function finish(o) { done(JSON.stringify(o)); }" &
"function val(name) { var el = document.querySelector('[name=""' + name + '""]'); return el ? el.value : ''; }" &
"function token() {" &
"  var el = document.querySelector('input[name=""OWASP_CSRFTOKEN""]');" &
"  if (el && el.value) return el.value;" &
"  var m = document.documentElement.innerHTML.match(/OWASP_CSRFTOKEN=([A-Z0-9-]+)/);" &
"  return m ? m[1] : '';" &
"}" &
"try {" &
"  var html = document.documentElement.innerHTML;" &
"  var clinic = (html.match(/ClinicSelectProcedure\.ec\?clinicId=([A-Za-z0-9]+)/) || [])[1] || '';" &
"  var benefit = (html.match(/benefitSchemeId=([A-Za-z0-9]+)/) || [])[1] || '';" &
"  if (!clinic || !benefit) { finish({note:'nopage'}); return; }" &
"  var providerTypeId = val('providerTypeId');" &
"  var maxProcPriceChk = val('maxProcPriceChk');" &
"  var formulary = val('drugFormulary');" &
"  var setPrice = (maxProcPriceChk === 'Y' || formulary === '5') ? 'N' : 'Y';" &
"  var indexed = false;" &
"  try { indexed = !!(document.visit_form['procedure_procedureCode'] && document.visit_form['procedure_procedureCode'][row]); } catch (e) {}" &
"  function field(base) { return indexed ? base + '[' + row + ']' : base; }" &
"  var body = [['key','name'],['keyType','C'],['keyValue', searchName],['Search','Y'],['SearchAction','Search']," &
"    ['clinicId', clinic],['sourceType','M'],['formName','visit_form']," &
"    ['idField', field('procedure_procedureCode')],['nameField', field('procedure_procedureName')]," &
"    ['amountField', field('procedure_amount')],['setPrice', setPrice]," &
"    ['isProcedureField', field('procedure_isProcedure')],['maxUnitPriceField', field('procedure_maxUnitPrice')]," &
"    ['maxProcPriceChk', maxProcPriceChk]," &
"    ['procLimitCopaymentField', field('procedure_procLimitCopayment')]," &
"    ['procLimitCopaymentTypeField', field('procedure_procLimitCopaymentType')]," &
"    ['row', String(row)],['benefitSchemeId', benefit]," &
"    ['procedureAmountB4CopayField', field('procedure_amountB4Copay')]," &
"    ['providerTypeId', providerTypeId],['isDeliveryField', field('procedure_isDelivery')]];" &
"  var csrf = token(); if (csrf) body.push(['OWASP_CSRFTOKEN', csrf]);" &
"  var encoded = body.map(function(p){ return encodeURIComponent(p[0]) + '=' + encodeURIComponent(p[1] == null ? '' : String(p[1])); }).join('&');" &
"  fetch(new URL('ClinicSelectProcedureSubmit.ec', location.href).href, {" &
"    method:'POST', credentials:'include', headers:{'Content-Type':'application/x-www-form-urlencoded'}, body: encoded" &
"  }).then(function(r){ return r.text(); }).then(function(page) {" &
"    if (/csrf detected/i.test(page)) { finish({note:'csrf', setPrice:setPrice}); return; }" &
"    var copay = ((page.match(/var procLimitCopayment\s*=\s*""([^""]*)""/) || [])[1]) || '0';" &
"    var copayType = ((page.match(/var procLimitCopaymentType\s*=\s*""([^""]*)""/) || [])[1]) || '$';" &
"    function dec(s){ return s.replace(/&amp;/g,'&').replace(/&quot;/g,'""').replace(/&#39;/g,""'"").replace(/&lt;/g,'<').replace(/&gt;/g,'>'); }" &
"    var re = /doSelect\('([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)'/g;" &
"    var seen = {}, hits = [], m, want = searchName.toUpperCase();" &
"    while ((m = re.exec(page))) {" &
"      if (seen[m[1]]) continue; seen[m[1]] = 1;" &
"      hits.push({code:dec(m[1]), name:dec(m[2]), unitPrice:m[3], isProcedure:m[4], maxUnitPrice:m[5], isDelivery:m[6]});" &
"    }" &
"    var exact = hits.filter(function(h){ return h.name.toUpperCase() === want; });" &
"    var contains = hits.filter(function(h){ return h.name.toUpperCase().indexOf(want) >= 0; });" &
"    var chosen = null, note = 'none';" &
"    if (exact.length === 1) { chosen = exact[0]; note = 'one'; }" &
"    else if (exact.length > 1) note = 'many';" &
"    else if (contains.length === 1) { chosen = contains[0]; note = 'one'; }" &
"    else if (contains.length > 1) note = 'many';" &
"    var o = {note:note, setPrice:setPrice, copay:copay, copayType:copayType, hitCount:String(hits.length)};" &
"    if (chosen) { o.code = chosen.code; o.name = chosen.name; o.unitPrice = chosen.unitPrice; o.isProcedure = chosen.isProcedure; o.maxUnitPrice = chosen.maxUnitPrice; o.isDelivery = chosen.isDelivery; }" &
"    finish(o);" &
"  }).catch(function(e){ finish({note:'ERR ' + e}); });" &
"} catch (e) { finish({note:'ERR ' + e}); }"

    Private Function MhcDoDrugs(page As IMhcPage, claim As ManagedCareClaim, drugs As List(Of InvoiceItemEntry)) As String
        Dim listResults As New List(Of String)
        Dim drugsAddedMap As New Dictionary(Of String, Integer)
        Dim rowIndex As Integer = 1

        Dim mhcDrugFormulary6 As Boolean = (page.Read("name", "drugFormulary") = "6")
        Dim mhcDrugMaxPriceCheck As Boolean = (page.Read("name", "bsInPanel_drugMaxPriceCheck") = "Y")
        Dim maxPriceCheck As Boolean = mhcDrugFormulary6 Or mhcDrugMaxPriceCheck

        For Each drug In drugs
            Try
                claim.Watch?.CheckAbort()
                If MhcCsrfPage(page) Then Return "csrf detected"
                If drug.Quantity Is Nothing OrElse drug.Quantity = 0 Then Continue For

                Dim finalPrice As Decimal
                Dim qtyToAdd As Integer
                MhcNormalizeQtyPrice(drug, finalPrice, qtyToAdd)

                Dim dm As DrugMHC = drug.DrugMHC
                If Not drugsAddedMap.ContainsKey(dm.DrugCode) Then
                    ' Temporary TrialPW test: open the drug catalogue popup first.
                    If String.Equals(If(claim.TrialName, ""), "TrialPw", StringComparison.OrdinalIgnoreCase) Then
                        Dim popupResult = MhcAddDrug(page, rowIndex, dm.DrugName, finalPrice, qtyToAdd, maxPriceCheck)
                        If popupResult = "" Then drugsAddedMap.Add(dm.DrugCode, rowIndex)
                        listResults.Add(popupResult)
                        Continue For
                    End If
                    Dim payload As JObject = ProbeMhcDrug(page, dm.DrugCode, dm.DrugName)
                    Dim wrote As Boolean = False
                    If payload IsNot Nothing AndAlso MhcCanWriteProbe(payload) Then
                        wrote = MhcWriteProbedDrug(page, payload, rowIndex, finalPrice, qtyToAdd, maxPriceCheck)
                    ElseIf payload IsNot Nothing AndAlso ProbeText(payload, "note") = "no match" Then
                        Dim tried As New List(Of String)
                        For Each alt In MhcAlternateDrugNames(dm.DrugName)
                            claim.Watch?.CheckAbort()
                            tried.Add(alt)
                            Dim altPayload = ProbeMhcDrug(page, "", alt)
                            If altPayload Is Nothing OrElse Not MhcCanWriteProbe(altPayload) Then Continue For
                            wrote = MhcWriteProbedDrug(page, altPayload, rowIndex, finalPrice, qtyToAdd, maxPriceCheck)
                            If Not wrote Then Continue For
                            altPayload("note") = ProbeText(altPayload, "note") & " substitute " & alt
                            payload = altPayload
                            Exit For
                        Next
                        If Not wrote AndAlso tried.Count > 0 Then
                            payload("note") = "no match, substitutes " & String.Join(" | ", tried)
                        End If
                    End If
                    If wrote Then
                        MarkProbePath(payload, "write")
                        drugsAddedMap.Add(dm.DrugCode, rowIndex)
                    Else
                        If payload IsNot Nothing Then MarkProbePath(payload, "fallback")
                        Dim drugResult As String = MhcAddDrug(page, rowIndex, dm.DrugName, finalPrice, qtyToAdd, maxPriceCheck)
                        If drugResult = "" Then drugsAddedMap.Add(dm.DrugCode, rowIndex)
                        listResults.Add(drugResult)
                    End If
                    If payload IsNot Nothing Then
                        Debug.WriteLine(If(payload("line")?.ToString(), payload("note")?.ToString()))
                        Try
                            SaveMhcDrugProbe(claim, payload)
                        Catch ex As Exception
                            Debug.WriteLine("MHC probe save " & ex.Message)
                            NoteMhc(claim, "SaveMhcDrugProbe", ex)
                        End Try
                    End If
                Else
                    Dim previousRowIndex As Integer = drugsAddedMap(dm.DrugCode)
                    Dim xpRowOld As String = $"//*[@id='drugTable']/tbody/tr[{previousRowIndex}]"
                    Dim oldQtyStr As String = page.Read("xpath", xpRowOld, "name", "drug_quantity")
                    Dim oldQty As Decimal
                    If Decimal.TryParse(oldQtyStr, oldQty) Then
                        Dim newQty As Integer = MhcCappedQty(oldQty + qtyToAdd, dm.MaxQty)
                        page.SetEvents("xpath", xpRowOld, "name", "drug_quantity", newQty.ToString(CultureInfo.InvariantCulture))
                    End If
                End If
            Catch ex As ClaimWatchHalted
                Throw
            Catch ex As Exception
                listResults.Add(drug.ItemName & ": " & ex.Message)
                NoteMhc(claim, "MhcDoDrugs", ex)
            End Try
        Next

        Return String.Join(vbCrLf, listResults.Where(Function(e) Not String.IsNullOrEmpty(e)))
    End Function

    Private Function MhcAddDrug(page As IMhcPage, ByRef rowindex As Integer, drugName As String, unitPrice As Decimal, qtyToAdd As Integer, maxPriceCheck As Boolean) As String
        If Not MhcOpenDrugSelector(page, rowindex) Then
            Return $"MHC_AddDrug - Table Not found for {drugName}"
        End If
        Dim resultsTableXPath As String = "/html/body/table/tbody/tr/td[2]/form/table/tbody/tr[4]/td/table"
        Dim state = MhcDrugSearch(page, drugName, resultsTableXPath)
        If state <> "hit" Then
            If state = "missing" Then
                MhcAbortDrugSelect(page, rowindex)
                Return $"MHC_AddDrug - Table Not found for {drugName}"
            End If

            Dim tried As New List(Of String)
            Dim found As Boolean = False
            For Each alternateDrug In MhcAlternateDrugNames(drugName)
                tried.Add(alternateDrug)
                If MhcDrugSearch(page, alternateDrug, resultsTableXPath) = "hit" Then
                    found = True
                    Exit For
                End If
            Next
            If Not found Then
                MhcAbortDrugSelect(page, rowindex)
                If tried.Count = 0 Then Return $"MHC_AddDrug - No search results for {drugName}"
                Return $"MHC_AddDrug - No search results for {drugName} & {String.Join(" & ", tried)}"
            End If
        End If

        If Not page.ClickJs("xpath", "/html/body/table/tbody/tr/td[2]/form/table/tbody/tr[4]/td/table/tbody/tr[2]/td[2]/a") Then
            MhcAbortDrugSelect(page, rowindex)
            Return $"MHC_AddDrug - Failed To Select medication for {drugName}"
        End If

        page.CloseSearchTab()
        Sleep(5)

        MhcFillPriceAndQty(page, rowindex, unitPrice, qtyToAdd, maxPriceCheck)

        rowindex += 1
        Return ""
    End Function

    Private Function MhcAlternateDrugNames(drugName As String) As List(Of String)
        Dim names As New List(Of String)
        If String.IsNullOrWhiteSpace(drugName) Then Return names
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("
                    SELECT AlternateName
                    FROM mnc.MHCAlternateDrug
                    WHERE Inactive = 0 AND DrugName = @DrugName
                    ORDER BY Sort, Id", cn)
                cm.Parameters.AddWithValue("@DrugName", drugName.Trim())
                cn.Open()
                Using dr = cm.ExecuteReader()
                    While dr.Read()
                        If dr.IsDBNull(0) Then Continue While
                        Dim name = dr.GetString(0).Trim()
                        If name <> "" Then names.Add(name)
                    End While
                End Using
            End Using
        End Using
        Return names
    End Function

    Private Function MhcDrugSearch(page As IMhcPage, drugName As String, resultsTableXPath As String) As String
        page.SetEvents("name", "keyValue", drugName)
        page.ClickJs("name", "SearchAction")
        Sleep(3)
        Dim raw = page.Run(
            "var t = document.evaluate(arguments[0], document, null, XPathResult.FIRST_ORDERED_NODE_TYPE, null).singleNodeValue;" &
            "if (!t) return 'missing';" &
            "return t.getElementsByTagName('tr').length > 1 ? 'hit' : 'empty';",
            resultsTableXPath)
        Dim state = If(raw, "missing").ToString()
        If state <> "hit" AndAlso state <> "empty" Then Return "missing"
        Return state
    End Function

    Private Sub MhcAbortDrugSelect(page As IMhcPage, rowindex As Integer)
        page.CloseSearchTab()
        Try
            page.Run($"doClearDrug({rowindex})")
        Catch
        End Try
    End Sub

    Private Function MhcOpenDrugSelector(page As IMhcPage, rowindex As Integer) As Boolean
        If rowindex > 1 Then page.ClickJs("xpath", "//*[@id='drugSeparator']/td/input[1]")
        Sleep(1)
        Dim opened = page.OpenSearchTab($"//input[contains(@onclick,'doSelectMasterDrug({rowindex})')]")
        Sleep(6)
        Return opened
    End Function

    Private Function ProbeMhcDrug(page As IMhcPage, drugCode As String, drugName As String) As JObject
        Try


            Dim result = page.RunAsync(MhcDrugProbeScript, If(drugCode, ""), If(drugName, ""))
            If result Is Nothing Then
                Debug.WriteLine("MHC probe: no result")
                Return Nothing
            End If
            Return JObject.Parse(result.ToString())
        Catch ex As Exception
            NoteMhc(Nothing, "ProbeMhcDrug", ex)
            Return Nothing
        End Try
    End Function

    Private Sub MarkProbePath(o As JObject, path As String)
        o("path") = path
    End Sub

    Private Function ProbeText(o As JObject, field As String) As String
        Dim token = o(field)
        If token Is Nothing OrElse token.Type = JTokenType.Null Then Return ""
        Return token.ToString()
    End Function

    Private Function MhcCanWriteProbe(o As JObject) As Boolean
        Dim note As String = ProbeText(o, "note")
        If note <> "priced" AndAlso note <> "multiplier off" Then Return False
        If ProbeText(o, "checkDiagnosis") = "Y" Then Return False
        Dim formulary As String = ProbeText(o, "formulary")
        If formulary <> "3" AndAlso formulary <> "4" AndAlso formulary <> "7" Then Return False
        If ProbeText(o, "hitCount") <> "1" Then Return False
        If ProbeText(o, "eligible") <> "Y" Then Return False
        If ProbeText(o, "drugCode") = "" OrElse ProbeText(o, "minQty") = "" OrElse ProbeText(o, "minUnitPrice") = "" Then Return False
        If note = "priced" AndAlso ProbeText(o, "writtenPrice") = "" Then Return False
        Return True
    End Function

    Private Function MhcWriteProbedDrug(page As IMhcPage, o As JObject, ByRef rowindex As Integer, unitPrice As Decimal, qtyToAdd As Integer, maxPriceCheck As Boolean) As Boolean
        Try
            If rowindex > 1 Then
                If Not page.ClickJs("xpath", "//*[@id='drugSeparator']/td/input[1]") Then Return False
            End If

            Dim xpRow As String = $"//*[@id='drugTable']/tbody/tr[{rowindex + 1}]"
            Dim row As IWebElement = page.Find("xpath", xpRow)
            If row Is Nothing Then Return False

            Dim priceToWrite As String
            If ProbeText(o, "setPrice") = "Y" Then
                priceToWrite = ProbeText(o, "writtenPrice")
            Else
                Dim entered As Decimal = unitPrice
                If maxPriceCheck Then
                    Dim maxText As String = ProbeText(o, "maxPrice")
                    If maxText = "" OrElse maxText = "-1" Then maxText = "9999"
                    entered = MinOf(CDec(maxText), unitPrice)
                End If
                priceToWrite = entered.ToString()
            End If

            Dim qtyToFill As Integer = MhcCappedQty(qtyToAdd, MhcMaxQtyOrNothing(ProbeText(o, "maxQty")))
            If qtyToFill < 1 Then Return False

            Dim script As String =
                "var row = arguments[0];" &
                "if (!row || !row.getElementsByTagName) return false;" &
                "function setField(name, value) {" &
                "  var inputs = row.getElementsByTagName('input');" &
                "  for (var i = 0; i < inputs.length; i++) {" &
                "    var n = inputs[i].name || '';" &
                "    if (n === name || n.indexOf(name + '[') === 0) {" &
                "      inputs[i].value = value == null ? '' : String(value);" &
                "      return true;" &
                "    }" &
                "  }" &
                "  return false;" &
                "}" &
                "var required = ['drug_drugCode','drug_drugName','drug_unit','drug_maxUnitPrice','drug_maxQty','drug_unitPrice'];" &
                "var values = arguments;" &
                "for (var r = 0; r < required.length; r++) { if (!setField(required[r], values[r + 1])) return false; }" &
                "setField('drug_defaultUnitPrice', values[6]);" &
                "setField('drug_checkStr', values[7]);" &
                "setField('drug_eligibleForAdjusted', values[8]);" &
                "setField('drug_eligibleForAdjusted2', values[9]);" &
                "setField('drug_quantity', values[10]);" &
                "if (typeof doDrugQuantityChange === 'function') {" &
                "  doDrugQuantityChange(values[11]);" &
                "} else {" &
                "  var q = parseFloat(values[10]);" &
                "  var p = parseFloat(values[6]);" &
                "  if (!isNaN(q) && !isNaN(p)) setField('drug_amount', (Math.round(p * q * 100) / 100).toFixed(2));" &
                "  try { if (typeof updateDrugTotal === 'function') updateDrugTotal('N'); } catch (e) {}" &
                "}" &
                "return true;"

            Dim wrote = page.Run(
                script,
                row,
                ProbeText(o, "drugCode"),
                ProbeText(o, "drugName"),
                ProbeText(o, "unit"),
                ProbeText(o, "maxPrice"),
                ProbeText(o, "maxQty"),
                priceToWrite,
                ProbeText(o, "minQty") & "," & ProbeText(o, "minUnitPrice"),
                ProbeText(o, "eligible"),
                ProbeText(o, "eligible2"),
                qtyToFill.ToString(CultureInfo.InvariantCulture),
                rowindex)

            If wrote Is Nothing OrElse Not CBool(wrote) Then Return False

            rowindex += 1
            Return True
        Catch ex As Exception
            Debug.WriteLine("MHC write ERR " & ex.Message)
            NoteMhc(Nothing, "MhcWriteProbedDrug", ex)
            Return False
        End Try
    End Function

    Private Sub MhcFillPriceAndQty(page As IMhcPage, rowindex As Integer, unitPrice As Decimal, qtyToAdd As Integer, maxPriceCheck As Boolean)
        Dim xpRow As String = $"//*[@id='drugTable']/tbody/tr[{rowindex + 1}]"
        Dim existingUnitPrice As String = page.Read("xpath", xpRow, "name", "drug_unitPrice")

        If existingUnitPrice = "" OrElse CDec(existingUnitPrice) = 0 Then
            Dim unitPriceToEnter As Decimal = unitPrice
            If maxPriceCheck Then
                Dim maxUnitPrice As String = page.Read("xpath", xpRow, "name", "drug_maxUnitPrice")
                If maxUnitPrice = "" OrElse maxUnitPrice = "-1" Then maxUnitPrice = "9999"
                unitPriceToEnter = MinOf(CDec(maxUnitPrice), unitPrice)
            End If
            page.SetEvents("xpath", xpRow, "name", "drug_unitPrice", unitPriceToEnter.ToString)
            Sleep(3)
        End If

        Dim mhcMaxQty As String = page.Read("xpath", xpRow, "name", "drug_maxQty")
        Dim qtyToFill As Integer = MhcCappedQty(qtyToAdd, MhcMaxQtyOrNothing(mhcMaxQty))
        If qtyToFill < 1 Then Throw New InvalidOperationException($"qty 0 for row {rowindex}: add {qtyToAdd} max '{mhcMaxQty}'")
        page.SetEvents("xpath", xpRow, "name", "drug_quantity", qtyToFill.ToString(CultureInfo.InvariantCulture))
    End Sub

    Private Sub SaveMhcDrugProbe(claim As ManagedCareClaim, o As JObject)
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("
                INSERT INTO mnc.MHCDrugProbe
                    (StoreId, Scheme, ClaimId, Formulary, SubType, PriceCategory, FreeTextDrug, SetPrice, CheckMultiplier, CheckDiagnosis, UseBsInpanel, DrugSetId, WorkmenComp,
                     DrugCode, DrugName, Unit, CataloguePrice, MaxPrice, MaxQty, Eligible, Eligible2, HitCount, Factor, FactorRaw, WrittenPrice, Note, Path)
                VALUES
                    (@StoreId, @Scheme, @ClaimId, @Formulary, @SubType, @PriceCategory, @FreeTextDrug, @SetPrice, @CheckMultiplier, @CheckDiagnosis, @UseBsInpanel, @DrugSetId, @WorkmenComp,
                     @DrugCode, @DrugName, @Unit, @CataloguePrice, @MaxPrice, @MaxQty, @Eligible, @Eligible2, @HitCount, @Factor, @FactorRaw, @WrittenPrice, @Note, @Path)", cn)
                cm.Parameters.AddWithValue("@StoreId", claim.StoreID)
                cm.Parameters.AddWithValue("@Scheme", If(claim.Scheme, CType(DBNull.Value, Object)))
                cm.Parameters.AddWithValue("@ClaimId", claim.ID)
                AddProbeStr(cm, "@Formulary", o, "formulary")
                AddProbeStr(cm, "@SubType", o, "subType")
                AddProbeStr(cm, "@PriceCategory", o, "priceCategory")
                AddProbeStr(cm, "@FreeTextDrug", o, "freeTextDrug")
                AddProbeStr(cm, "@SetPrice", o, "setPrice")
                AddProbeStr(cm, "@CheckMultiplier", o, "checkMultiplier")
                AddProbeStr(cm, "@CheckDiagnosis", o, "checkDiagnosis")
                AddProbeStr(cm, "@UseBsInpanel", o, "useBsInpanel")
                AddProbeStr(cm, "@DrugSetId", o, "drugSetId")
                AddProbeStr(cm, "@WorkmenComp", o, "workmenComp")
                AddProbeStr(cm, "@DrugCode", o, "drugCode")
                AddProbeStr(cm, "@DrugName", o, "drugName")
                AddProbeStr(cm, "@Unit", o, "unit")
                AddProbeDec(cm, "@CataloguePrice", o, "cataloguePrice")
                AddProbeDec(cm, "@MaxPrice", o, "maxPrice")
                AddProbeDec(cm, "@MaxQty", o, "maxQty")
                AddProbeStr(cm, "@Eligible", o, "eligible")
                AddProbeStr(cm, "@Eligible2", o, "eligible2")
                AddProbeInt(cm, "@HitCount", o, "hitCount")
                AddProbeDec(cm, "@Factor", o, "factor")
                AddProbeStr(cm, "@FactorRaw", o, "factorRaw")
                AddProbeDec(cm, "@WrittenPrice", o, "writtenPrice")
                AddProbeStr(cm, "@Note", o, "note")
                AddProbeStr(cm, "@Path", o, "path")
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Sub AddProbeStr(cm As SqlCommand, parameterName As String, o As JObject, field As String)
        Dim token = o(field)
        If token Is Nothing OrElse token.Type = JTokenType.Null OrElse token.ToString() = "" Then
            cm.Parameters.AddWithValue(parameterName, DBNull.Value)
        Else
            cm.Parameters.AddWithValue(parameterName, token.ToString())
        End If
    End Sub

    Private Sub AddProbeDec(cm As SqlCommand, parameterName As String, o As JObject, field As String)
        Dim token = o(field)
        Dim parsed As Decimal
        If token Is Nothing OrElse token.Type = JTokenType.Null OrElse Not Decimal.TryParse(token.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, parsed) Then
            cm.Parameters.AddWithValue(parameterName, DBNull.Value)
        Else
            cm.Parameters.AddWithValue(parameterName, parsed)
        End If
    End Sub

    Private Sub AddProbeInt(cm As SqlCommand, parameterName As String, o As JObject, field As String)
        Dim token = o(field)
        Dim parsed As Integer
        If token Is Nothing OrElse token.Type = JTokenType.Null OrElse Not Integer.TryParse(token.ToString(), parsed) Then
            cm.Parameters.AddWithValue(parameterName, DBNull.Value)
        Else
            cm.Parameters.AddWithValue(parameterName, parsed)
        End If
    End Sub

    Private Shared ReadOnly MhcDrugProbeScript As String =
"var done = arguments[arguments.length - 1];" &
"var drugCode = arguments[0] || '';" &
"var drugName = arguments[1] || '';" &
"var formulary = '', subType = '', priceCategory = '', freeText = '', setPrice = '', checkMultiplier = '', checkDiagnosis = '', useBs = '', drugSetId = '', workmenComp = '';" &
"var hits = [];" &
"function finish(note, chosen, extra, factor, factorRaw, written) {" &
"  var o = {note: note || '', formulary: formulary, subType: subType, priceCategory: priceCategory, freeTextDrug: freeText, setPrice: setPrice, checkMultiplier: checkMultiplier, checkDiagnosis: checkDiagnosis, useBsInpanel: useBs, drugSetId: drugSetId, workmenComp: workmenComp, hitCount: hits.length, drugCode: chosen ? chosen.code : drugCode, drugName: chosen ? chosen.name : drugName, unit: chosen ? chosen.unit : '', cataloguePrice: chosen ? chosen.unitPrice : '', maxPrice: chosen ? chosen.maxUnitPrice : '', maxQty: chosen ? chosen.maxQty : '', minQty: chosen ? chosen.minQty : '', minUnitPrice: chosen ? chosen.minUnitPrice : '', eligible: chosen ? chosen.eligible : '', eligible2: chosen ? chosen.eligible2 : '', factor: factor == null || factor === '' ? '' : String(factor), factorRaw: factorRaw || '', writtenPrice: written || ''};" &
"  var line = 'MHC probe: ' + (note || 'ok');" &
"  if (chosen) line = 'MHC probe: ' + chosen.code + ' | ' + chosen.name + ' | ' + chosen.unit + ' | catalogue ' + chosen.unitPrice + ' | max ' + chosen.maxUnitPrice + ' | qty ' + chosen.maxQty + ' | eligible ' + chosen.eligible + '/' + chosen.eligible2 + ' | hits ' + hits.length + (extra || '');" &
"  o.line = line;" &
"  done(JSON.stringify(o));" &
"}" &
"try {" &
"  var form = document.visit_form;" &
"  if (!form) { finish('no visit_form'); return; }" &
"  formulary = form.drugFormulary ? form.drugFormulary.value : '';" &
"  if (formulary == '1') { finish('formulary 1 skipped'); return; }" &
"  var cm = document.documentElement.innerHTML.match(/clinicId=([^&""'\s]+)/i);" &
"  var clinicId = cm ? cm[1] : '';" &
"  priceCategory = form.priceCategory ? form.priceCategory.value : '';" &
"  freeText = form.freeTextDrug ? form.freeTextDrug.value : '';" &
"  subType = form.subType ? form.subType.value : '';" &
"  setPrice = 'Y';" &
"  if ((formulary == '4' && subType != '1') || formulary == '7') setPrice = 'N';" &
"  checkMultiplier = 'N';" &
"  if (priceCategory != 'Not Applicable' && formulary == '3' && freeText != 'Y') checkMultiplier = 'Y';" &
"  drugSetId = form.drugSetId ? form.drugSetId.value : '';" &
"  checkDiagnosis = form.checkDrugDiagnosis ? form.checkDrugDiagnosis.value : 'N';" &
"  workmenComp = form.workmenComp ? form.workmenComp.value : '';" &
"  var workmenOnly = form.drugSetForWorkmenCompOnly ? form.drugSetForWorkmenCompOnly.value : '';" &
"  var showPA = form.showPA ? form.showPA.value : '';" &
"  useBs = 'N';" &
"  if (showPA == 'Y') {" &
"    var paCase = form.paCase ? form.paCase.value : '';" &
"    var enforcePA = form.enforcePA ? form.enforcePA.value : '';" &
"    if (paCase == 'Y' || enforcePA != 'Y') useBs = 'Y';" &
"  }" &
"  if (workmenOnly != 'Y' && drugSetId) useBs = 'Y';" &
"  if (workmenComp == 'Y' && drugSetId && workmenOnly == 'Y') useBs = 'Y';" &
"  function enc(s) { return encodeURIComponent(s == null ? '' : s); }" &
"  var key = drugCode ? 'code' : 'name';" &
"  var keyValue = drugCode || drugName;" &
"  var pairs = ['key=' + key, 'keyType=E', 'keyValue=' + enc(keyValue), 'SearchAction=Search'," &
"    'clinicId=' + enc(clinicId), 'sourceType=M', 'formName=visit_form', 'setPrice=' + setPrice," &
"    'idField=drug_drugCode', 'nameField=drug_drugName', 'unitField=drug_unit'," &
"    'unitPriceField=drug_unitPrice', 'maxUnitPriceField=drug_maxUnitPrice', 'maxQtyField=drug_maxQty'," &
"    'drugSetId=' + enc(drugSetId), 'workmenComp=' + enc(workmenComp), 'quantityField=drug_quantity'," &
"    'checkStrField=drug_checkStr', 'defaultUnitPriceField=drug_defaultUnitPrice'," &
"    'useBSInpanel=' + useBs, 'checkDrugDiagnosis=' + enc(checkDiagnosis)," &
"    'checkMultiplier=' + checkMultiplier, 'priceCategory=' + enc(priceCategory)];" &
"  var selectorHit = document.documentElement.innerHTML.match(/\/[A-Za-z0-9_./-]*Clinic[A-Za-z]*SelectDrug\.ec/) || document.documentElement.innerHTML.match(/Clinic[A-Za-z]*SelectDrug\.ec/);" &
"  var selectUrl = selectorHit && selectorHit[0].charAt(0) == '/' ? new URL(selectorHit[0], location.origin) : new URL(selectorHit ? selectorHit[0] : 'ClinicSelectDrug.ec', location.href);" &
"  var submitUrl = new URL(selectUrl.pathname.replace(/\.ec$/, 'Submit.ec'), selectUrl.origin).href;" &
"  fetch(submitUrl, {method:'POST', credentials:'include'," &
"    headers:{'Content-Type':'application/x-www-form-urlencoded'}, body: pairs.join('&')})" &
"  .then(function(r){ return r.text().then(function(html){ return {html: html, url: r.url}; }); })" &
"  .then(function(pack){" &
"    var html = pack.html;" &
"    var re = /doSelect\('([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)',\s*'([^']*)'\)/g;" &
"    var seen = {}, m;" &
"    while ((m = re.exec(html))) {" &
"      if (seen[m[1]]) continue;" &
"      seen[m[1]] = 1;" &
"      hits.push({id:m[1], name:m[2], unit:m[3], unitPrice:m[4], maxUnitPrice:m[5], maxQty:m[6], code:m[7], minQty:m[8], minUnitPrice:m[9], eligible:m[10], eligible2:m[11]});" &
"    }" &
"    var chosen = null;" &
"    for (var i = 0; i < hits.length; i++) {" &
"      if (hits[i].code == drugCode || hits[i].id == drugCode || hits[i].name == drugName) { chosen = hits[i]; break; }" &
"    }" &
"    if (!chosen) { finish('no match'); return; }" &
"    if (!(checkMultiplier == 'Y' && chosen.eligible == 'Y')) { finish('multiplier off', chosen, ' | multiplier off'); return; }" &
"    var engineSrc = new URL('dwr/engine.js', submitUrl).href;" &
"    var utilSrc = new URL('dwr/util.js', submitUrl).href;" &
"    var authSrc = new URL('dwr/interface/CheckAuthorize.js', submitUrl).href;" &
"    var frame = document.createElement('iframe');" &
"    frame.style.cssText = 'position:absolute;width:0;height:0;border:0';" &
"    frame.srcdoc = '<' + '!DOCTYPE html>' + '<' + 'html>' + '<' + 'head>' + '<' + 'script src=\'' + engineSrc + '\'><' + '/script><' + 'script src=\'' + utilSrc + '\'><' + '/script><' + 'script src=\'' + authSrc + '\'><' + '/script><' + '/head><' + 'body><' + '/body><' + '/html>';" &
"    frame.onload = function() {" &
"      var w = frame.contentWindow;" &
"      if (!w || !w.CheckAuthorize) { frame.remove(); finish('build3 no CheckAuthorize ' + selectUrl.pathname, chosen); return; }" &
"      try {" &
"        w.CheckAuthorize.ruleMSNonTeleconsult(priceCategory, chosen.unitPrice, {" &
"          callback: function(result) {" &
"            var factor = result && result.length ? result[0] : null;" &
"            var raw = (result || []).join(',');" &
"            var priced = '';" &
"            if (factor != null && factor != -1) priced = parseFloat(chosen.unitPrice * factor).toFixed(4);" &
"            frame.remove();" &
"            finish('priced', chosen, ' | multiplier ' + factor + ' | price ' + priced, factor, raw, priced);" &
"          }," &
"          errorHandler: function(msg) { frame.remove(); finish('build3 dwr ' + msg, chosen); }," &
"          async: true" &
"        });" &
"      } catch (e) { frame.remove(); finish('build3 ' + e, chosen); }" &
"    };" &
"    document.body.appendChild(frame);" &
"  })" &
"  .catch(function(e){ finish('ERR ' + e); });" &
"} catch (e) { finish('ERR ' + e); }"

    Private Function ProcessMhcMissingItems(claimableEntries As List(Of InvoiceItemEntry)) As String
        Dim missingStuff As String = ""
        For Each ie As InvoiceItemEntry In claimableEntries
            If (ie.ItemType = ItemType.Medication AndAlso ie.DrugMHC Is Nothing) Or
               (ie.ItemType = ItemType.Procedure AndAlso ie.ProcMHC Is Nothing) Then
                missingStuff &= $"MISSING {ie.ItemCode}-{ie.ItemName}{vbCrLf}"
            End If
        Next
        Return missingStuff
    End Function

    Private Sub MhcNormalizeQtyPrice(drug As InvoiceItemEntry, ByRef finalPrice As Decimal, ByRef qty As Integer)
        Dim convQty As Integer = drug.Quantity * drug.ConversionMHC
        Dim specialFactors As New Dictionary(Of Integer, Integer) From {
            {1002, 2}, {1003, 2}, {1088, 2}, {2782, 2}, {3123, 2}, {3812, 2}
        }
        If specialFactors.ContainsKey(drug.ItemID) Then convQty *= specialFactors(drug.ItemID)

        Dim mhcUnitPrice As Decimal = drug.DrugMHC.UnitPrice
        Dim mhcMaxPrice As Decimal = drug.DrugMHC.MaxPrice
        Dim ourConvPrice As Decimal = drug.ItemPrice / drug.ConversionMHC

        Dim higherPrice As Decimal = MaxOf(mhcUnitPrice, ourConvPrice)
        Dim higherPriceWithSurge As Decimal = RoundUpCent(higherPrice * 1.15)

        finalPrice = MinOf(higherPriceWithSurge, mhcMaxPrice)
        qty = MhcCappedQty(convQty, drug.DrugMHC.MaxQty)
    End Sub

    Private Shared Function MhcMaxQtyOrNothing(text As String) As Decimal?
        Dim n As Decimal
        If Not Decimal.TryParse(If(text, "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, n) Then Return Nothing
        If n < 0 Then Return Nothing
        Return n
    End Function

    Private Shared Function MhcCappedQty(wanted As Decimal, maxQty As Decimal?) As Integer
        Dim qty = wanted
        If maxQty.HasValue AndAlso maxQty.Value >= 0 Then qty = Math.Min(qty, maxQty.Value)
        Dim whole = CInt(Math.Truncate(Math.Max(0D, qty)))
        Return whole
    End Function

    Private Function CheckMhcStandardNonStandard(page As IMhcPage, ByRef std As Boolean, ByRef nstd As Boolean, ByRef subTypeHidden As Boolean) As Boolean
        Dim info = ""
        Try
            Dim raw = page.Run(
                "var el = document.getElementsByName('subType')[0];" &
                "if (!el) return 'missing';" &
                "if ((el.type || '') === 'hidden') return 'hidden';" &
                "var has1 = false, has2 = false;" &
                "var opts = el.options || [];" &
                "for (var i = 0; i < opts.length; i++) {" &
                "  if (opts[i].value === '1') has1 = true;" &
                "  if (opts[i].value === '2') has2 = true;" &
                "}" &
                "return (has1 ? '1' : '') + (has2 ? '2' : '');")
            info = If(raw, "").ToString()
        Catch
            Return False
        End Try
        If info = "missing" OrElse info = "" Then Return False
        subTypeHidden = info = "hidden"
        std = info.Contains("1")
        nstd = info.Contains("2")
        Return True
    End Function

    Private Sub FillMhcDiagnosis(page As IMhcPage, claim As ManagedCareClaim)
        Dim codes = GetMhcDiagnosisCodes(claim)
        For i As Integer = 0 To codes.Count - 1
            AddMhcDiagnosis(page, i + 1, codes(i))
        Next
    End Sub

    Private Function GetMhcDiagnosisCodes(claim As ManagedCareClaim) As List(Of String)
        Dim codes = claim.Visit.VisitDiagnoses.
            OrderByDescending(Function(d) d.Type = 2).
            Select(Function(d) d.DiagnosisMHC()).
            Where(Function(md) md IsNot Nothing).
            Select(Function(md) md.Code).
            Distinct.
            Take(MaxMhcDiagnoses).ToList()
        If codes.Count = 0 Then codes.Add(DefaultMhcDiagnosisCode)
        Return codes
    End Function

    Private Sub AddMhcDiagnosis(page As IMhcPage, ordinal As Integer, diagnosisCode As String)
        If ordinal < 1 OrElse ordinal > MhcDiagnosisFields.GetLength(0) Then Return
        Dim tempName = MhcDiagnosisFields(ordinal - 1, 0)
        Dim hiddenName = MhcDiagnosisFields(ordinal - 1, 1)
        page.Click("name", tempName)
        page.SetField("name", tempName, diagnosisCode)
        page.SetBare("name", hiddenName, diagnosisCode)
    End Sub

    Private Sub FillMhcVisitDateAndMc(page As IMhcPage, claim As ManagedCareClaim)
        page.SetField("name", "capturedNric", claim.NRIC)
        Dim dateWanted = claim.VisitDate.ToString("dd'/'MM'/'yyyy")
        Dim dateBefore = If(page.Read("name", "visitDateAsString"), "").Trim()
        TrialLog(claim, "visit date before " & dateBefore & " write " & dateWanted & " url " & LogUrl(page.Url()))
        ' The form already has this date. Firing change runs doChangeBS, which submits the form again.
        If Not String.Equals(dateBefore, dateWanted, StringComparison.Ordinal) Then
            page.SetField("name", "visitDateAsString", dateWanted)
        Else
            TrialLog(claim, "visit date already " & dateWanted)
        End If
        Dim dateAfter = page.Read("name", "visitDateAsString")
        Dim datePage = If(page.PageSource(), "")
        Dim dateReset = datePage.IndexOf("ERR_CONNECTION_RESET", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
            datePage.IndexOf("connection was reset", StringComparison.OrdinalIgnoreCase) >= 0
        TrialLog(claim, "visit date after " & dateAfter & " reset " & dateReset.ToString() & " url " & LogUrl(page.Url()))
        page.AcceptDialog()

        Dim mcDays As Integer = 0
        Dim mcDateStart As Date = claim.VisitDate

        Dim mc As VisitMedCert = Nothing
        If claim.MedicalCertificates IsNot Nothing Then mc = claim.MedicalCertificates.FirstOrDefault
        If mc IsNot Nothing Then
            mcDateStart = mc.DateStart
            mcDays = DateDiff(DateInterval.Day, mcDateStart, mc.DateEnd) + 1
            Dim relStart As Integer = (mcDateStart.Date - claim.VisitDate.Date).Days
            If relStart > 1 Then mcDateStart = DateAdd(DateInterval.Day, 1, claim.VisitDate.Date)
            If relStart < 0 Then mcDateStart = claim.VisitDate.Date
        End If

        page.SetField("name", "mcDay", mcDays.ToString())
        If mcDays > 0 Then
            page.Choose("name", "mcReasonIdTemp", "5_Fatique/Weakness/Malaise")
            page.SetField("name", "mcStartDateAsString", mcDateStart.ToString("dd'/'MM'/'yyyy"))
        End If
    End Sub

    Private Function MhcSubmitClaim(page As IMhcPage, claim As ManagedCareClaim) As String
        Dim rateTries As Integer = 0
        Dim cashTried As Boolean = False
        Dim submitWatch = Diagnostics.Stopwatch.StartNew()
        Dim submitted = False
        ' PHI shows Save as OkAction. SubmitDraftAction is absent, so the three draft clicks only wait.
        If page.Has("name", "SubmitDraftAction") Then
            For attempt = 1 To 3
                submitWatch.Restart()
                TrialLog(claim, "submit click SubmitDraftAction " & attempt.ToString())
                submitted = page.Click("name", "SubmitDraftAction")
                TrialLog(claim, "submit click SubmitDraftAction " & attempt.ToString() & " " & submitted.ToString() & " " & submitWatch.ElapsedMilliseconds.ToString() & "ms " & LogUrl(page.Url()))
                If submitted Then Exit For
                TrialLog(claim, "submit gap " & SubmitGap(page))
                If attempt < 3 Then
                    TrialLog(claim, "submit wait 1500ms")
                    Sleep(15)
                End If
            Next
        End If
        If Not submitted Then
            submitWatch.Restart()
            TrialLog(claim, "submit click OkAction")
            Dim ok = page.Click("name", "OkAction")
            TrialLog(claim, "submit click OkAction " & ok.ToString() & " " & submitWatch.ElapsedMilliseconds.ToString() & "ms " & LogUrl(page.Url()))
        End If
        Dim txt1 As String = page.AcceptDialog()
        Dim txt2 As String = page.AcceptDialog()
        TrialLog(claim, "submit dialog " & OneLogLine(txt1) & " | " & OneLogLine(txt2))

        If txt1.Contains("No more balance") Then Return txt1
        If txt2.Contains("No more balance") Then Return txt2

        If Not page.Click("xpath", "//*[@id='comfirmSave']", True) Then
            page.Click("xpath", "//button[text()='SAVE']", True)
        End If
        page.Click("xpath", "/html/body/div[2]/div[3]/div/button[1]", True)

        Dim errText As String = ""
        For i As Integer = 1 To 50
            If page.PageSource().Contains("System has encountered an unexpected error!") Then
                Return "System has encountered an unexpected error! " & page.Url() & " | " & MhcPageExcerpt(page.PageSource(), "unexpected error")
            End If

            errText = page.TextOf("class", "errorText").RemoveWhiteSpace
            If String.IsNullOrEmpty(errText) Then
                errText = page.TextOf("xpath", "/html/body/table/tbody/tr[2]/td[2]/p")
            End If

            If errText.Contains("Total Mc day") Then
                page.SetField("name", "mcDay", 0)
                page.Click("name", "OkAction")
                Continue For
            End If

            If errText.Contains("Rate Limit") Then
                If rateTries >= 3 Then
                    TrialLog(claim, "submit rate limit failed 3 retries")
                    Return "Rate Limit Exceeded, failed 3 retries"
                End If
                rateTries += 1
                Dim waitSeconds = rateTries * 10
                TrialLog(claim, "submit rate limit retry " & rateTries.ToString() & " wait " & waitSeconds.ToString() & "s")
                Sleep(waitSeconds * 10)
                If Not page.Click("name", "SubmitDraftAction") Then page.Click("name", "OkAction")
                Continue For
            End If

            If Not cashTried AndAlso errText.Contains("Collect Cash") Then
                cashTried = True
                If page.Click("xpath", "//input[contains(@value,'Collect Cash')] | //button[contains(.,'Collect Cash')]", True) Then Continue For
                Return errText & " | Collect Cash button not found"
            End If

            If errText.Contains("quantity is invalid") Then
                Return errText & " | " & MhcDrugSnapshot(page)
            End If

            If Not String.IsNullOrEmpty(errText) Then Return errText
            Sleep(2)
        Next

        TrialLog(claim, "submit poll ended " & OneLogLine(errText))
        TrialLog(claim, "submit gap after poll " & SubmitGap(page))
        Return errText
    End Function

    ' Names the controls on the computed page when SubmitDraftAction is not where the click looks.
    Private Function SubmitGap(page As IMhcPage) As String
        Dim buttons = ""
        Try
            Dim raw = page.Run(SubmitGapScript)
            buttons = If(raw Is Nothing, "", raw.ToString())
        Catch ex As Exception
            buttons = "script " & ex.Message
        End Try
        Dim last = page.TextOf("class", "LastMsg")
        Dim note = "url " & LogUrl(page.Url()) & " last [" & OneLogLine(last) & "] " & OneLogLine(buttons)
        Dim play = TryCast(page, PlaywrightMhcPage)
        If play IsNot Nothing Then note &= " " & play.SubmitGapExtra()
        If note.Length > 500 Then note = note.Substring(0, 500)
        Return note
    End Function

    Private Const SubmitGapScript As String =
        "function describe(el) {" &
        "var value = ((el.getAttribute('value') || el.innerText || '').replace(/\s+/g,' ').trim()).slice(0,30);" &
        "var hidden = el.offsetParent === null;" &
        "return (el.getAttribute('type') || el.tagName) + (hidden ? '/hidden' : '/shown') + (el.disabled ? '/disabled' : '') + ' ""' + value + '""';" &
        "}" &
        "var out = [];" &
        "function walk(doc, label) {" &
        "var nodes; try { nodes = [].slice.call(doc.querySelectorAll('input,button')); } catch (e) { out.push(label + ':blocked'); return; }" &
        "var want = ['SubmitDraftAction','OkAction','ComputeAction','SubmitAction','acknowledge'];" &
        "for (var i = 0; i < want.length; i++) {" &
        "var exact = nodes.filter(function(el){ return (el.getAttribute('name') || '') === want[i]; });" &
        "var loose = exact.length ? [] : nodes.filter(function(el){ return (el.getAttribute('name') || '').toLowerCase() === want[i].toLowerCase(); });" &
        "var hits = exact.length ? exact : loose;" &
        "if (!hits.length) { out.push(label + ' ' + want[i] + ':missing'); continue; }" &
        "out.push(label + ' ' + want[i] + (exact.length ? '' : ':case') + '=' + hits.map(describe).join(','));" &
        "}" &
        "var extra = nodes.filter(function(el){" &
        "var name = (el.getAttribute('name') || '');" &
        "var value = (el.getAttribute('value') || el.innerText || '');" &
        "var blob = (name + ' ' + value).toLowerCase();" &
        "if (want.indexOf(name) >= 0) return false;" &
        "return /submit|save|\bok\b/.test(blob);" &
        "});" &
        "if (extra.length) out.push(label + ' other=' + extra.slice(0,6).map(describe).join(','));" &
        "}" &
        "walk(document, 'top');" &
        "var n = window.frames.length;" &
        "for (var f = 0; f < n && f < 4; f++) {" &
        "try { walk(window.frames[f].document, 'frame' + f); } catch (e) { out.push('frame' + f + ':blocked'); }" &
        "}" &
        "return 'ready=' + document.readyState + ' ' + out.join(' | ');"

    Private Shared Function LogUrl(url As String) As String
        If String.IsNullOrEmpty(url) Then Return ""
        Dim q = url.IndexOf("?"c)
        If q >= 0 Then Return url.Substring(0, q)
        Return url
    End Function

    Private Shared Function OneLogLine(text As String) As String
        If String.IsNullOrWhiteSpace(text) Then Return "(empty)"
        Return text.Replace(vbCr, " ").Replace(vbLf, " ").Trim()
    End Function

    Private Function MhcPageExcerpt(html As String, marker As String) As String
        If String.IsNullOrEmpty(html) Then Return ""
        Dim flat = System.Text.RegularExpressions.Regex.Replace(html, "<script[\s\S]*?</script>", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        flat = System.Text.RegularExpressions.Regex.Replace(flat, "<[^>]+>", " ")
        flat = System.Text.RegularExpressions.Regex.Replace(flat, "\s+", " ").Trim()
        Dim at = flat.IndexOf(marker, StringComparison.OrdinalIgnoreCase)
        If at < 0 Then at = 0
        Dim take = Math.Min(220, flat.Length - at)
        If take <= 0 Then Return ""
        Return flat.Substring(at, take)
    End Function

    Private Function ReadMhcAmount(page As IMhcPage, fieldName As String) As Decimal
        Dim raw = page.Read("name", fieldName)
        If String.IsNullOrWhiteSpace(raw) Then Return 0D
        Dim n As Decimal
        If Decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, n) Then Return n
        If Decimal.TryParse(raw, n) Then Return n
        Return 0D
    End Function

    Private Function MhcDrugSnapshot(page As IMhcPage) As String
        Dim lines As New List(Of String)
        For i = 1 To 12
            Dim xp = $"//*[@id='drugTable']/tbody/tr[{i + 1}]"
            Dim name = page.Read("xpath", xp, "name", "drug_drugName")
            If String.IsNullOrWhiteSpace(name) Then Continue For
            Dim qty = page.Read("xpath", xp, "name", "drug_quantity")
            Dim price = page.Read("xpath", xp, "name", "drug_unitPrice")
            Dim maxQty = page.Read("xpath", xp, "name", "drug_maxQty")
            lines.Add(name & " qty " & qty & " max " & maxQty & " price " & price)
        Next
        If lines.Count = 0 Then Return "no drug rows left on the form"
        Return String.Join("; ", lines)
    End Function

#End Region

#Region "Visit ID & Helpers"

    Private Function GetMhcVisitNumber(page As IMhcPage, claim As ManagedCareClaim) As String
        Dim probeNote As String = ""
        Dim probed As String = ProbeMhcVisitNumber(page, claim, probeNote)
        SaveMhcVisitId(claim, probed, probeNote)
        If String.IsNullOrWhiteSpace(probed) Then Debug.WriteLine("MHC visit id missed " & claim.ID & " " & probeNote)
        Return probed
    End Function

    Friend Function CheckSubmittedVisit(ac As AspenChrome, claim As ManagedCareClaim) As String
        Dim visitNo = If(claim.TPAID, "").Trim()
        If visitNo = "" Then Return "no-visit-number"
        If Not OpenMhcSubmittedList(ac) Then Return "list-did-not-open"
        If MhcPageIsListError(ac) Then Return "list-error"
        If Not ac.selectDropOption(iType.Name, "key", "visitNo") Then Return "search-form"
        If Not ac.selectDropOption(iType.Name, "keyType", "E") Then Return "search-form"
        MhcSetSearchDate(ac, claim.VisitDate, claim.VisitDate)
        ac.setValue(iType.Name, "keyValue", visitNo, delay:=0)
        If Not ac.click(iType.Name, "SearchAction") Then Return "search-did-not-run"
        Sleep(10)
        If MhcPageIsListError(ac) Then Return "list-error"
        If Not MhcVisitLinkExists(ac, visitNo) Then Return "not-listed"
        If Not OpenMhcVisitEdit(ac, visitNo) Then Return "still-listed open-failed"
        For i = 1 To 10
            Sleep(5)
            If ac.findElement(iType.Name, "voidRemarks") IsNot Nothing Then Exit For
        Next
        If MhcPageIsListError(ac) Then Return "list-error"
        If MhcPageSaysRenCi(ac) Then Return "ren-ci"
        Dim company = MhcClaimCompany(ac)
        If company = "" Then company = If(claim.CompanyName, "").Trim()
        If company = "" Then company = "(unknown)"
        Return "still-listed " & company
    End Function

    Private Function MhcClaimCompany(ac As AspenChrome) As String
        Try
            Dim result = ac.jsExecute(
                "var text=(document.body.innerText||'').replace(/\s+/g,' ');" &
                "var m=text.match(/Group\/Company\s+(.{1,120})/i);" &
                "return m?m[1].trim():'';")
            Dim company = If(result, "").ToString().Replace(vbCr, " ").Replace(vbLf, " ").Trim()
            If company.Length > 80 Then company = company.Substring(0, 80)
            Return company
        Catch
            Return ""
        End Try
    End Function

    Private Function MhcPageIsListError(ac As AspenChrome) As Boolean
        Try
            Dim src = ac.chrome.PageSource
            If String.IsNullOrEmpty(src) Then Return False
            Return src.IndexOf("Error in preparing employee visit list", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                src.IndexOf("unexpected error", StringComparison.OrdinalIgnoreCase) >= 0
        Catch
            Return False
        End Try
    End Function

    Private Function MhcVisitLinkExists(ac As AspenChrome, visitNo As String) As Boolean
        For Each link In ac.chrome.FindElements(By.TagName("a"))
            Dim text = If(link.Text, "").Trim()
            Dim href = If(link.GetAttribute("href"), "")
            If Not String.Equals(text, visitNo, StringComparison.OrdinalIgnoreCase) Then Continue For
            If href.IndexOf("EmpVisitEdit", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
        Next
        Return False
    End Function

    Private Shared ReadOnly RenCiDoNotAttempt As HashSet(Of String) = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "EV17025833", "EV17025846", "EV17040277", "EV17040281", "EV17040292", "EV17040298",
        "EV17040324", "EV17040332", "EV17040390", "EV17040422", "EV17040424", "EV17059614",
        "EV17059620", "EV17059629", "EV17059630", "EV17059636", "EV17059650", "EV17059777",
        "EV17059778", "EV17059787", "EV17075009", "EV17075012", "EV17076516", "EV17076519",
        "EV17076520", "EV17089989", "EV17089995", "EV17090054", "EV17090055", "EV17091495"
    }

    Friend Function VoidSubmittedVisit(ac As AspenChrome, claim As ManagedCareClaim) As String
        Dim visitNo = If(claim.TPAID, "").Trim()
        If visitNo = "" Then Return "no visit number"
        If RenCiDoNotAttempt.Contains(visitNo) Then Return "ren ci left submitted"
        If Not OpenMhcSubmittedList(ac) Then Return "submitted list did not open"
        If Not ac.selectDropOption(iType.Name, "key", "visitNo") Then Return "search form"
        If Not ac.selectDropOption(iType.Name, "keyType", "E") Then Return "search form"
        MhcSetSearchDate(ac, claim.VisitDate, claim.VisitDate)
        ac.setValue(iType.Name, "keyValue", visitNo, delay:=0)
        If Not ac.click(iType.Name, "SearchAction") Then Return "search did not run"
        Sleep(10)
        If MhcPageIsListError(ac) Then Return "void failed: " & MhcVoidFailure(MhcPageText(ac))
        If Not OpenMhcVisitEdit(ac, visitNo) Then Return "not-listed"
        For i = 1 To 10
            Sleep(5)
            If ac.findElement(iType.Name, "voidRemarks") IsNot Nothing Then Exit For
            If i = 10 Then Return "edit page did not open"
        Next
        If ac.findElement(iType.Name, "VoidAction") Is Nothing Then
            LogMhcVoidDetail(claim, visitNo, "no-button", MhcVoidWhere(ac))
            Return "no void button"
        End If
        Dim pageVisit = MhcPageVisitNo(ac)
        If pageVisit <> "" AndAlso Not String.Equals(pageVisit, visitNo, StringComparison.OrdinalIgnoreCase) Then
            LogMhcVoidDetail(claim, visitNo, "mismatch", "page " & pageVisit & " " & MhcVoidWhere(ac))
            Return "visit mismatch"
        End If
        If MhcPageSaysRenCi(ac) Then
            LogMhcVoidDetail(claim, visitNo, "ren-ci", "left submitted")
            Return "ren ci left submitted"
        End If
        ac.setValue(iType.Name, "voidRemarks", "Incorrect Data Entry", delay:=0)
        Dim button = ac.findElement(iType.Name, "VoidAction")
        Dim clickError = ""
        Try
            ac.chrome.Manage().Timeouts().PageLoad = TimeSpan.FromSeconds(5)
            If button IsNot Nothing Then button.Click()
        Catch ex As Exception
            clickError = ex.GetType().Name & ": " & ex.Message
        Finally
            Try
                ac.chrome.Manage().Timeouts().PageLoad = TimeSpan.FromSeconds(240)
            Catch
            End Try
        End Try
        If clickError <> "" Then LogMhcVoidDetail(claim, visitNo, "click", clickError)
        Dim alertText = MhcAnswerVoidConfirm(ac, visitNo)
        If alertText <> "" Then LogMhcVoidDetail(claim, visitNo, "confirm", alertText)
        If alertText <> "" AndAlso alertText.IndexOf(visitNo, StringComparison.OrdinalIgnoreCase) < 0 Then Return "confirm was not for this visit: " & alertText
        Dim lastPage = ""
        For i = 1 To 10
            Sleep(5)
            Dim src = ""
            Try
                src = ac.chrome.PageSource
            Catch ex As Exception
                LogMhcVoidDetail(claim, visitNo, "page-read", ex.GetType().Name & ": " & ex.Message)
            End Try
            If src <> "" Then lastPage = src
            If MhcVoidConfirmed(src) Then
                LogMhcVoidPage(claim, visitNo, MhcVoidNotice(src))
                Return ""
            End If
            If src.IndexOf("ERR_CONNECTION_RESET", StringComparison.OrdinalIgnoreCase) >= 0 OrElse src.IndexOf("chrome-error://", StringComparison.OrdinalIgnoreCase) >= 0 Then
                Return "void failed: ERR_CONNECTION_RESET " & MhcVoidWhere(ac)
            End If
            If src.IndexOf("csrf detected", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "session: csrf detected"
        Next
        Dim failure = MhcVoidFailure(lastPage)
        LogMhcVoidDetail(claim, visitNo, "failed", failure & " " & MhcVoidWhere(ac))
        Return "void failed: " & failure
    End Function

    Private Function MhcPageText(ac As AspenChrome) As String
        Try
            Return ac.chrome.PageSource
        Catch
            Return ""
        End Try
    End Function

    Private Function MhcVoidFailure(pageSource As String) As String
        If String.IsNullOrEmpty(pageSource) Then Return "no page"
        Dim text = System.Text.RegularExpressions.Regex.Replace(pageSource, "(?is)<script\b.*?</script>|<style\b.*?</style>", " ")
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", " ")
        text = System.Text.RegularExpressions.Regex.Replace(text, "&nbsp;", " ")
        text = System.Text.RegularExpressions.Regex.Replace(text, "\s+", " ").Trim()
        Dim unexpected = System.Text.RegularExpressions.Regex.Match(text, "(?i)System has encountered an unexpected error.{0,180}")
        If unexpected.Success Then Return unexpected.Value.Trim()
        Dim preparing = System.Text.RegularExpressions.Regex.Match(text, "(?i)Error in preparing [^.]{0,120}")
        If preparing.Success Then Return preparing.Value.Trim()
        If text.IndexOf("ERR_CONNECTION_RESET", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "ERR_CONNECTION_RESET"
        If text.IndexOf("Employee Visit Edit", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "still on the edit page"
        If text.Length > 160 Then text = text.Substring(0, 160)
        Return text
    End Function

    Private Function MhcPageSaysRenCi(ac As AspenChrome) As Boolean
        Try
            Dim src = ac.chrome.PageSource
            Return src IsNot Nothing AndAlso src.IndexOf("REN CI HOSPITAL", StringComparison.OrdinalIgnoreCase) >= 0
        Catch
            Return False
        End Try
    End Function

    Private Sub LogMhcVoidDetail(claim As ManagedCareClaim, visitNo As String, stage As String, detail As String)
        Dim text = If(detail, "").Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        Dim tokenMark = "OWASP_CSRFTOKEN="
        text = System.Text.RegularExpressions.Regex.Replace(text, tokenMark & "[^& ]+", tokenMark & "...")
        If text.Length > 2000 Then text = text.Substring(0, 2000)
        Logger.Log(If(claim.Scheme, "01"), claim.StoreID, "VoidDetail " & visitNo & " " & stage & " " & text)
    End Sub

    Private Function MhcVoidWhere(ac As AspenChrome) As String
        Dim url = ""
        Dim title = ""
        Try
            url = ac.chrome.Url
        Catch
        End Try
        Try
            title = ac.chrome.Title
        Catch
        End Try
        Return "url=" & url & " title=" & title
    End Function

    Private Function MhcVoidFormSnapshot(ac As AspenChrome) As String
        Try
            Dim result = ac.jsExecute(
                "var form=document.forms.visit_form||document.querySelector('form');" &
                "if(!form) return 'no-form';" &
                "var total=0, biggest=[];" &
                "for(var i=0;i<form.elements.length;i++){" &
                "  var el=form.elements[i]; if(!el.name) continue;" &
                "  var n=(el.value||'').length; total+=n; biggest.push(el.name+'='+n);" &
                "}" &
                "biggest.sort(function(a,b){ return parseInt(b.split('=')[1],10)-parseInt(a.split('=')[1],10); });" &
                "var remarks=document.querySelector('[name=voidRemarks]');" &
                "return 'action='+form.action+' method='+form.method+' fields='+form.elements.length+' bytes='+total+" &
                "' remarksLen='+(remarks&&remarks.value?remarks.value.length:0)+" &
                "' biggest='+biggest.slice(0,6).join(',');")
            Return If(result, "").ToString()
        Catch ex As Exception
            Return "snapshot " & ex.Message
        End Try
    End Function

    Private Sub LogMhcVoidPage(claim As ManagedCareClaim, visitNo As String, notice As String)
        Dim text = If(notice, "").Replace(vbCr, " ").Replace(vbLf, " ").Trim()
        If text.Length > 160 Then text = text.Substring(0, 160)
        If text = "" Then text = "(no banner)"
        Logger.Log(If(claim.Scheme, "01"), claim.StoreID, "VoidPage " & visitNo & " " & text)
    End Sub

    Private Function OpenMhcSubmittedList(page As IMhcPage) As Boolean
        If page.Has("name", "SearchAction") AndAlso page.Has("name", "keyValue") Then Return True
        If Not page.ClickLink("View Submitted Visits") Then
            Dim clicked = page.Run(
                "var links=document.querySelectorAll('a');" &
                "for (var i=0;i<links.length;i++) {" &
                "  var t=(links[i].innerText||'').replace(/\s+/g,' ').trim();" &
                "  if (t.indexOf('View Submitted Visits')<0) continue;" &
                "  links[i].click(); return 'go';" &
                "}" &
                "return 'missing';")
            If clicked Is Nothing OrElse clicked.ToString() <> "go" Then Return False
        End If
        Return page.Has("name", "SearchAction", 12)
    End Function

    Private Function OpenMhcSubmittedList(ac As AspenChrome) As Boolean
        If ac.findElement(iType.Name, "SearchAction") IsNot Nothing AndAlso ac.findElement(iType.Name, "keyValue") IsNot Nothing Then Return True
        Dim links = ac.chrome.FindElements(By.PartialLinkText("View Submitted Visits"))
        If links Is Nothing OrElse links.Count = 0 Then Return False
        Try
            links(0).Click()
        Catch
        End Try
        For i = 1 To 10
            Sleep(5)
            If ac.findElement(iType.Name, "SearchAction") IsNot Nothing Then Return True
        Next
        Return False
    End Function

    Private Function OpenMhcVisitEdit(ac As AspenChrome, visitNo As String) As Boolean
        For Each link In ac.chrome.FindElements(By.TagName("a"))
            Dim text = If(link.Text, "").Trim()
            Dim href = If(link.GetAttribute("href"), "")
            If Not String.Equals(text, visitNo, StringComparison.OrdinalIgnoreCase) Then Continue For
            If href.IndexOf("EmpVisitEdit", StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            Try
                link.Click()
            Catch
            End Try
            Return True
        Next
        Return False
    End Function

    Private Function MhcPageVisitNo(ac As AspenChrome) As String
        Try
            Dim result = ac.jsExecute("var nodes=document.querySelectorAll('[name=visitNo]'); for (var i=0;i<nodes.length;i++) { if (nodes[i].value) return nodes[i].value; } return '';")
            Return If(result, "").ToString().Trim()
        Catch
            Return ""
        End Try
    End Function

    Private Function MhcVoidNotice(pageSource As String) As String
        If String.IsNullOrEmpty(pageSource) Then Return ""
        Dim text = System.Text.RegularExpressions.Regex.Replace(pageSource, "(?is)<script\b.*?</script>|<style\b.*?</style>", " ")
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", " ")
        text = System.Text.RegularExpressions.Regex.Replace(text, "\s+", " ").Trim()
        Dim hit = System.Text.RegularExpressions.Regex.Match(text, "(?i)\d*\s*employee visit\s+\S[^.]{0,80}")
        If hit.Success Then Return hit.Value.Trim()
        hit = System.Text.RegularExpressions.Regex.Match(text, "(?i).{0,40}\b(void\w*|updat\w*|cannot|unable|not allowed)\b.{0,40}")
        If hit.Success Then Return hit.Value.Trim()
        Return ""
    End Function

    Private Function MhcVoidConfirmed(pageSource As String) As Boolean
        If String.IsNullOrEmpty(pageSource) Then Return False
        Return pageSource.IndexOf("employee visit voided", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
            pageSource.IndexOf("employee visit updated", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Function MhcAnswerVoidConfirm(ac As AspenChrome, visitNo As String) As String
        Try
            Dim alert = ac.chrome.SwitchTo().Alert()
            Dim text = If(alert.Text, "")
            If text.IndexOf(visitNo, StringComparison.OrdinalIgnoreCase) >= 0 Then
                alert.Accept()
            Else
                alert.Dismiss()
            End If
            Return text
        Catch
            Return ""
        End Try
    End Function

    Friend Function ProbeMhcVisitNumber(page As IMhcPage, claim As ManagedCareClaim, ByRef note As String) As String
        Try
            
            
            Dim result = page.RunAsync(
                MhcVisitProbeScript,
                If(claim.Scheme = "01I", "", If(claim.NRIC, "")).Trim(),
                If(claim.MemberID, "").Trim(),
                If(claim.PatientName, ""),
                claim.VisitDate.ToString("dd"),
                claim.VisitDate.ToString("MM"),
                claim.VisitDate.ToString("yyyy"))
            If result Is Nothing Then
                note = "no result"
                Return ""
            End If
            Dim payload = JObject.Parse(result.ToString())
            note = If(payload("note")?.ToString(), "")
            Dim vn = If(payload("vn")?.ToString(), "").Trim()
            Debug.WriteLine("MHC visit probe: " & note & If(vn = "", "", " " & vn))
            Return vn
        Catch ex As Exception
            note = ex.Message
            NoteMhc(claim, "ProbeMhcVisitNumber", ex)
            Return ""
        End Try
    End Function

    Private Sub SaveMhcVisitId(claim As ManagedCareClaim, tpaId As String, note As String)
        If claim Is Nothing Then Return
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("
                    INSERT INTO mnc.MHCVisitId
                        (SeenAt, StoreId, Scheme, ClaimId, VisitDate, TpaId, Note)
                    VALUES
                        (SYSDATETIME(), @StoreId, @Scheme, @ClaimId, @VisitDate, @TpaId, @Note)", cn)
                    cm.Parameters.AddWithValue("@StoreId", claim.StoreID)
                    cm.Parameters.AddWithValue("@Scheme", If(claim.Scheme, CType(DBNull.Value, Object)))
                    cm.Parameters.AddWithValue("@ClaimId", claim.ID)
                    cm.Parameters.AddWithValue("@VisitDate", claim.VisitDate.Date)
                    cm.Parameters.AddWithValue("@TpaId", If(String.IsNullOrWhiteSpace(tpaId), CType(DBNull.Value, Object), tpaId.Trim()))
                    cm.Parameters.AddWithValue("@Note", If(String.IsNullOrWhiteSpace(note), CType(DBNull.Value, Object), note))
                    cn.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
        Catch ex As Exception
            Debug.WriteLine("MHC visit id save " & ex.Message)
            NoteMhc(claim, "SaveMhcVisitId", ex)
        End Try
    End Sub

    Private Shared ReadOnly MhcVisitProbeScript As String =
"var done = arguments[arguments.length - 1];" &
"var nric = (arguments[0] || '').trim();" &
"var memberId = (arguments[1] || '').trim();" &
"var patientName = arguments[2] || '';" &
"var patient = patientName.toUpperCase();" &
"var day = arguments[3], month = arguments[4], year = arguments[5];" &
"if (memberId && nric && memberId.toUpperCase() === nric.toUpperCase()) memberId = '';" &
"var stopped = false;" &
"function token() {" &
"  var el = document.querySelector('input[name=""OWASP_CSRFTOKEN""]');" &
"  if (el && el.value) return el.value;" &
"  var q = (location.search || '').match(/OWASP_CSRFTOKEN=([A-Z0-9-]+)/);" &
"  if (q) return q[1];" &
"  var m = document.documentElement.innerHTML.match(/OWASP_CSRFTOKEN=([A-Z0-9-]+)/);" &
"  return m ? m[1] : '';" &
"}" &
"function finish(note, vn) { stopped = true; done(JSON.stringify({note: note || '', vn: vn || ''})); }" &
"function rowsFrom(html) {" &
"  var out = [], seen = {}, m;" &
"  function textOf(s) { return (s || '').replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim(); }" &
"  function add(vn, date, name, kind) {" &
"    vn = (vn || '').trim();" &
"    if (!vn || seen[vn]) return;" &
"    seen[vn] = 1;" &
"    out.push({vn: vn, date: (date || '').trim(), name: name || '', kind: (kind || '').toUpperCase()});" &
"  }" &
"  var reAttr = new RegExp('<' + 'tr[^>]*data-visit-no=""([^""]*)""[^>]*data-visit-date=""([^""]*)""[^>]*>([\\s\\S]*?)</' + 'tr>', 'g');" &
"  while ((m = reAttr.exec(html))) {" &
"    var anchors = m[3].match(new RegExp('<' + 'a\\b[^>]*>([\\s\\S]*?)</' + 'a>', 'g')) || [];" &
"    add(m[1], m[2], anchors.length >= 4 ? textOf(anchors[3]) : '', anchors.length >= 3 ? textOf(anchors[2]) : '');" &
"  }" &
"  var reAudit = new RegExp(""<tr\\b[^>]*checkClaimAudit\\(\\s*'([^']*)'\\s*,\\s*'([^']*)'\\s*,\\s*'([^']*)'\\s*,\\s*'([^']*)'\\s*\\)[^>]*>([\\s\\S]*?)</tr>"", ""g"");" &
"  while ((m = reAudit.exec(html))) {" &
"    var anchors2 = m[5].match(new RegExp('<' + 'a\\b[^>]*>([\\s\\S]*?)</' + 'a>', 'g')) || [];" &
"    add(m[2], m[3], anchors2.length >= 4 ? textOf(anchors2[3]) : '', anchors2.length >= 3 ? textOf(anchors2[2]) : '');" &
"  }" &
"  return out;" &
"}" &
"function nameWords(s) {" &
"  var drop = {MR:1,MRS:1,MDM:1,MS:1,MISS:1,DR:1,BIN:1,BTE:1,BINTE:1,BINTI:1,SO:1,DO:1,AL:1,AP:1};" &
"  var parts = (s || '').toUpperCase().replace(/[^A-Z0-9]+/g, ' ').split(' ');" &
"  var out = [];" &
"  for (var i = 0; i < parts.length; i++) {" &
"    var w = parts[i];" &
"    if (w.length >= 2 && !drop[w]) out.push(w);" &
"  }" &
"  return out;" &
"}" &
"function namesClose(a, b) {" &
"  var wa = nameWords(a), wb = nameWords(b);" &
"  if (!wa.length || !wb.length) return false;" &
"  var shorter = wa.length <= wb.length ? wa : wb;" &
"  var longer = wa.length <= wb.length ? wb : wa;" &
"  if (shorter.length >= 2) {" &
"    var bag = {};" &
"    for (var i = 0; i < longer.length; i++) bag[longer[i]] = 1;" &
"    var all = true;" &
"    for (var j = 0; j < shorter.length; j++) if (!bag[shorter[j]]) { all = false; break; }" &
"    if (all) return true;" &
"  }" &
"  var sa = wa.join(''), sb = wb.join('');" &
"  var sl = Math.min(sa.length, sb.length), ln = Math.max(sa.length, sb.length);" &
"  if (sl < 8 || sl / ln < 0.6) return false;" &
"  return sa.indexOf(sb) >= 0 || sb.indexOf(sa) >= 0;" &
"}" &
"function choose(cands) {" &
"  if (cands.length === 1) return cands[0].vn;" &
"  var visits = [];" &
"  for (var i = 0; i < cands.length; i++) if (cands[i].kind === 'VISIT') visits.push(cands[i]);" &
"  return visits.length === 1 ? visits[0].vn : '';" &
"}" &
"function oneEditApart(a, b) {" &
"  if (!a || !b || a.length < 4 || b.length < 4) return false;" &
"  var delta = a.length - b.length;" &
"  if (Math.abs(delta) > 1) return false;" &
"  if (delta === 0) {" &
"    var diffs = 0;" &
"    for (var i = 0; i < a.length; i++) {" &
"      if (a.charAt(i) !== b.charAt(i)) { diffs++; if (diffs > 1) return false; }" &
"    }" &
"    return diffs === 1;" &
"  }" &
"  var longer = delta > 0 ? a : b;" &
"  var shorter = delta > 0 ? b : a;" &
"  var iL = 0, iS = 0, skipped = false;" &
"  while (iL < longer.length && iS < shorter.length) {" &
"    if (longer.charAt(iL) === shorter.charAt(iS)) { iL++; iS++; }" &
"    else if (skipped) return false;" &
"    else { skipped = true; iL++; }" &
"  }" &
"  return true;" &
"}" &
"function nearName(portalName, claimName) {" &
"  var portalWords = nameWords(portalName), claimWords = nameWords(claimName);" &
"  if (!portalWords.length || !claimWords.length) return false;" &
"  for (var i = 0; i < portalWords.length; i++) {" &
"    var found = false;" &
"    for (var j = 0; j < claimWords.length; j++) {" &
"      if (portalWords[i] === claimWords[j] || oneEditApart(portalWords[i], claimWords[j])) { found = true; break; }" &
"    }" &
"    if (!found) return false;" &
"  }" &
"  return true;" &
"}" &
"function pick(rows, requireName) {" &
"  var want = day + '/' + month + '/' + year, dated = [], named = [];" &
"  for (var i = 0; i < rows.length; i++) if (rows[i].date === want) dated.push(rows[i]);" &
"  for (var k = 0; k < dated.length; k++) if (namesClose(dated[k].name, patient) || nearName(dated[k].name, patient)) named.push(dated[k]);" &
"  if (named.length) return choose(named);" &
"  if (!requireName && dated.length === 1) return dated[0].vn;" &
"  return requireName ? '' : choose(dated);" &
"}" &
"function listUrl() {" &
"  var host = location.hostname || '';" &
"  if (host.indexOf('pcpcare.com') >= 0) return 'https://www.pcpcare.com/pcpcare/ClinicIECAvivaEmpVisitListSubmit.ec';" &
"  if (host.indexOf('myglobalbenefit.com') >= 0) return 'https://www.myglobalbenefit.com/ClinicIECAvivaEmpVisitListSubmit.ec';" &
"  if (host.indexOf('aiaclinic.com') >= 0) return new URL('ClinicIECAIAEmpVisitListSubmit.ec', location.href).href;" &
"  return new URL('ClinicEmpVisitPlusAListSubmit.ec', location.href).href;" &
"}" &
"function search(key, value) {" &
"  var csrf = token();" &
"  if (!csrf) return Promise.resolve('NOCSRF');" &
"  var body = 'fromDateDay=' + day + '&fromDateMonth=' + month + '&fromDateYear=' + year" &
"    + '&toDateDay=' + day + '&toDateMonth=' + month + '&toDateYear=' + year" &
"    + '&key=' + key + '&keyType=C&keyValue=' + encodeURIComponent(value)" &
"    + '&SearchAction=Search&format_DateTime=' + encodeURIComponent('DD/MM/YYYY')" &
"    + '&OWASP_CSRFTOKEN=' + encodeURIComponent(csrf);" &
"  return fetch(listUrl(), {" &
"    method: 'POST', credentials: 'include'," &
"    headers: {'Content-Type': 'application/x-www-form-urlencoded'}, body: body" &
"  }).then(function(r){ return r.text(); });" &
"}" &
"function attempt(key, value, label, requireName) {" &
"  if (!value) return Promise.resolve(false);" &
"  return search(key, value).then(function(html) {" &
"    if (stopped) return true;" &
"    if (html === 'NOCSRF' || /csrf detected/i.test(html)) { finish('csrf', ''); return true; }" &
"    if (/rate limit/i.test(html)) { finish('rate', ''); return true; }" &
"    var vn = pick(rowsFrom(html), requireName || key === 'patientName');" &
"    if (vn) { finish(label, vn); return true; }" &
"    return false;" &
"  });" &
"}" &
"function nextStart(html, seen) {" &
"  var amp = '&' + 'amp;';" &
"  var flat = html.split(amp).join('&');" &
"  var m = flat.match(/keepSearch=Y&start=(\d+)/i);" &
"  var start = m ? m[1] : '';" &
"  if (!start || seen[start]) return '';" &
"  seen[start] = 1;" &
"  return start;" &
"}" &
"function pageUrl(start) {" &
"  var host = location.hostname || '';" &
"  var page;" &
"  if (host.indexOf('pcpcare.com') >= 0) page = 'https://www.pcpcare.com/pcpcare/ClinicIECAvivaEmpVisitList.ec';" &
"  else if (host.indexOf('myglobalbenefit.com') >= 0) page = 'https://www.myglobalbenefit.com/ClinicIECAvivaEmpVisitList.ec';" &
"  else if (host.indexOf('aiaclinic.com') >= 0) page = new URL('ClinicIECAIAEmpVisitList.ec', location.href).href.split('?')[0];" &
"  else page = new URL('ClinicEmpVisitPlusAList.ec', location.href).href.split('?')[0];" &
"  return page + '?keepSearch=Y&start=' + start;" &
"}" &
"function gather(html, rows, seen) {" &
"  var more = rowsFrom(html);" &
"  for (var i = 0; i < more.length; i++) rows.push(more[i]);" &
"  var start = nextStart(html, seen);" &
"  if (!start || rows.length >= 500) return Promise.resolve(rows);" &
"  return fetch(pageUrl(start), {credentials:'include'}).then(function(r){ return r.text(); }).then(function(html2) {" &
"    return gather(html2, rows, seen);" &
"  });" &
"}" &
"function visitsOnDay() {" &
"  return search('patientName', '').then(function(html) {" &
"    if (html === 'NOCSRF' || /csrf detected/i.test(html)) { finish('csrf', ''); return null; }" &
"    if (/rate limit/i.test(html)) { finish('rate', ''); return null; }" &
"    return gather(html, [], {});" &
"  });" &
"}" &
"try {" &
"  attempt('patientNric', nric, 'nric', false).then(function() {" &
"    if (stopped) return;" &
"    return attempt('patientNric', memberId, 'member', true);" &
"  }).then(function() {" &
"    if (stopped || !patientName) return;" &
"    return visitsOnDay().then(function(rows) {" &
"      if (stopped || !rows) return;" &
"      var vn = pick(rows, true);" &
"      if (vn) finish('name', vn);" &
"    });" &
"  }).then(function() {" &
"    if (!stopped) finish('none', '');" &
"  }).catch(function(e){ finish('ERR ' + e, ''); });" &
"} catch (e) { finish('ERR ' + e, ''); }"

    Private Function MhcNricBoxValue(claim As ManagedCareClaim) As String
        If claim Is Nothing Then Return ""
        If claim.Scheme = "01I" Then Return If(claim.MemberID, "").Trim()
        Return If(claim.NRIC, "").Trim()
    End Function

    Private Sub MhcSetSearchDate(ac As AspenChrome, startDate As Date, endDate As Date)
        MhcSetDateParts(ac, "fromDate", startDate)
        MhcSetDateParts(ac, "toDate", endDate)
    End Sub

    Private Sub MhcSetDateParts(ac As AspenChrome, prefix As String, d As Date)
        ac.setValueJs(iType.Name, prefix & "Day", d.ToString("dd"))
        ac.setValueJs(iType.Name, prefix & "Month", d.ToString("MM"))
        ac.setValueJs(iType.Name, prefix & "Year", d.ToString("yyyy"))
    End Sub

    Private Shared Function CellText(cells As String(), index As Integer) As String
        If cells Is Nothing OrElse index < 0 OrElse index >= cells.Length Then Return ""
        Return If(cells(index), "").Trim()
    End Function

    Private Function FindColumnIndex(headers As List(Of String), ParamArray candidates() As String) As Integer
        For Each c In candidates
            Dim idx = headers.FindIndex(Function(h) h.Contains(c.ToUpperInvariant()))
            If idx >= 0 Then Return idx
        Next
        Return -1
    End Function

#End Region

End Class
