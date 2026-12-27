Imports System.Collections.Concurrent
Imports System.Data.SqlClient
Imports ManCareGrindr.AspenChrome
Imports OpenQA.Selenium

Partial Public Class Form1
Private Async Function RefreshClaimsAllAsync(schemeNumber As String, Optional unattemptedOnly As Boolean = True) As Task
        If String.IsNullOrEmpty(schemeNumber) OrElse selectedMonth = 0 Then Return
        Dim scheme = schemes.FirstOrDefault(Function(x) x.Number = schemeNumber)
        If scheme Is Nothing Then Return

        Dim token = Threading.Interlocked.Increment(_refreshToken)
        Dim month = selectedMonth
        Dim year = selectedYear
        Dim ids = selectedStores.ToList()
        Dim jobs As New List(Of Task(Of KeyValuePair(Of Integer, List(Of ManagedCareClaim))))
        For Each id In ids
            Dim storeId = id
            jobs.Add(Task.Run(Function()
                                  Return New KeyValuePair(Of Integer, List(Of ManagedCareClaim))(
                                      storeId, ClaimQueries.GetClaims(storeId, schemeNumber, month, year, unattemptedOnly))
                              End Function))
        Next
        Dim fetched = Await Task.WhenAll(jobs)
        If token <> _refreshToken Then Return

        For Each item In fetched
            claimGroups(item.Key) = item.Value
        Next
    End Function

    Private Async Function ProcessStoreBatchAsync(schemeNumber As String) As Task
        If ClaimHandlerFactory.GetHandler(schemeNumber) Is Nothing Then
            Logger.Log(schemeNumber, 0, "No handler registered")
            Return
        End If

        Dim groups = claimGroups.
            Where(Function(kvp) selectedStores.Contains(kvp.Key) AndAlso
                                kvp.Value IsNot Nothing AndAlso
                                ACBs.ContainsKey(kvp.Key) AndAlso
                                ACBs(kvp.Key) IsNot Nothing).
            Select(Function(kvp) New KeyValuePair(Of Integer, List(Of ManagedCareClaim))(kvp.Key, kvp.Value.ToList())).
            ToList()

        Dim tasks = groups.
            Select(Function(kvp) Task.Run(Sub() ProcessStoreClaims(kvp.Key, kvp.Value, schemeNumber))).
            ToArray()
        Await Task.WhenAll(tasks)
    End Function

    Private Function ProcessStoreClaims(storeId As Integer, claims As List(Of ManagedCareClaim), schemeNumber As String, Optional ac As AspenChrome = Nothing, Optional workerIndex As Integer = -1, Optional generation As Integer = 0) As Boolean
        If ac Is Nothing AndAlso ACBs.ContainsKey(storeId) Then ac = ACBs(storeId)
        If ac Is Nothing OrElse claims Is Nothing Then Return False
        Dim code = StoreCode(storeId)
        Dim total = claims.Count
        Dim done = 0
        Try
            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total), Color.Khaki)
            ac.SwitchMHCScheme(schemeNumber)
        Catch ex As Exception
            If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
            Logger.LogError("SwitchMHCScheme", storeId, schemeNumber, Nothing, ex)
            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total), Color.Pink)
            Return True
        End Try
        Dim login = logins.FirstOrDefault(Function(l) l.StoreID = storeId AndAlso
                                                       l.ManagedCareNumber = schemeNumber AndAlso
                                                       Not l.Inactive)
        Dim csrfTries As New Dictionary(Of Integer, Integer)
        Dim resetTries As New Dictionary(Of Integer, Integer)
        For claimIndex = 0 To claims.Count - 1
            Dim claim = claims(claimIndex)
            Dim left = total - done
            NoteClaimCursor(storeId, schemeNumber, claimIndex)
            If SteppedTrial() AndAlso claimIndex > 0 Then
                If Not WaitTrialPw(workerIndex, code & "   " & schemeNumber & vbCrLf & "next") Then Return False
            End If
            If ReadyForNextClaim(storeId, schemeNumber, total, left, workerIndex, generation) <> GateResult.Proceed Then Return False
            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, left), Color.Khaki)
            Dim pwPage As IMhcPage = Nothing
            Try
                Dim full = claim.FullLoad()
                If full Is Nothing Then
                    Logger.Log(schemeNumber, storeId, "claim missing " & claim.ID.ToString())
                    claim.MarkClaimFailed("claim missing")
                    done += 1
                    NoteBoardClaimDone(storeId)
                    ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total - done), Color.Pink)
                    Continue For
                End If
                If Threading.Volatile.Read(_ingest) <> 0 Then
                    Dim ingested = False
                    Try
                        Dim play = TryCast(ac.chrome, PlayDriver)
                        If play Is Nothing Then Throw New InvalidOperationException("INGEST has no Playwright browser")
                        ingested = New MhcClaimHandler().IngestSubmittedVisit(New PlaywrightMhcPage(play), full)
                    Catch ex As Exception
                        Logger.LogError("IngestVisitId", full.StoreID, schemeNumber, full.ID, ex)
                    End Try
                    done += 1
                    NoteBoardClaimDone(storeId)
                    Logger.Log(schemeNumber, storeId, "Ingest " & full.ID.ToString() & " " & If(ingested, full.TPAID, "miss"))
                    ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total - done), If(ingested, Color.Lime, Color.Pink))
                    Continue For
                End If
                If SteppedTrial() Then
                    Dim page As IMhcPage
                    If _runMode = MhcRunMode.TrialSl Then
                        page = New SeleniumMhcPage(ac)
                    Else
                        Dim play = TryCast(ac.chrome, PlayDriver)
                        If play Is Nothing Then Throw New InvalidOperationException("TrialPW has no Playwright browser")
                        page = New PlaywrightMhcPage(play)
                    End If
                    pwPage = page
                    Dim handler As New MhcClaimHandler()
                    Dim origin = full.Scheme
                    Dim tried As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                    If Not String.IsNullOrWhiteSpace(origin) Then tried.Add(origin)
                    Dim switched = False
                    Dim sel As SelectPatientResult
                    Dim tag = TrialTag()
                    full.TrialName = tag
                    Try
                        Do
                            sel = handler.SelectPatient(page, full)
                            If sel <> SelectPatientResult.ChangeScheme Then Exit Do
                            If String.IsNullOrWhiteSpace(full.Scheme) OrElse Not tried.Add(full.Scheme) Then
                                full.MarkClaimFailed("SelectPatient FAIL - scheme switch loop " & origin & " to " & full.Scheme)
                                sel = SelectPatientResult.Fail
                                Exit Do
                            End If
                            ac.SwitchMHCScheme(full.Scheme)
                            switched = True
                        Loop
                        If sel <> SelectPatientResult.Success Then
                            If RecoverPwCsrf(page, ac, login, full, tag, storeId, schemeNumber, csrfTries) Then
                                claimIndex -= 1
                                Continue For
                            End If
                            done += 1
                            NoteBoardClaimDone(storeId)
                            Logger.Log(schemeNumber, storeId, tag & " " & full.ID.ToString() & " " & sel.ToString())
                            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total - done), Color.Pink)
                            Continue For
                        End If
                        full.BeforeSubmit = Function() WaitTrialPw(workerIndex, code & "   " & schemeNumber & vbCrLf & "submit")
                        Dim filled = handler.FillClaim(page, full)
                        If filled = ClaimResult.Stopped Then Return False
                        If filled <> ClaimResult.Success AndAlso RecoverPwCsrf(page, ac, login, full, tag, storeId, schemeNumber, csrfTries) Then
                            claimIndex -= 1
                            Continue For
                        End If
                        done += 1
                        NoteBoardClaimDone(storeId)
                        Logger.Log(schemeNumber, storeId, tag & " " & full.ID.ToString() & " " & filled.ToString())
                        If filled = ClaimResult.Success Then
                            handler.IngestVisitId(ac, full)
                            full.MarkClaimDone()
                            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total - done), Color.Lime)
                        Else
                            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total - done), Color.Pink)
                        End If
                        Continue For
                    Finally
                        full.BeforeSubmit = Nothing
                        full.TrialName = Nothing
                        If switched Then
                            Try
                                ac.SwitchMHCScheme(origin)
                            Catch
                            End Try
                        End If
                    End Try
                End If
                Dim result As ClaimResult
                If _runMode = MhcRunMode.ClaimPw Then
                    Dim play = TryCast(ac.chrome, PlayDriver)
                    If play Is Nothing Then Throw New InvalidOperationException("CLAIMPW has no Playwright browser")
                    pwPage = New PlaywrightMhcPage(play)
                    full.TrialName = "ClaimPw"
                    result = full.Process(pwPage, ac, login)
                    If result <> ClaimResult.Success AndAlso result <> ClaimResult.Stopped AndAlso RecoverPwCsrf(pwPage, ac, login, full, "ClaimPw", storeId, schemeNumber, csrfTries) Then
                        claimIndex -= 1
                        Continue For
                    End If
                    If result <> ClaimResult.Success AndAlso result <> ClaimResult.Stopped AndAlso RecoverPwReset(pwPage, ac, login, full, "ClaimPw", storeId, schemeNumber, resetTries) Then
                        claimIndex -= 1
                        Continue For
                    End If
                Else
                    result = full.Process(ac, login)
                End If
                If result = ClaimResult.Stopped AndAlso Threading.Volatile.Read(_stopRequested) <> 0 Then Return False
                If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
                done += 1
                NoteBoardClaimDone(storeId)
                Dim chip = Color.Pink
                If result = ClaimResult.Success Then chip = Color.Lime
                If result = ClaimResult.Stopped Then chip = Color.Khaki
                ShowClaimProgress(storeId, workerIndex,
                                ClaimStatusText(code, schemeNumber, total, total - done),
                                chip)
            Catch ex As Exception
                If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
                If pwPage IsNot Nothing AndAlso RecoverPwCsrf(pwPage, ac, login, claim, TrialTag(), storeId, schemeNumber, csrfTries) Then
                    claimIndex -= 1
                    Continue For
                End If
                If pwPage IsNot Nothing AndAlso RecoverPwReset(pwPage, ac, login, claim, TrialTag(), storeId, schemeNumber, resetTries) Then
                    claimIndex -= 1
                    Continue For
                End If
                done += 1
                NoteBoardClaimDone(storeId)
                Logger.LogError("ProcessStoreClaims", storeId, schemeNumber, claim.ID, ex)
                Try
                    claim.MarkClaimFailed(ex.Message)
                Catch markEx As Exception
                    Logger.LogError("MarkClaimFailed", storeId, schemeNumber, claim.ID, markEx)
                End Try
                ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, total - done), Color.Pink)
            End Try
        Next
        Return True
    End Function

    Private Function PwCsrfPage(page As IMhcPage) As Boolean
        If page Is Nothing OrElse (_runMode <> MhcRunMode.TrialPw AndAlso _runMode <> MhcRunMode.ClaimPw) Then Return False
        Dim msg = ""
        Try
            msg = If(page.TextOf("class", "LastMsg"), "")
        Catch
        End Try
        Return msg.IndexOf("csrf detected", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Function RecoverPwCsrf(page As IMhcPage, ac As AspenChrome, login As ManagedCareLogin, claim As ManagedCareClaim, tag As String, storeId As Integer, schemeNumber As String, tries As Dictionary(Of Integer, Integer)) As Boolean
        If Not PwCsrfPage(page) OrElse claim Is Nothing Then Return False
        Dim n = 0
        If tries.ContainsKey(claim.ID) Then n = tries(claim.ID)
        n += 1
        tries(claim.ID) = n
        Logger.Log(schemeNumber, storeId, tag & " " & claim.ID.ToString() & " csrf miss")
        If n > 2 Then Return False
        claim.ResetForReclaim()
        If login Is Nothing OrElse Not login.LoginChrome(ac, True) Then Return False
        Try
            ac.SwitchMHCScheme(schemeNumber)
        Catch
        End Try
        Return True
    End Function

    Private Function PwResetPage(page As IMhcPage) As Boolean
        If page Is Nothing OrElse _runMode <> MhcRunMode.ClaimPw Then Return False
        Try
            Dim url = If(page.Url(), "")
            If url.IndexOf("chrome-error", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
            Dim source = If(page.PageSource(), "")
            Return source.IndexOf("ERR_CONNECTION_RESET", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                source.IndexOf("connection was reset", StringComparison.OrdinalIgnoreCase) >= 0
        Catch
            Return False
        End Try
    End Function

    ' The first reset is retried twice. A third reset leaves the claim failed.
    Private Function RecoverPwReset(page As IMhcPage, ac As AspenChrome, login As ManagedCareLogin, claim As ManagedCareClaim, tag As String, storeId As Integer, schemeNumber As String, tries As Dictionary(Of Integer, Integer)) As Boolean
        If Not PwResetPage(page) OrElse claim Is Nothing Then Return False
        Dim n = 0
        If tries.ContainsKey(claim.ID) Then n = tries(claim.ID)
        n += 1
        tries(claim.ID) = n
        Logger.Log(schemeNumber, storeId, tag & " " & claim.ID.ToString() & " connection reset retry " & n.ToString())
        If n > 2 Then Return False
        claim.ResetForReclaim()
        If login Is Nothing OrElse Not login.LoginChrome(ac, True) Then Return False
        Try
            ac.SwitchMHCScheme(schemeNumber)
        Catch
        End Try
        Return True
    End Function

#Region "Button handlers (designer buttons only)"

    Private Async Function LoadMhcForModeAsync() As Task
        Do
            If _busy OrElse _mhcStarted OrElse selectedMonth = 0 OrElse _insurer = "" OrElse _workers.Count = 0 Then Return
            If _insurer = "08" Then
                If _runMode <> MhcRunMode.Claim Then Return
                Dim rhi = Await Task.Run(Function() BuildRhiLoginJob())
                ArmClinicJobs(rhi)
                _queueLoaded = True
                Return
            End If
            If _insurer = "04" Then
                If _runMode <> MhcRunMode.Claim Then Return
                Dim pws = Await Task.Run(Function() BuildPwsLoginJob())
                ArmClinicJobs(pws)
                _queueLoaded = True
                Return
            End If
            If _runMode = MhcRunMode.ClaimPw Then
                If _insurer <> "01" Then Return
                Await PrepareMhcQueueAsync(schemesMHC)
                _queueLoaded = True
                Return
            End If
            If SteppedTrial() Then
                If _insurer <> "01" Then Return
                Dim stepTag = TrialTag()
                Dim pwMonth = selectedMonth
                Dim pwYear = selectedYear
                Dim pwJobs = Await Task.Run(Function() BuildTrialPwJob(pwMonth, pwYear, stepTag))
                ArmClinicJobs(pwJobs)
                _queueLoaded = True
                Return
            End If
            If _runMode <> MhcRunMode.Claim AndAlso _insurer <> "01" Then Return
            Dim mode = _runMode
            Dim schemes = If(_insurer = "03", FhnSchemes(), schemesMHC)
            Await PrepareMhcQueueAsync(schemes)
            _queueLoaded = True
            If mode = _runMode Then Return
        Loop While WorkerPoolIdle()
    End Function

    Private Function FhnSchemes() As String()
        Return schemes.Where(Function(s) s.Number IsNot Nothing AndAlso s.Number.StartsWith("03")).
            Select(Function(s) s.Number).
            Distinct().
            OrderBy(Function(n) n).
            ToArray()
    End Function

    Private Async Sub SetInsurer(prefix As String)
        _insurer = prefix
        If prefix <> "01" AndAlso (SteppedTrial() OrElse _runMode = MhcRunMode.ClaimPw) Then
            _runMode = MhcRunMode.Claim
            PaintModeButton(btnModeClaim, True, Color.FromArgb(27, 94, 32))
            PaintModeButton(btnModeClaimAllPw, False, Color.FromArgb(0, 105, 92))
        End If
        PaintModeButton(btnClaimMHCAll, prefix = "01", Color.FromArgb(27, 94, 32))
        PaintModeButton(btnClaimFHNAll, prefix = "03", Color.FromArgb(21, 101, 192))
        PaintModeButton(btnClaimRHI, prefix = "08", Color.FromArgb(183, 28, 28))
        PaintModeButton(btnClaimPWS, prefix = "04", Color.FromArgb(230, 81, 0))
        RefreshStage()
        Await LoadMhcForModeAsync()
    End Sub

#End Region

#Region "Bulk helpers"

    Private Async Function RunSelectedClaimsAsync() As Task
        If _busy OrElse selectedScheme Is Nothing Then Return
        _busy = True
        Try
            Await ProcessStoreBatchAsync(selectedScheme.Number)
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                ShutdownAfterStop()
                Return
            End If
            Await RefreshClaimsAllAsync(selectedScheme.Number)
        Catch ex As Exception
            Logger.LogError("RunSelectedClaims", 0, If(selectedScheme?.Number, ""), Nothing, ex)
        Finally
            _busy = False
        End Try
    End Function

    Private Async Function PrepareMhcQueueAsync(schemesToRun As String()) As Task
        If _busy OrElse _mhcStarted OrElse selectedMonth = 0 Then Return
        If _workers.Count = 0 Then
            Logger.LogError("MhcWorkerQueue", 0, "01", Nothing, New Exception("No workers are open"))
            Return
        End If
        _busy = True
        Try
            Dim month = selectedMonth
            Dim year = selectedYear
            Dim jobs = Await Task.Run(Function() BuildMhcClinicJobs(schemesToRun, month, year, False, False))
            ArmClinicJobs(jobs)
        Catch ex As Exception
            Logger.LogError("MhcWorkerQueue", 0, "01", Nothing, ex)
        Finally
            _busy = False
        End Try
    End Function

    Private Sub RunMhcWorker(workerIndex As Integer, queue As ConcurrentQueue(Of ClinicJob), first As ClinicJob, generation As Integer)
        Logger.UseWorker(workerIndex + 1)
        Dim owned As Boolean = False
        Dim held As ClinicJob = first
        Try
            owned = AcquireWorkerSlot(workerIndex)
            If Not owned Then Return
            If first IsNot Nothing Then
                If WorkerWasReleased(workerIndex, generation) OrElse Not WorkerCanTakeJob(workerIndex) Then
                    ReturnJobIfMine(workerIndex, first)
                    Return
                End If
                If Not RunOneMhcJob(workerIndex, first, generation) Then
                    ReturnJobIfMine(workerIndex, first)
                    Return
                End If
            End If
            Dim job As ClinicJob = Nothing
            While True
                If WorkerWasReleased(workerIndex, generation) OrElse Not WorkerCanTakeJob(workerIndex) Then Return
                Dim got As Boolean = False
                SyncLock _queueLock
                    got = queue IsNot Nothing AndAlso queue.TryDequeue(job)
                End SyncLock
                If Not got Then Exit While
                held = job
                If WorkerWasReleased(workerIndex, generation) OrElse Not WorkerCanTakeJob(workerIndex) Then
                    ReturnJobToQueue(job)
                    Return
                End If
                If Not RunOneMhcJob(workerIndex, job, generation) Then
                    ReturnJobIfMine(workerIndex, job)
                    Return
                End If
            End While
            If Not WorkerIsDead(workerIndex) Then
                ShowWorkerStatus(workerIndex, "W" & (workerIndex + 1), Color.Transparent)
                Dim idle = If(workerIndex >= 0 AndAlso workerIndex < _workers.Count, _workers(workerIndex), Nothing)
                ShowPlayWorkerLabel(workerIndex, idle, "")
            End If
            RequestBoardRefresh()
        Catch ex As Exception
            Dim ac As AspenChrome = Nothing
            If workerIndex >= 0 AndAlso workerIndex < _workers.Count Then
                Try
                    ac = _workers(workerIndex)
                Catch
                End Try
            End If
            Dim aborted = ClaimAttemptAborted(workerIndex, generation, ac)
            If aborted Then
                ReturnJobIfMine(workerIndex, held)
            Else
                Logger.LogError("MhcWorker", 0, "01", Nothing, ex)
            End If
        Finally
            If owned Then Threading.Interlocked.Exchange(_workerRunning(workerIndex), 0)
            If Threading.Interlocked.Decrement(_liveWorkers) = 0 AndAlso Not RunStillHasWork() Then FinishMhcRun()
            Logger.UseWorker(0)
        End Try
    End Sub

    Private Function RunRhiProbe(workerIndex As Integer, job As ClinicJob, generation As Integer) As Boolean
        Dim scheme0 = If(job.Schemes IsNot Nothing AndAlso job.Schemes.Count > 0, job.Schemes(0), "08B")
        Dim loginNumber = If(scheme0.StartsWith("01"), "01A", scheme0)
        Dim login = logins.FirstOrDefault(Function(l) l.StoreID = job.StoreId AndAlso
                                                       l.ManagedCareNumber = loginNumber AndAlso
                                                       Not l.Inactive)
        job.State = "Working"
        job.Worker = workerIndex + 1
        job.ActiveScheme = "08B"
        RequestBoardRefresh()
        Threading.Interlocked.Exchange(_rhiClaimReady, 0)
        BeginInvoke(New Action(AddressOf RefreshStage))
        Dim session = If(workerIndex >= 0 AndAlso workerIndex < _rhi.Count, _rhi(workerIndex), Nothing)
        If login Is Nothing OrElse session Is Nothing OrElse Not session.Login(login) Then
            job.State = "Failed"
            job.LeftCount = 0
            job.ActiveScheme = ""
            ShowWorkerStatus(workerIndex, job.Code & "  08B" & vbCrLf & "login failed", Color.Pink)
            RequestBoardRefresh()
            BeginInvoke(New Action(AddressOf RefreshStage))
            Return True
        End If
        Dim list As List(Of ManagedCareClaim) = Nothing
        If job.Claims IsNot Nothing AndAlso job.Claims.ContainsKey("08B") Then list = job.Claims("08B")
        If list Is Nothing OrElse list.Count = 0 Then
            job.State = "Done"
            job.LeftCount = 0
            ShowWorkerStatus(workerIndex, job.Code & "  08B" & vbCrLf & "none", Color.Lime)
            RequestBoardRefresh()
            Return True
        End If
        Dim clinic = If(String.IsNullOrWhiteSpace(login.ClinicID), login.UserID, login.ClinicID)
        Dim done = 0
        Dim failed = 0
        For Each stub In list
            If Threading.Volatile.Read(_stopRequested) <> 0 OrElse WorkerWasReleased(workerIndex, generation) Then
                job.State = "Stopped"
                job.LeftCount = list.Count - done
                RequestBoardRefresh()
                Return False
            End If
            ShowWorkerStatus(workerIndex, job.Code & "  08B" & vbCrLf & (done + 1).ToString() & "/" & list.Count.ToString(), Color.Khaki)
            Dim ok = False
            Try
                Dim full = stub.FullLoad()
                If full Is Nothing Then
                    Logger.Log("08B", job.StoreId, "RhiFail " & stub.ID.ToString() & " " & stub.NRIC & " claim could not be loaded")
                Else
                    ok = session.SubmitClaim(full, clinic)
                End If
            Catch ex As Exception
                Logger.LogError("RhiSubmit", job.StoreId, "08B", stub.ID, ex)
            End Try
            done += 1
            If Not ok Then failed += 1
            job.LeftCount = list.Count - done
            ShowWorkerStatus(workerIndex, job.Code & "  08B" & vbCrLf & done.ToString() & "/" & list.Count.ToString(), If(ok, Color.Lime, Color.Pink))
            RequestBoardRefresh()
        Next
        job.ActiveScheme = ""
        job.State = If(failed = 0, "Done", "Failed")
        Threading.Interlocked.Exchange(_rhiClaimReady, If(failed = 0, 1, 0))
        BeginInvoke(New Action(AddressOf RefreshStage))
        Return True
    End Function

    Private Function RunOneMhcJob(workerIndex As Integer, job As ClinicJob, generation As Integer) As Boolean
        If WorkerWasReleased(workerIndex, generation) OrElse WorkerIsDead(workerIndex) Then Return False
        Dim ac = _workers(workerIndex)
        If WorkerWasReleased(workerIndex, generation) OrElse WorkerIsDead(workerIndex) Then Return False
        If Threading.Volatile.Read(_stopRequested) <> 0 Then
            job.State = "Stopped"
            RequestBoardRefresh()
            ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, "01A", SchemeClaimCount(job, "01A"), SchemeClaimCount(job, "01A")), Color.Pink)
            Return False
        End If
        If _insurer = "08" Then
            If Not EnsureWorkerEngine(workerIndex, True) Then
                KillWorker(workerIndex)
                Return False
            End If
            StampLogWorker(workerIndex)
            Return RunRhiProbe(workerIndex, job, generation)
        End If
        If Threading.Volatile.Read(_ingest) <> 0 Then
            If Not EnsurePlayClaim(workerIndex) Then
                KillWorker(workerIndex)
                Return False
            End If
        ElseIf _runMode = MhcRunMode.TrialPw OrElse _runMode = MhcRunMode.ClaimPw Then
            If Not EnsurePlayClaim(workerIndex) Then
                KillWorker(workerIndex)
                Return False
            End If
        ElseIf _runMode = MhcRunMode.TrialSl Then
            If Not EnsureSeleniumClaim(workerIndex) Then
                KillWorker(workerIndex)
                Return False
            End If
        ElseIf Not EnsureWorkerEngine(workerIndex, False) Then
            KillWorker(workerIndex)
            Return False
        End If
        ac = _workers(workerIndex)
        StampLogWorker(workerIndex)
        Dim scheme0 = If(job.Schemes IsNot Nothing AndAlso job.Schemes.Count > 0, job.Schemes(0), "01A")
        Dim loginNumber = If(scheme0.StartsWith("01"), "01A", scheme0)
        Dim login = logins.FirstOrDefault(Function(l) l.StoreID = job.StoreId AndAlso
                                                       l.ManagedCareNumber = loginNumber AndAlso
                                                       Not l.Inactive)
        job.State = "Working"
        job.Worker = workerIndex + 1
        job.ActiveScheme = loginNumber
        ShowPlayWorkerLabel(workerIndex, ac, job.Code)
        RequestBoardRefresh()
        ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, loginNumber, SchemeClaimCount(job, loginNumber), SchemeClaimCount(job, loginNumber)), Color.Khaki)
        If ac Is Nothing OrElse Not ac.IsOpen() Then
            KillWorker(workerIndex)
            Return False
        End If
        Try
            If login Is Nothing OrElse Not login.LoginChrome(ac, True) Then
                If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
                If login IsNot Nothing AndAlso login.LastLoginError = "csrf" Then
                    Logger.Log(loginNumber, job.StoreId, "login csrf give up " & job.Code)
                    ReturnJobToQueue(job)
                    RequestBoardRefresh()
                    Return True
                End If
                Logger.LogError("MhcWorkerLogin", job.StoreId, loginNumber, Nothing, New Exception("Login failed for " & job.Code))
                job.State = "Failed"
                RequestBoardRefresh()
                ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, loginNumber, SchemeClaimCount(job, loginNumber), SchemeClaimCount(job, loginNumber)), Color.Pink)
                Return True
            End If
        Catch ex As Exception
            If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
            Logger.LogError("MhcWorkerLogin", job.StoreId, loginNumber, Nothing, ex)
            job.State = "Failed"
            RequestBoardRefresh()
            ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, loginNumber, SchemeClaimCount(job, loginNumber), SchemeClaimCount(job, loginNumber)), Color.Pink)
            Return True
        End Try

        If _insurer = "04" Then
            Threading.Interlocked.Exchange(_pwsReady, 1)
            BeginInvoke(New Action(AddressOf RefreshStage))
            job.State = "Done"
            job.LeftCount = 0
            job.ActiveScheme = ""
            RequestBoardRefresh()
            ShowWorkerStatus(workerIndex, job.Code & "  04B" & vbCrLf & "draft claim", Color.Lime)
            Return True
        End If

        If Threading.Volatile.Read(_chkRet) <> 0 Then Return RunReturnedScan(workerIndex, job, generation, ac, loginNumber)
        If Threading.Volatile.Read(_subRet) <> 0 Then Return RunReturnedSubmit(workerIndex, job, generation, ac, loginNumber)
        If Threading.Volatile.Read(_chkPro) <> 0 Then Return RunChkPro(workerIndex, job, generation, ac, loginNumber)

        For Each scheme In job.Schemes.ToList()
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                job.State = "Stopped"
                RequestBoardRefresh()
                ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, SchemeClaimCount(job, scheme), SchemeClaimCount(job, scheme)), Color.Pink)
                Return False
            End If
            job.ActiveScheme = scheme
            RequestBoardRefresh()
            Dim finished = ProcessStoreClaims(job.StoreId, job.Claims(scheme), scheme, ac, workerIndex, generation)
            If Not finished OrElse WorkerWasReleased(workerIndex, generation) OrElse WorkerIsDead(workerIndex) Then
                If WorkerIsDead(workerIndex) OrElse WorkerWasReleased(workerIndex, generation) Then Return False
                If Threading.Volatile.Read(_stopRequested) <> 0 Then
                    job.State = "Stopped"
                    RequestBoardRefresh()
                End If
                Return False
            End If
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                job.State = "Stopped"
                RequestBoardRefresh()
                Return False
            End If
        Next
        job.State = "Done"
        job.ActiveScheme = ""
        RequestBoardRefresh()
        Return True
    End Function

    ' Same clinic job as a claim. The portal work is the returned-visit scan.
    Private Function RunReturnedScan(workerIndex As Integer, job As ClinicJob, generation As Integer, ac As AspenChrome, scheme As String) As Boolean
        job.ActiveScheme = scheme
        RequestBoardRefresh()
        Debug.WriteLine("ChkRet worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " store=" & job.StoreId.ToString() & " scheme=" & scheme & " scan")
        Dim handler As New FHNClaimHandler()
        Dim finished As Boolean
        Try
            finished = handler.CheckReturned(ac, job.StoreId, scheme,
                                             Sub(done, total)
                                                 ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, total, total - done), Color.Khaki)
                                             End Sub,
                                             Function(done, total)
                                                 Return ReadyForNextClaim(job.StoreId, scheme, total, total - done, workerIndex, generation) = GateResult.Proceed
                                             End Function)
        Catch ex As Exception
            Debug.WriteLine("ChkRet worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " failed " & ex.Message)
            If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
            Logger.LogError("ChkRet", job.StoreId, scheme, Nothing, ex)
            handler.LogReturnScan(job.StoreId, scheme, ex.Message, 0, 0)
            job.State = "Failed"
            RequestBoardRefresh()
            ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, job.Total, job.LeftCount), Color.Pink)
            Return True
        End Try
        Debug.WriteLine("ChkRet worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " finished=" & finished.ToString())
        If Not finished Then
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                job.State = "Stopped"
                RequestBoardRefresh()
            End If
            Return False
        End If
        job.State = "Done"
        job.ActiveScheme = ""
        RequestBoardRefresh()
        Return True
    End Function

    ' Same clinic job as a claim. Each returned visit gets its missing diagnoses, then Save and Submit.
    Private Function RunReturnedSubmit(workerIndex As Integer, job As ClinicJob, generation As Integer, ac As AspenChrome, scheme As String) As Boolean
        job.ActiveScheme = scheme
        RequestBoardRefresh()
        Debug.WriteLine("SubRet worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " store=" & job.StoreId.ToString() & " scheme=" & scheme & " year=" & selectedYear.ToString() & " month=" & selectedMonth.ToString())
        Dim handler As New FHNClaimHandler()
        Dim finished As Boolean
        Try
            finished = handler.SubmitReturned(ac, job.StoreId, scheme, selectedYear, selectedMonth,
                                              Sub(done, total)
                                                  ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, total, total - done), Color.Khaki)
                                              End Sub,
                                              Function(done, total)
                                                  Return ReadyForNextClaim(job.StoreId, scheme, total, total - done, workerIndex, generation) = GateResult.Proceed
                                              End Function)
        Catch ex As Exception
            Debug.WriteLine("SubRet worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " failed " & ex.Message)
            If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
            Logger.LogError("SubRet", job.StoreId, scheme, Nothing, ex)
            job.State = "Failed"
            RequestBoardRefresh()
            ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, job.Total, job.LeftCount), Color.Pink)
            Return True
        End Try
        Debug.WriteLine("SubRet worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " finished=" & finished.ToString())
        If Not finished Then
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                job.State = "Stopped"
                RequestBoardRefresh()
            End If
            Return False
        End If
        job.State = "Done"
        job.ActiveScheme = ""
        RequestBoardRefresh()
        Return True
    End Function

    ' One new FHN visit for each CHKPRO claim that already has a TPAID.
    Private Function RunChkPro(workerIndex As Integer, job As ClinicJob, generation As Integer, ac As AspenChrome, scheme As String) As Boolean
        job.ActiveScheme = scheme
        RequestBoardRefresh()
        Debug.WriteLine("ChkPro worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " store=" & job.StoreId.ToString() & " scheme=" & scheme)
        Dim handler As New FHNClaimHandler()
        Dim reported = 0
        Dim finished As Boolean
        Try
            finished = handler.SubmitChkPro(ac, job.StoreId, scheme,
                                            Sub(done, total)
                                                While reported < done
                                                    NoteBoardClaimDone(job.StoreId)
                                                    reported += 1
                                                End While
                                                ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, total, total - done), Color.Khaki)
                                            End Sub,
                                            Function(done, total)
                                                Return ReadyForNextClaim(job.StoreId, scheme, total, total - done, workerIndex, generation) = GateResult.Proceed
                                            End Function)
        Catch ex As Exception
            Debug.WriteLine("ChkPro worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " failed " & ex.Message)
            If ClaimAttemptAborted(workerIndex, generation, ac) Then Return False
            Logger.LogError("ChkPro", job.StoreId, scheme, Nothing, ex)
            job.State = "Failed"
            RequestBoardRefresh()
            ShowWorkerStatus(workerIndex, ClaimStatusText(job.Code, scheme, job.Total, job.LeftCount), Color.Pink)
            Return True
        End Try
        Debug.WriteLine("ChkPro worker=" & (workerIndex + 1).ToString() & " clinic=" & job.Code & " finished=" & finished.ToString())
        If Not finished Then
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                job.State = "Stopped"
                RequestBoardRefresh()
            End If
            Return False
        End If
        job.State = "Done"
        job.ActiveScheme = ""
        RequestBoardRefresh()
        Return True
    End Function

    Private Async Function ClaimAllForPrefixAsync(prefix As String, Optional only As String() = Nothing) As Task
        If _busy OrElse selectedMonth = 0 Then Return
        _busy = True
        Try
            For Each scheme In schemes.Where(Function(s) s.Number.StartsWith(prefix)).ToList()
                If Threading.Volatile.Read(_stopRequested) <> 0 Then Exit For
                If only IsNot Nothing AndAlso only.Length > 0 AndAlso Not only.Contains(scheme.Number) Then Continue For
                selectedScheme = scheme
                FillStoresForScheme(scheme.Number)
                Await RefreshClaimsAllAsync(scheme.Number)
                Await ProcessStoreBatchAsync(scheme.Number)
                If Threading.Volatile.Read(_stopRequested) <> 0 Then Exit For
                Await RefreshClaimsAllAsync(scheme.Number)
            Next
            If Threading.Volatile.Read(_stopRequested) <> 0 Then ShutdownAfterStop()
        Catch ex As Exception
            Logger.LogError("ClaimAllForPrefix", 0, prefix, Nothing, ex)
        Finally
            _busy = False
        End Try
    End Function

    Private Async Function LoginAllForPrefixAsync(prefix As String) As Task
        If prefix = "01" Then
            Await LoginAllMHCAsync()
            Return
        End If
        If _busy Then Return
        _busy = True
        Try
            Dim jobs = logins.Where(Function(l) l.ManagedCareNumber.StartsWith(prefix) AndAlso Not l.Inactive).
                Select(Function(login) Task.Run(Sub()
                                                    Dim ac = ACBs(login.StoreID)
                                                    If ac Is Nothing Then Return
                                                    Try
                                                        login.LoginChrome(ac)
                                                        ShowStoreStatus(login.StoreID, $"{StoreCode(login.StoreID)}  {login.ManagedCareNumber}{vbCrLf}logged in", Color.Lime)
                                                    Catch ex As Exception
                                                        Logger.LogError("LoginAllForPrefix", login.StoreID, login.ManagedCareNumber, Nothing, ex)
                                                        ShowStoreStatus(login.StoreID, $"{StoreCode(login.StoreID)}  login failed", Color.Pink)
                                                    End Try
                                                End Sub)).ToArray()
            Await Task.WhenAll(jobs)
            If Threading.Volatile.Read(_stopRequested) <> 0 Then ShutdownAfterStop()
        Finally
            _busy = False
        End Try
    End Function

    ' MHC keeps one session per store. Log in to 01A only; 01B–01K are reached with SwitchMHCScheme.
    Private Async Function LoginAllMHCAsync() As Task
        If _busy Then Return
        _busy = True
        Try
            Dim jobs = ACBs.ToList().Select(Function(kvp) Task.Run(Sub()
                                                                       Dim ac = kvp.Value
                                                                       If ac Is Nothing Then Return
                                                                       Dim login = logins.FirstOrDefault(Function(l) l.StoreID = kvp.Key AndAlso
                                                                                                                      l.ManagedCareNumber = "01A" AndAlso
                                                                                                                      Not l.Inactive)
                                                                       If login Is Nothing Then
                                                                           Logger.Log("01A", kvp.Key, "No 01A login for this store")
                                                                           ShowStoreStatus(kvp.Key, $"{StoreCode(kvp.Key)}{vbCrLf}no 01A login", Color.Pink)
                                                                           Return
                                                                       End If
                                                                       Try
                                                                           ShowStoreStatus(kvp.Key, $"{StoreCode(kvp.Key)}{vbCrLf}logging in", Color.Khaki)
                                                                           login.LoginChrome(ac)
                                                                           ShowStoreStatus(kvp.Key, $"{StoreCode(kvp.Key)}  01A{vbCrLf}logged in", Color.Lime)
                                                                       Catch ex As Exception
                                                                           Logger.LogError("LoginAllMHC", kvp.Key, "01A", Nothing, ex)
                                                                           ShowStoreStatus(kvp.Key, $"{StoreCode(kvp.Key)}{vbCrLf}login failed", Color.Pink)
                                                                       End Try
                                                                   End Sub)).ToArray()
            Await Task.WhenAll(jobs)
            If Threading.Volatile.Read(_stopRequested) <> 0 Then ShutdownAfterStop()
        Finally
            _busy = False
        End Try
    End Function

    Private Async Function IngestVisitIdsForSelectedAsync() As Task
        If _busy OrElse selectedScheme Is Nothing Then Return
        Dim handler = ClaimHandlerFactory.GetHandler(selectedScheme.Number)
        If handler Is Nothing Then Return
        Dim schemeNumber = selectedScheme.Number
        _busy = True
        Try
            Dim groups = claimGroups.
                Where(Function(kvp) selectedStores.Contains(kvp.Key) AndAlso kvp.Value IsNot Nothing AndAlso ACBs.ContainsKey(kvp.Key) AndAlso ACBs(kvp.Key) IsNot Nothing).
                Select(Function(kvp) New KeyValuePair(Of Integer, List(Of ManagedCareClaim))(kvp.Key, kvp.Value.ToList())).
                ToList()
            Dim tasks = groups.Select(Function(kvp) Task.Run(Sub()
                                                                 Dim ac = ACBs(kvp.Key)
                                                                 Dim done = 0
                                                                 Dim total = kvp.Value.Count
                                                                 For Each claim In kvp.Value
                                                                     Dim left = total - done
                                                                     If Not ReadyForNextClaim(kvp.Key, schemeNumber, total, left) Then Return
                                                                     ShowStoreStatus(kvp.Key, ClaimStatusText(StoreCode(kvp.Key), schemeNumber, total, left), Color.Khaki)
                                                                     Try
                                                                         handler.IngestVisitId(ac, claim.FullLoad())
                                                                         done += 1
                                                                     Catch ex As Exception
                                                                         done += 1
                                                                         Logger.LogError("IngestVisitId", claim.StoreID, schemeNumber, claim.ID, ex)
                                                                         ShowStoreStatus(kvp.Key, ClaimStatusText(StoreCode(kvp.Key), schemeNumber, total, total - done), Color.Pink)
                                                                     End Try
                                                                 Next
                                                                 If Threading.Volatile.Read(_stopRequested) = 0 Then
                                                                     ShowStoreStatus(kvp.Key, ClaimStatusText(StoreCode(kvp.Key), schemeNumber, total, total - done), Color.Lime)
                                                                 End If
                                                             End Sub)).ToArray()
            Await Task.WhenAll(tasks)
            If Threading.Volatile.Read(_stopRequested) <> 0 Then
                ShutdownAfterStop()
                Return
            End If
            Await RefreshClaimsAllAsync(schemeNumber)
        Finally
            _busy = False
        End Try
    End Function

#End Region

    Private Sub FillStoresForScheme(schemeNumber As String)
        selectedStores.Clear()
        For Each store In stores
            Dim hasLogin = logins.Any(Function(x) x.StoreID = store.ID AndAlso
                                                 x.ManagedCareNumber = schemeNumber AndAlso
                                                 Not x.Inactive)
            If hasLogin Then selectedStores.Add(store.ID)
        Next
    End Sub

End Class
