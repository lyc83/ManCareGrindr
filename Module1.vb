Imports System.Data.SqlClient
Imports System.Text
Imports System.Text.RegularExpressions
Imports Google.Apis.Auth.OAuth2
Imports Google.Apis.Gmail.v1
Imports Google.Apis.Services
Imports System.Threading
Imports gd = Google.Apis.Gmail.v1.Data
Imports ManCareGrindr.AspenChrome
Imports System.Security.Cryptography
Imports System.Runtime.CompilerServices

Module Module1
    Public Const NL As String = vbCrLf
    Public groups As List(Of ManagedCareGroup)
    Public schemes As List(Of ManagedCareScheme)
    Public stores As List(Of Store)
    Public logins As List(Of ManagedCareLogin)
    Public details As List(Of ManagedCareDetail)
    Public regexs As List(Of ManagedCareRegex)
    Public mhcDiagMap As List(Of DiagnosisMHCMap)
    Public mhcDrugMap As List(Of DrugMHCMap)
    Public mhcProcMap As List(Of ProcedureMHCMap)
    Public fhnDiagMap As List(Of DiagnosisFHNMap)
    Public fhnDrugMap As List(Of DrugFHNMap)
    Public fhnProcMap As List(Of ProcedureFHNMap)

    Public items As List(Of Item)
    Public pubhols As List(Of PublicHoliday)
    Public fhnDiags As List(Of DiagnosisFHN)

    Public Property unclaimableItemIDs As Integer() = {1045, 1046, 1157, 1211, 1225, 1679, 3086, 3133, 3175, 3934, 6304, 6305}

    Public Function UnclaimableItemFilter() As String
        If unclaimableItemIDs Is Nothing OrElse unclaimableItemIDs.Length = 0 Then Return ""
        Return " AND i.ID NOT IN (" & String.Join(",", unclaimableItemIDs) & ")"
    End Function
    Public Property schemesMHC As String() = {"01A", "01B", "01C", "01D", "01E", "01F", "01G", "01H", "01I", "01J", "01K"}
    Public Const MaxClaimStoreId As Integer = 28
    Public Property connPROD As String = "Data Source=aspendb.dyndns.biz;Database=PROD;uid=ACM_Admin;pwd=sw33td34l5@a5p3n;Connection Timeout=60"
    Public Property listPH As List(Of Date)
    Public Sub PopulateRefTables()
        groups = GetAll(Of ManagedCareGroup)()
        schemes = GetAllWithInclude(Of ManagedCareScheme)("ManagedCareGroup", "ManagedCareRegex", "ManagedCareDetail")
        'stores = GetAll(Of Store)("AutoManagedCare", True)
        'stores = GetAll(Of Store)("AutoManagedCare", True).Where(Function(x) {3}.Contains(x.ID)).ToList
        'stores = GetAll(Of Store)("AutoManagedCare", True).Where(Function(x) {13, 4, 11}.Contains(x.ID)).ToList
        'stores = GetAll(Of Store)("AutoManagedCare", True).Where(Function(x) {8, 9, 10, 11, 12, 13, 14, 15, 16, 17}.Contains(x.ID)).ToList
        stores = GetAll(Of Store)("AutoManagedCare", True).Where(Function(x) x.ID <= MaxClaimStoreId).ToList
        'stores = GetAll(Of Store)("AutoManagedCare", True).Where(Function(x) x.ID > 20).ToList
        Dim storeIDs As List(Of Integer) = stores.Select(Function(s) s.ID).ToList

        logins = GetAll(Of ManagedCareLogin)("IsEnabled", True).Where(Function(l) storeIDs.Contains(l.StoreID)).OrderBy(Function(x) x.ManagedCareNumber).ToList
        'logins = GetAll(Of ManagedCareLogin)("IsEnabled", True).OrderBy(Function(x) x.ManagedCareNumber).ToList
        details = GetAll(Of ManagedCareDetail)()
        regexs = GetAll(Of ManagedCareRegex)()
        ReloadMhcMaps()
        fhnDiagMap = GetAllWithInclude(Of DiagnosisFHNMap)("DiagnosisFHN")
        fhnDrugMap = GetAllWithInclude(Of DrugFHNMap)("DrugFHN")
        fhnProcMap = GetAllWithInclude(Of ProcedureFHNMap)("ProcedureFHN")
        fhnDiags = GetAll(Of DiagnosisFHN)()
        items = GetAll(Of Item)()
        pubhols = GetAll(Of PublicHoliday)()
    End Sub

    Public Sub ReloadMhcMaps()
        mhcDiagMap = GetAllWithInclude(Of DiagnosisMHCMap)("DiagnosisMHC")
        mhcDrugMap = GetAllWithInclude(Of DrugMHCMap)("DrugMHC")
        mhcProcMap = GetAllWithInclude(Of ProcedureMHCMap)("ProcedureMHC")
    End Sub

    Public Function IsPubHol(dt As DateTime) As Boolean
        Return pubhols.Any(Function(x) x.Date = dt.Date)
    End Function
    Public Function IsLateHours(dt As DateTime) As Boolean
        Select Case Weekday(dt, FirstDayOfWeek.Monday)
            Case 1, 2, 3, 4, 5
                If DatePart(DateInterval.Hour, dt) >= 21 Then Return True Else Return False
            Case 6, 7  'These are considered Weekend, not LateHour under MHC
                Return False
        End Select
        Return False
    End Function
    Public Function IsWeekend(dt As DateTime) As Boolean
        Select Case Weekday(dt, FirstDayOfWeek.Monday)
            Case 6, 7
                Return True
            Case Else
                Return False
        End Select
        Return False
    End Function


    Class FHNTransactionEntry
        Public ItemID As Integer
        Public ItemType As Integer
        Public OurPrice As Decimal
        Public OurQuantity As Double
        Public ItemCode As String
        Public ItemName As String
        Public fID As Integer
        Public fFHNID As Integer
        Public fItemName As String
        Public fPrice As Decimal
        Public fContractPrice As Decimal
        Public DrugUnit As String
        Public Quantity As Double
        Public DrugDiag As String
    End Class


    Class StreetDirectoryInfo
        Private ADDRESS As String
        Private BLK_NO As String
        Private BUILDING As String
        Private LATITUDE As Decimal
        Private LONGITUDE As Decimal
        Private POSTAL As String
        Private ROAD_NAME As String
    End Class




    Public Class FHNService
        Public Property cat As Integer
        Public Property contractPrice As Decimal
        Public Property name As String
        Public Property price As Decimal
        Public Property serviceId As Integer
    End Class








    Public Class FHNVisitPack
        Public Property page As Integer
        Public Property records As Integer
        Public Property total As Integer
        Public Property visitList As List(Of FHNVisit)
    End Class

    Public Class FHNVisit
        Public Property amt As Decimal
        Public Property companyName As String
        Public Property maskedPatientNatlIdn As String
        Public Property patientName As String
        Public Property patientStaffIdn As String
        Public Property primaryDiagnosisDesc As String
        Public Property providerName As String
        Public Property schemeName As String
        Public Property statusDescr As String
        Public Property visitDate As Date
        Public Property visitId As String
        Public Sub Save(storeID As Integer)
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("[add_FHNVisit]", cn)
                    cm.CommandType = CommandType.StoredProcedure
                    cm.Connection.Open()
                    cm.Parameters.AddWithValue("@amount", amt)
                    cm.Parameters.AddWithValue("@storeID", storeID)
                    cm.Parameters.AddWithValue("@companyName", If(companyName, ""))
                    cm.Parameters.AddWithValue("@maskedPatientNatlIdn", If(maskedPatientNatlIdn, ""))
                    cm.Parameters.AddWithValue("@patientName", If(patientName, ""))
                    cm.Parameters.AddWithValue("@patientStaffIdn", If(patientStaffIdn, ""))
                    cm.Parameters.AddWithValue("@primaryDiagnosisDesc", If(primaryDiagnosisDesc, ""))
                    cm.Parameters.AddWithValue("@providerName", If(providerName, ""))
                    cm.Parameters.AddWithValue("@schemeName", If(schemeName, ""))
                    cm.Parameters.AddWithValue("@statusDescr", If(statusDescr, ""))
                    cm.Parameters.AddWithValue("@visitDate", visitDate)
                    cm.Parameters.AddWithValue("@visitId", If(visitId, ""))
                    cm.ExecuteNonQuery()
                End Using

            End Using
        End Sub
    End Class

    Public Class PHIPatient
        Public PatientID As String
        Public PatientName As String
        Public EmployeeName As String
        Public CompanyName As String
        Public StartDate As Date?
        Public EndDate As Date?
        Public Remarks As String
        Public Sub Save()
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("[add_PHIPatient]", cn)
                    cm.CommandType = CommandType.StoredProcedure
                    cm.Parameters.AddWithValue("@patientID", PatientID)
                    cm.Parameters.AddWithValue("@patientName", PatientName)
                    cm.Parameters.AddWithValue("@employeeName", EmployeeName)
                    cm.Parameters.AddWithValue("@companyName", CompanyName)
                    cm.Parameters.AddWithValue("@startDate", StartDate)
                    cm.Parameters.AddWithValue("@endDate", EndDate)
                    cm.Parameters.AddWithValue("@remarks", Remarks)
                    cm.Connection.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
        End Sub
    End Class


    Public Sub savePP(listpp As List(Of PHIPatient))
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("", cn)
                cm.Connection.Open()

                Dim str As String = "INSERT INTO PHIPatient (PatientID, PatientName, EmployeeName, CompanyName, StartDate, EndDate, Remarks) VALUES @@list"
                Dim vstr As String = "('@patientID', '@patientName', '@employeeName', '@companyName', @startDate, @endDate, '@remarks')"
                Dim listv As New List(Of String)
                Dim count As Integer = 0
                For Each pp In listpp
                    Dim startDateString As String = "NULL"
                    Dim endDateString As String = "NULL"
                    If pp.StartDate IsNot Nothing Then startDateString = "'" & CDate(pp.StartDate).ToString("yyyy-MM-dd") & "'"
                    If pp.EndDate <> DateTime.MinValue Then endDateString = "'" & CDate(pp.EndDate).ToString("yyyy-MM-dd") & "'"
                    Dim v As String = vstr.Replace("@patientID", pp.PatientID).
                        Replace("@patientName", pp.PatientName.Replace("'", "''")).
                        Replace("@employeeName", pp.EmployeeName.Replace("'", "''")).
                        Replace("@companyName", pp.CompanyName).
                        Replace("@startDate", startDateString).
                        Replace("@endDate", endDateString).
                        Replace("@remarks", pp.Remarks)
                    listv.Add(v)
                    count += 1
                    If count >= 1000 Then
                        cm.CommandText = str.Replace("@@list", JoinStuff("," & vbCrLf, listv.ToArray))
                        cm.ExecuteNonQuery()
                        listv = New List(Of String)
                        count = 0
                    End If
                Next

                If listv.Count > 0 Then
                    cm.CommandText = str.Replace("@@list", JoinStuff("," & vbCrLf, listv.ToArray))
                    Try
                        cm.ExecuteNonQuery()
                    Catch ex As Exception
                        MsgBox(ex.Message)
                    End Try
                End If
            End Using
        End Using
    End Sub

    Public Sub SaveContractOwner(claimId As Integer, contractOwner As String)
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("", cn)
                cm.Connection.Open()

                ' Check if a record already exists for the ClaimID
                cm.CommandText = "SELECT COUNT(*) FROM mnc.FHNContractOwner WHERE ClaimID = @ClaimID"
                cm.Parameters.AddWithValue("@ClaimID", claimId)
                Dim count As Integer = CInt(cm.ExecuteScalar())

                ' Insert only if no record exists
                If count = 0 Then
                    cm.CommandText = "INSERT INTO mnc.FHNContractOwner (ClaimID, ContractOwner) VALUES (@ClaimID, @ContractOwner)"
                    cm.Parameters.AddWithValue("@ContractOwner", contractOwner)
                    cm.ExecuteNonQuery()
                End If

                cm.Connection.Close()
            End Using
        End Using
    End Sub


    Public Sub saveFHN(fvlist As List(Of FHNVisit), sid As Integer)
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("", cn)

                Dim str As String = "INSERT INTO FHN_Visit ([amount], [StoreID], [companyName], [maskedPatientNatlIdn], [patientName], [patientStaffIdn], [primaryDiagnosisDesc], [providerName], [schemeName], [statusDescr], [visitDate], [visitId]) VALUES " & vbCrLf & "@@list"
                Dim vstr As String = "(@amount, @storeID, '@companyName', '@maskedPatientNatlIdn', '@patientName', '@patientStaffIdn', '@primaryDiagnosisDesc', '@providerName', '@schemeName', '@statusDescr', '@visitDate', '@visitId')"
                Dim listv As New List(Of String)

                Dim count As Integer = 0
                For Each fv As FHNVisit In fvlist
                    Dim v As String = vstr.Replace("@amount", fv.amt).Replace("@storeID", sid).Replace("@companyName", fv.companyName.Replace("'", "''")).Replace("@maskedPatientNatlIdn", fv.maskedPatientNatlIdn).Replace("@patientName", fv.patientName.Replace("'", "''")).Replace("@patientStaffIdn", fv.patientStaffIdn)
                    v = v.Replace("@primaryDiagnosisDesc", If(fv.primaryDiagnosisDesc, "").Replace("'", "''")).Replace("@providerName", fv.providerName).Replace("@schemeName", fv.schemeName).Replace("@statusDescr", fv.statusDescr).Replace("@visitId", fv.visitId).Replace("@visitDate", CDate(fv.visitDate).ToString("yyyy-MM-dd"))
                    listv.Add(v)
                    count += 1
                    If count Mod 500 = 0 Then
                        cm.CommandText = str.Replace("@@list", JoinStuff("," & vbCrLf, listv.ToArray))
                        cm.Connection.Open()
                        cm.ExecuteNonQuery()
                        cm.Connection.Close()
                        listv = New List(Of String)
                    End If
                Next

                If listv.Count > 0 Then
                    cm.CommandText = str.Replace("@@list", JoinStuff("," & vbCrLf, listv.ToArray))
                    cm.Connection.Open()
                    cm.ExecuteNonQuery()
                    cm.Connection.Close()
                End If

            End Using
        End Using

    End Sub




    Function MsgNestedParts(parts As List(Of gd.MessagePart)) As String
        Dim str As String = String.Empty
        Dim plainTextMail As List(Of gd.MessagePart) = parts.Where(Function(x) x.MimeType = "text/plain").ToList
        Dim attachmentMail As List(Of gd.MessagePart) = parts.Where(Function(x) x.MimeType = "multipart/alternative").ToList

        If plainTextMail.Count > 0 Then
            For Each part In plainTextMail
                If part.Parts Is Nothing Then
                    If part.Body IsNot Nothing And part.Body.Data IsNot Nothing Then
                        str += part.Body.Data
                    Else
                        Return MsgNestedParts(part.Parts)
                    End If
                End If
            Next
        End If
        Return str
    End Function


    Public Function LevenshteinDistance(ByVal s1 As String, ByVal s2 As String) As Integer
        Dim m As Integer = s1.Length
        Dim n As Integer = s2.Length

        ' Create a matrix to store the Levenshtein distances
        Dim matrix(m, n) As Integer

        ' Initialize the first row and column of the matrix
        For i As Integer = 0 To m
            matrix(i, 0) = i
        Next

        For j As Integer = 0 To n
            matrix(0, j) = j
        Next

        ' Calculate the Levenshtein distance
        For i As Integer = 1 To m
            For j As Integer = 1 To n
                If s1(i - 1) = s2(j - 1) Then
                    matrix(i, j) = matrix(i - 1, j - 1)
                Else
                    matrix(i, j) = Math.Min(Math.Min(matrix(i - 1, j) + 1, matrix(i, j - 1) + 1), matrix(i - 1, j - 1) + 1)
                End If
            Next
        Next

        ' Return the final Levenshtein distance
        Return matrix(m, n)
    End Function

    Public Function FuzzyMatch(claim As ManagedCareClaim, n As String, a As String) As Boolean
        If CDec(a) <> claim.Amount Then Return False
        Return FuzzyMatch(claim.PatientName, n)
    End Function

    Public Function FuzzyMatch(claim As Claim, n As String, a As String) As Boolean
        If CDec(a) <> claim.ClaimAmount Then Return False
        Return FuzzyMatch(claim.CustomerName, n)
    End Function
    Public Function FuzzyMatch(name1 As String, name2 As String) As Boolean
        Dim words1 = NameMatchWords(name1)
        Dim words2 = NameMatchWords(name2)
        If words1.Length = 0 OrElse words2.Length = 0 Then Return False
        If NameWordsCover(words1, words2) Then Return True
        Return NameSquashCovers(String.Join("", words1), String.Join("", words2))
    End Function

    Public Function NearNameMatch(portalName As String, claimName As String) As Boolean
        Dim portalWords = NameMatchWords(portalName)
        Dim claimWords = NameMatchWords(claimName)
        If portalWords.Length = 0 OrElse claimWords.Length = 0 Then Return False
        For Each word In portalWords
            Dim found = False
            For Each claimWord In claimWords
                If word = claimWord OrElse OneEditApart(word, claimWord) Then
                    found = True
                    Exit For
                End If
            Next
            If Not found Then Return False
        Next
        Return True
    End Function

    Private Function OneEditApart(a As String, b As String) As Boolean
        If a.Length < 4 OrElse b.Length < 4 Then Return False
        Dim delta = a.Length - b.Length
        If Math.Abs(delta) > 1 Then Return False
        If delta = 0 Then
            Dim diffs = 0
            For i = 0 To a.Length - 1
                If a(i) <> b(i) Then
                    diffs += 1
                    If diffs > 1 Then Return False
                End If
            Next
            Return diffs = 1
        End If
        Dim longer = If(delta > 0, a, b)
        Dim shorter = If(delta > 0, b, a)
        Dim iLong = 0
        Dim iShort = 0
        Dim skipped = False
        While iLong < longer.Length AndAlso iShort < shorter.Length
            If longer(iLong) = shorter(iShort) Then
                iLong += 1
                iShort += 1
            ElseIf skipped Then
                Return False
            Else
                skipped = True
                iLong += 1
            End If
        End While
        Return True
    End Function

    Private ReadOnly NameMatchDrop As New HashSet(Of String) From {
        "MR", "MRS", "MDM", "MS", "MISS", "DR",
        "BIN", "BTE", "BINTE", "BINTI", "SO", "DO", "AL", "AP"
    }

    Private Function NameMatchWords(name As String) As String()
        If String.IsNullOrWhiteSpace(name) Then Return New String() {}
        Dim cleaned = System.Text.RegularExpressions.Regex.Replace(name.ToUpperInvariant(), "[^A-Z0-9]+", " ")
        Return cleaned.Split({" "c}, StringSplitOptions.RemoveEmptyEntries).
            Where(Function(w) w.Length >= 2 AndAlso Not NameMatchDrop.Contains(w)).
            ToArray()
    End Function

    Private Function NameWordsCover(a As String(), b As String()) As Boolean
        Dim shorter = If(a.Length <= b.Length, a, b)
        Dim longer = If(a.Length <= b.Length, b, a)
        If shorter.Length < 2 Then Return False
        Dim bag As New HashSet(Of String)(longer)
        Return shorter.All(Function(w) bag.Contains(w))
    End Function

    Private Function NameSquashCovers(a As String, b As String) As Boolean
        If a.Length = 0 OrElse b.Length = 0 Then Return False
        Dim shorter = Math.Min(a.Length, b.Length)
        Dim longer = Math.Max(a.Length, b.Length)
        If shorter < 8 OrElse shorter / longer < 0.6 Then Return False
        Return a.Contains(b) OrElse b.Contains(a)
    End Function

    <Extension>
    Public Function CleanForNameMatching(str As String) As String
        If String.IsNullOrWhiteSpace(str) Then Return String.Empty

        ' Step 1: Normalize whitespace and trim
        Dim cleaned As String = str.Trim()

        ' Step 2: Replace common punctuation that separates name parts with space
        '     (so "Tan, Mui Leng" → "Tan  Mui Leng", then we'll collapse spaces)
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "[.,;]", " ")

        ' Step 3: Remove problematic symbols/punctuation we don't want in names
        '     But preserve apostrophes and hyphens (common in names: O'Connor, Tan-Wee)
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "[()""'`´\[\]{}<>]", "")

        ' Step 4: Collapse multiple spaces into one
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "\s+", " ")

        ' Step 5: Final trim and uppercase for comparison
        Return cleaned.Trim().ToUpperInvariant()
    End Function




End Module

