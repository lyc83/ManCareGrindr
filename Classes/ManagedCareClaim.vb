Imports System.Data.Entity.Core.Common.CommandTrees.ExpressionBuilder
Imports System.Data.SqlClient
Imports System.Text
Imports ManCareGrindr.AspenChrome

Partial Public Class ManagedCareClaim

    Public Property Watch As ClaimWatch
    Public Property Trial As Boolean
    ' A stepped trial waits here after Compute. Return true to submit.
    Public Property BeforeSubmit As Func(Of Boolean)
    Public Property TrialName As String

    Public Function FullLoad() As ManagedCareClaim
        Dim reloadedClaim As ManagedCareClaim
        Using db As New ProdDB
            reloadedClaim = db.ManagedCareClaims.
                Include("Customer").
                Include("BatchVisitInvoice.InvoiceItemEntries").
                Include("Visit.VisitDiagnoses.REF_Diagnosis").
                FirstOrDefault(Function(c) c.ID = ID)
        End Using
        Return reloadedClaim
    End Function

    Public ReadOnly Property InvoiceItemEntries As List(Of InvoiceItemEntry)
        Get
            Return BatchVisitInvoice.InvoiceItemEntries.ToList
        End Get
    End Property

    Public ReadOnly Property MedicalCertificates As List(Of VisitMedCert)
        Get
            Return GetAll(Of VisitMedCert)("VisitULID", VisitULID)
        End Get
    End Property

    ''' <summary>
    ''' Thin dispatcher. All scheme-specific portal work lives in the handlers.
    ''' </summary>
    Public Function Process(ac As AspenChrome, Optional loginInfo As ManagedCareLogin = Nothing) As ClaimResult
        Return Process(New SeleniumMhcPage(ac), ac, loginInfo)
    End Function

    Public Function Process(page As IMhcPage, ac As AspenChrome, Optional loginInfo As ManagedCareLogin = Nothing) As ClaimResult
        Dim origin = Scheme
        Dim switched As Boolean = False
        Dim tried As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        If Not String.IsNullOrWhiteSpace(origin) Then tried.Add(origin)
        Try
            Dim handler = ClaimHandlerFactory.GetHandler(Scheme)
            If handler Is Nothing Then
                MarkClaimFailed($"No claim handler registered for scheme {Scheme}")
                Return ClaimResult.UnsupportedScheme
            End If

            If loginInfo IsNot Nothing Then
                If Not handler.Login(ac, loginInfo) Then
                    MarkClaimFailed("Login failed")
                    Return ClaimResult.Failed
                End If
            End If

            Dim fhn = TryCast(handler, FHNClaimHandler)
            If fhn IsNot Nothing Then
                FhnPwTrace.Step(ac, Me, "claim-start", "select then fill")
                If Watch IsNot Nothing AndAlso Watch.Hold("Select patient") Then Return ClaimResult.Stopped
                If fhn.SelectPatient(ac, Me) <> SelectPatientResult.Success Then
                    FhnPwTrace.Fail(ac, Me, "claim-select", "select failed")
                    Return ClaimResult.Failed
                End If
                Dim fhnResult = fhn.FillClaim(ac, Me)
                If fhnResult = ClaimResult.Success Then
                    fhn.IngestVisitId(ac, Me)
                    MarkClaimDone()
                    FhnPwTrace.Step(ac, Me, "claim-done", "visit=" & If(TPAID, ""))
                Else
                    FhnPwTrace.Fail(ac, Me, "claim-fill", "fill failed")
                End If
                Return fhnResult
            End If

            Dim sel As SelectPatientResult
            Do
                handler = ClaimHandlerFactory.GetHandler(Scheme)
                If handler Is Nothing Then
                    MarkClaimFailed($"No claim handler registered for scheme {Scheme}")
                    Return ClaimResult.UnsupportedScheme
                End If
                If Watch IsNot Nothing AndAlso Watch.Hold("Select patient") Then Return ClaimResult.Stopped
                Dim mhc = TryCast(handler, MhcClaimHandler)
                If mhc Is Nothing Then
                    MarkClaimFailed($"No MHC handler for scheme {Scheme}")
                    Return ClaimResult.UnsupportedScheme
                End If
                sel = mhc.SelectPatient(page, Me)
                If sel <> SelectPatientResult.ChangeScheme Then Exit Do
                If String.IsNullOrWhiteSpace(Scheme) OrElse Not tried.Add(Scheme) Then
                    MarkClaimFailed("SelectPatient FAIL - scheme switch loop " & origin & " to " & Scheme)
                    Return ClaimResult.Failed
                End If
                ac.SwitchMHCScheme(Scheme)
                switched = True
            Loop

            If sel <> SelectPatientResult.Success Then
                Return ClaimResult.Failed
            End If

            Dim mhcFill = TryCast(handler, MhcClaimHandler)
            If mhcFill Is Nothing Then
                MarkClaimFailed($"No MHC handler for scheme {Scheme}")
                Return ClaimResult.UnsupportedScheme
            End If
            Dim result = mhcFill.FillClaim(page, Me)
            If result = ClaimResult.Success Then
                handler.IngestVisitId(ac, Me)
                MarkClaimDone()
            End If

            Return result
        Catch ex As ClaimWatchHalted
            Try
                ac.chrome.Navigate().GoToUrl("about:blank")
            Catch
            End Try
            Return ClaimResult.Stopped
        Finally
            Watch = Nothing
            If switched Then
                Try
                    ac.SwitchMHCScheme(origin)
                Catch
                End Try
            End If
        End Try
    End Function

    Public Sub CheckCleanIdentifiers()
        CheckCleanPatientName()
        CheckCleanNRIC()
        CheckCleanMemberID()
    End Sub

    Public Function CheckCleanPatientName() As Boolean
        If Not (PatientName.Contains(vbCrLf) Or PatientName.Contains(vbCr) Or PatientName.Contains(vbLf) Or PatientName.Contains(vbTab) Or PatientName.Trim <> PatientName) Then Return False
        PatientName = PatientName.Replace(vbCrLf, "").Replace(vbCr, "").Replace(vbLf, "").Replace(vbTab, "").Trim()
        Save()
        Return True
    End Function

    Public Function CheckCleanNRIC() As Boolean
        If Not (NRIC.Contains(vbCrLf) Or NRIC.Contains(vbCr) Or NRIC.Contains(vbLf) Or NRIC.Contains(vbTab) Or NRIC.Trim <> NRIC) Then Return False
        NRIC = NRIC.Replace(vbCrLf, "").Replace(vbCr, "").Replace(vbLf, "").Replace(vbTab, "").Trim()
        Save()
        Return True
    End Function

    Public Function CheckCleanMemberID() As Boolean
        If Not (MemberID.Contains(vbCrLf) Or MemberID.Contains(vbCr) Or MemberID.Contains(vbLf) Or MemberID.Contains(vbTab) Or MemberID.Trim <> MemberID) Then Return False
        MemberID = MemberID.Replace(vbCrLf, "").Replace(vbCr, "").Replace(vbLf, "").Replace(vbTab, "").Trim()
        Save()
        Return True
    End Function

    Public Function MarkClaimDone() As Boolean
        If Trial Then
            Logger.Log(Scheme, StoreID, "Trial skipped mark done " & PatientName)
            Return True
        End If
        Logger.Log(Scheme, StoreID, $"ClaimDone - {NRIC} / {MemberID} ({PatientName})")
        DoneBy = 1
        DateClaim = Now
        Dim saved = UpdateOutcome(True, True, True)
        If Not saved Then Logger.Log(Scheme, StoreID, "ClaimDone save failed " & ID.ToString())
        Return saved
    End Function

    Public Sub ChangeScheme(schemeToChangeTo As String)
        Remarks = $"Changed From {Scheme}"
        Scheme = schemeToChangeTo
        DoneBy = Nothing
        DateClaim = Nothing
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("
                UPDATE med.ManagedCareClaim
                SET Scheme = @Scheme, Remarks = @Remarks, DoneBy = NULL, DateClaim = NULL
                WHERE ID = @ID", cn)
                cm.Parameters.Add("@ID", SqlDbType.Int).Value = ID
                cm.Parameters.Add("@Scheme", SqlDbType.NVarChar, 10).Value = If(Scheme, "")
                cm.Parameters.Add("@Remarks", SqlDbType.NVarChar, -1).Value = If(Remarks, "")
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Public Sub MoveScheme(schemeTo As String)
        If String.IsNullOrWhiteSpace(schemeTo) Then Return
        If String.Equals(Scheme, schemeTo, StringComparison.OrdinalIgnoreCase) Then Return
        Scheme = schemeTo
        Save()
    End Sub

    Public Sub MarkClaimFailed(err As String)
        If Trial Then
            Logger.Log(Scheme, StoreID, "Trial failed without saving " & err)
            Return
        End If
        Logger.Log(Scheme, StoreID, $"ClaimFailed - {err}")
        Dim newRemarks As New StringBuilder(If(err, "").Trim)
        newRemarks.Replace(vbCrLf, " ").Replace("<br>", "").Replace("</br>", "").Replace("Remark(s):", "")
        Do While newRemarks.Replace("  ", " ").Length < newRemarks.Length : Loop
        Remarks = newRemarks.ToString()
        DoneBy = 1
        DateClaim = Now
        If Not UpdateOutcome(False, False, True) Then
            Logger.Log(Scheme, StoreID, "ClaimFailed save failed " & ID.ToString())
        End If
    End Sub

    Public Function ResetForRetry() As Boolean
        If Not IsFailedClaim() Then Return False
        If Not LogClaimReset() Then Return False
        Amount = Nothing
        DoneBy = Nothing
        DateClaim = Nothing
        TPAID = ""
        Remarks = ""
        Return UpdateOutcome(True, True, True)
    End Function

    Public Function ResetForReclaim() As Boolean
        If Not LogClaimReset() Then Return False
        Amount = Nothing
        DoneBy = Nothing
        DateClaim = Nothing
        TPAID = ""
        Remarks = ""
        Return UpdateOutcome(True, True, True)
    End Function

    ' Writes only the outcome columns. Other claim fields stay as they are in the database.
    Private Function UpdateOutcome(includeIdentity As Boolean, includeAmount As Boolean, includeRemarks As Boolean) As Boolean
        Dim sets As New List(Of String)
        If includeIdentity Then sets.Add("TPAID = @TPAID")
        If includeAmount Then sets.Add("Amount = @Amount")
        sets.Add("DoneBy = @DoneBy")
        sets.Add("DateClaim = @DateClaim")
        If includeRemarks Then sets.Add("Remarks = @Remarks")
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("UPDATE med.ManagedCareClaim SET " & String.Join(", ", sets) & " WHERE ID = @ID", cn)
                    cm.Parameters.Add("@ID", SqlDbType.Int).Value = ID
                    If includeIdentity Then cm.Parameters.Add("@TPAID", SqlDbType.NVarChar, 255).Value = If(TPAID, "")
                    If includeAmount Then
                        Dim amountParam = cm.Parameters.Add("@Amount", SqlDbType.Money)
                        amountParam.Value = If(Amount.HasValue, CObj(Amount.Value), DBNull.Value)
                    End If
                    Dim doneParam = cm.Parameters.Add("@DoneBy", SqlDbType.Int)
                    doneParam.Value = If(DoneBy.HasValue, CObj(DoneBy.Value), DBNull.Value)
                    Dim dateParam = cm.Parameters.Add("@DateClaim", SqlDbType.DateTime)
                    dateParam.Value = If(DateClaim.HasValue, CObj(DateClaim.Value), DBNull.Value)
                    If includeRemarks Then cm.Parameters.Add("@Remarks", SqlDbType.NVarChar, -1).Value = If(Remarks, "")
                    cn.Open()
                    Return cm.ExecuteNonQuery() = 1
                End Using
            End Using
        Catch ex As Exception
            Logger.Log(If(Scheme, "08B"), StoreID, "ClaimUpdate failed " & ID.ToString() & " " & ex.Message)
            Return False
        End Try
    End Function

    Public Function SaveRemarks() As Boolean
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("UPDATE med.ManagedCareClaim SET Remarks = @Remarks WHERE ID = @ID", cn)
                cm.Parameters.Add("@ID", SqlDbType.Int).Value = ID
                cm.Parameters.Add("@Remarks", SqlDbType.NVarChar, -1).Value = If(Remarks, "")
                cn.Open()
                Return cm.ExecuteNonQuery() = 1
            End Using
        End Using
    End Function

    Public Function SaveTpaId() As Boolean
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("UPDATE med.ManagedCareClaim SET TPAID = @TPAID WHERE ID = @ID", cn)
                cm.Parameters.Add("@ID", SqlDbType.Int).Value = ID
                cm.Parameters.Add("@TPAID", SqlDbType.NVarChar, 255).Value = If(TPAID, "")
                cn.Open()
                Return cm.ExecuteNonQuery() = 1
            End Using
        End Using
    End Function

    Private Function IsFailedClaim() As Boolean
        Dim note = If(Remarks, "").Trim()
        If note = "" Then Return False
        If note.StartsWith("Changed From", StringComparison.OrdinalIgnoreCase) Then Return False
        If DoneBy.HasValue AndAlso Not String.IsNullOrWhiteSpace(TPAID) Then Return False
        Return True
    End Function

    Private Function LogClaimReset() As Boolean
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("
                INSERT INTO mnc.ClaimReset
                    (ResetAt, ClaimId, StoreId, Scheme, VisitDate, NRIC, MemberID, PatientName, TPAID, Amount, DoneBy, DateClaim, Remarks)
                VALUES
                    (SYSDATETIME(), @ClaimId, @StoreId, @Scheme, @VisitDate, @NRIC, @MemberID, @PatientName, @TPAID, @Amount, @DoneBy, @DateClaim, @Remarks)", cn)
                cm.Parameters.AddWithValue("@ClaimId", ID)
                cm.Parameters.AddWithValue("@StoreId", StoreID)
                cm.Parameters.AddWithValue("@Scheme", DbText(Scheme))
                cm.Parameters.AddWithValue("@VisitDate", VisitDate.Date)
                cm.Parameters.AddWithValue("@NRIC", DbText(NRIC))
                cm.Parameters.AddWithValue("@MemberID", DbText(MemberID))
                cm.Parameters.AddWithValue("@PatientName", DbText(PatientName))
                cm.Parameters.AddWithValue("@TPAID", DbText(TPAID))
                cm.Parameters.AddWithValue("@Amount", If(Amount.HasValue, CType(Amount.Value, Object), DBNull.Value))
                cm.Parameters.AddWithValue("@DoneBy", If(DoneBy.HasValue, CType(DoneBy.Value, Object), DBNull.Value))
                cm.Parameters.AddWithValue("@DateClaim", If(DateClaim.HasValue, CType(DateClaim.Value, Object), DBNull.Value))
                Dim remarksParam = cm.Parameters.Add("@Remarks", SqlDbType.NVarChar, -1)
                remarksParam.Value = If(String.IsNullOrEmpty(Remarks), CType(DBNull.Value, Object), Remarks)
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
        Return True
    End Function

    Private Shared Function DbText(value As String) As Object
        If String.IsNullOrWhiteSpace(value) Then Return DBNull.Value
        Return value.Trim()
    End Function

End Class
