Imports System.Collections.Concurrent
Imports System.Data.SqlClient
Imports ManCareGrindr.AspenChrome
Imports OpenQA.Selenium

Partial Public Class Form1
Private Sub StartACBs()
        InitDictionaries()
        If _workers.Count > 0 Then Return
        Dim n As Integer = Math.Min(_workerTarget, Math.Max(1, stores.Count))
        Dim opened(n - 1) As AspenChrome
        Parallel.For(0, n, Sub(i)
                               Dim ac As AspenChrome = NewACB(0)
                               ac.CreateAndTitleNewTab("W" & (i + 1))
                               opened(i) = ac
                           End Sub)
        _workers.AddRange(opened)
        EnsureRhiList()
        TileWorkers()
        CascadeWindows(WorkerMap())
    End Sub

    Private Function WorkerMap() As Dictionary(Of Integer, AspenChrome)
        Dim map As New Dictionary(Of Integer, AspenChrome)
        For i = 0 To _workers.Count - 1
            If _workers(i) IsNot Nothing Then map(i) = _workers(i)
        Next
        Return map
    End Function

    Private Function NewACB(storeID As Integer) As AspenChrome
        Return New AspenChrome("", Me.Width, ssY - Me.Height, ssX - Me.Width, 0, storeID)
    End Function

    Private Function NewPlayWorker(workerIndex As Integer) As AspenChrome
        Dim rect = WorkerTileRect(workerIndex)
        Dim ac = New AspenChrome(PlayDriver.Launch(rect.X, rect.Y, rect.Width, rect.Height, workerIndex))
        NoteDebugPort(workerIndex)
        ShowPlayWorkerLabel(workerIndex, ac, "")
        Return ac
    End Function

    Private Function OpenPlaywrightWorkers() As Boolean
        Return _insurer = "01" OrElse _insurer = "03" OrElse _insurer = "08" OrElse _runMode = MhcRunMode.ClaimPw
    End Function

    Private Function WorkerScreen() As Screen
        If Screen.AllScreens Is Nothing OrElse Screen.AllScreens.Length = 0 Then Return Screen.PrimaryScreen
        Return Screen.AllScreens(0)
    End Function

    Private Function ConsoleScreen() As Screen
        Dim home = WorkerScreen()
        For Each s In Screen.AllScreens
            If s.DeviceName <> home.DeviceName Then Return s
        Next
        Return home
    End Function

    Private Sub TileWorkers(Optional only As HashSet(Of Integer) = Nothing)
        Dim area = WorkerScreen().WorkingArea
        Dim n = _workers.Count
        If n = 0 Then Return
        Dim pattern = WorkerRows(n)
        Dim rows = pattern.Length
        Dim rowH = area.Height \ rows
        Dim extraH = area.Height Mod rows
        Dim i = 0
        For r = 0 To rows - 1
            Dim inRow = pattern(r)
            Dim h = rowH + If(r < extraH, 1, 0)
            Dim y = area.Y + r * rowH + Math.Min(r, extraH)
            For col = 0 To inRow - 1
                Dim w As Integer
                Dim x As Integer
                If inRow >= 4 Then
                    w = area.Width \ 3
                    x = area.X + col * ((area.Width - w) \ (inRow - 1))
                    If col = inRow - 1 Then x = area.Right - w
                Else
                    Dim baseW = area.Width \ inRow
                    Dim extraW = area.Width Mod inRow
                    w = baseW + If(col < extraW, 1, 0)
                    x = area.X
                    For c = 0 To col - 1
                        x += baseW + If(c < extraW, 1, 0)
                    Next
                End If
                If i < n AndAlso (only Is Nothing OrElse only.Contains(i)) Then
                    If _workers(i) IsNot Nothing Then
                        _workers(i).Reposition(x, y)
                        _workers(i).Resize(w, h)
                    ElseIf i < _rhi.Count AndAlso _rhi(i) IsNot Nothing AndAlso _rhi(i).IsOpen Then
                        _rhi(i).Place(x, y, w, h)
                    End If
                End If
                i += 1
            Next
        Next
    End Sub

    Private Function WorkerRows(n As Integer) As Integer()
        Select Case n
            Case 1 : Return {1}
            Case 2 : Return {2}
            Case 3 : Return {3}
            Case 4 : Return {4}
            Case 5 : Return {3, 2}
            Case 6 : Return {3, 3}
            Case 7 : Return {4, 3}
            Case 8 : Return {4, 4}
            Case 9 : Return {3, 3, 3}
            Case 10 : Return {4, 3, 3}
            Case 11 : Return {4, 4, 3}
            Case Else : Return {4, 4, 4}
        End Select
    End Function

    Private Sub CascadeWindows(acbs As Dictionary(Of Integer, AspenChrome))
        For Each acb In acbs
            acb.Value.SwitchToMainTab()
        Next
    End Sub

    Private Function ReadyForNextClaim(storeId As Integer, schemeNumber As String, total As Integer, left As Integer, Optional workerIndex As Integer = -1, Optional generation As Integer = 0) As GateResult
        Dim code = StoreCode(storeId)
        If WorkerWasReleased(workerIndex, generation) OrElse WorkerIsDead(workerIndex) Then Return GateResult.Released
        If Threading.Volatile.Read(_stopRequested) <> 0 Then
            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, left), Color.Pink)
            Return GateResult.Halt
        End If
        If Not DriverStillOpen(workerIndex) Then Return GateResult.Released
        If SteppedTrial() Then Return GateResult.Proceed
        If _pauseGate.IsSet Then Return GateResult.Proceed
        Threading.Interlocked.Increment(_workersAtGate)
        Try
            ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, left), Color.LightSkyBlue)
            RequestBoardRefresh()
            Do
                If WorkerWasReleased(workerIndex, generation) OrElse WorkerIsDead(workerIndex) Then Return GateResult.Released
                If Threading.Volatile.Read(_stopRequested) <> 0 Then
                    ShowClaimProgress(storeId, workerIndex, ClaimStatusText(code, schemeNumber, total, left), Color.Pink)
                    Return GateResult.Halt
                End If
                If Not DriverStillOpen(workerIndex) Then Return GateResult.Released
                If _pauseGate.IsSet Then Return GateResult.Proceed
                _pauseGate.Wait(250)
            Loop
        Finally
            Threading.Interlocked.Decrement(_workersAtGate)
            RequestBoardRefresh()
        End Try
    End Function

    Private Function WorkerWasReleased(workerIndex As Integer, generation As Integer) As Boolean
        If workerIndex < 0 OrElse workerIndex > _workerGeneration.GetUpperBound(0) Then Return False
        Return Threading.Volatile.Read(_workerGeneration(workerIndex)) <> generation
    End Function

    Private Function WorkerIsDead(workerIndex As Integer) As Boolean
        If workerIndex < 0 OrElse workerIndex > _workerDead.GetUpperBound(0) Then Return False
        Return Threading.Volatile.Read(_workerDead(workerIndex)) <> 0
    End Function

    Private Function SlotDriverOpen(workerIndex As Integer) As Boolean
        If workerIndex < 0 OrElse workerIndex >= _workers.Count Then Return False
        Dim ac As AspenChrome = Nothing
        Try
            ac = _workers(workerIndex)
        Catch
            Return False
        End Try
        If RhiIsOpen(workerIndex) Then Return True
        Return ac IsNot Nothing AndAlso ac.IsOpen()
    End Function

    ' The worker thread owns the driver while _workerRunning is 1. Call this only from that thread.
    Private Function DriverStillOpen(workerIndex As Integer) As Boolean
        If workerIndex < 0 Then Return True
        If SlotDriverOpen(workerIndex) Then Return True
        KillWorker(workerIndex)
        Return False
    End Function

    ' A newer driver may already own this slot. A generation mismatch must not KillWorker.
    Private Function ClaimAttemptAborted(workerIndex As Integer, generation As Integer, ac As AspenChrome) As Boolean
        If WorkerWasReleased(workerIndex, generation) Then Return True
        If WorkerIsDead(workerIndex) Then Return True
        If ac IsNot Nothing AndAlso Not ac.IsOpen() Then
            KillWorker(workerIndex)
            Return True
        End If
        Return False
    End Function

    Private Function WorkerCanTakeJob(workerIndex As Integer) As Boolean
        If Threading.Volatile.Read(_shuttingDown) <> 0 Then Return False
        If WorkerIsDead(workerIndex) Then Return False
        If SlotDriverOpen(workerIndex) Then Return True
        KillWorker(workerIndex)
        Return False
    End Function

    Private Sub ReturnJobIfMine(workerIndex As Integer, job As ClinicJob)
        If job Is Nothing Then Return
        If job.Worker <> workerIndex + 1 Then Return
        If job.State <> "Working" AndAlso job.State <> "Paused" Then Return
        ReturnJobToQueue(job)
    End Sub

    Private Sub NoteDebugPort(workerIndex As Integer)
        Logger.LogToWorker(workerIndex + 1, If(String.IsNullOrEmpty(_insurer), "01", _insurer), 0, "debug http://127.0.0.1:" & PlayDriver.DebugPort(workerIndex).ToString())
    End Sub

    Private Sub StampLogWorker(workerIndex As Integer)
        If workerIndex < 0 Then Return
        If workerIndex < _workers.Count AndAlso _workers(workerIndex) IsNot Nothing Then
            Dim play = TryCast(_workers(workerIndex).chrome, PlayDriver)
            If play IsNot Nothing Then play.LogWorker = workerIndex + 1
        End If
        If workerIndex < _rhi.Count AndAlso _rhi(workerIndex) IsNot Nothing Then
            _rhi(workerIndex).LogWorker = workerIndex + 1
        End If
    End Sub

    Private Sub KillWorker(workerIndex As Integer)
        If workerIndex < 0 OrElse workerIndex >= _workers.Count Then Return
        If Threading.Interlocked.Exchange(_workerDead(workerIndex), 1) = 1 Then Return
        Threading.Interlocked.Exchange(_workerNeedsLaunch(workerIndex), 0)
        Threading.Interlocked.Increment(_workerGeneration(workerIndex))
        Dim slot = workerIndex + 1
        Dim job As ClinicJob = Nothing
        Dim jobs = _boardJobs
        If jobs IsNot Nothing Then
            job = jobs.FirstOrDefault(Function(j) j.Worker = slot AndAlso (j.State = "Working" OrElse j.State = "Paused"))
        End If
        Dim first As ClinicJob = Nothing
        If _mhcFirst IsNot Nothing AndAlso workerIndex <= _mhcFirst.GetUpperBound(0) Then
            first = _mhcFirst(workerIndex)
            _mhcFirst(workerIndex) = Nothing
        End If
        If job IsNot Nothing AndAlso (job.State = "Working" OrElse job.State = "Paused") Then ReturnJobToQueue(job)
        If first IsNot Nothing AndAlso first IsNot job AndAlso (first.State = "Working" OrElse first.State = "Paused") Then ReturnJobToQueue(first)
        ShowWorkerStatus(workerIndex, "W" & (workerIndex + 1), Color.FromArgb(158, 158, 158))
        Logger.LogToWorker(workerIndex + 1, If(String.IsNullOrEmpty(_insurer), "WRK", _insurer), 0, "killed")
        RequestBoardRefresh()
    End Sub

    Private Function RunStillHasWork() As Boolean
        If _mhcQueue IsNot Nothing Then
            SyncLock _queueLock
                If Not _mhcQueue.IsEmpty Then Return True
            End SyncLock
        End If
        Dim jobs = _boardJobs
        If jobs Is Nothing Then Return False
        Return jobs.Any(Function(j) j.State = "Working" OrElse j.State = "Paused" OrElse j.State = "Queued")
    End Function

    Private Function AcquireWorkerSlot(workerIndex As Integer) As Boolean
        If workerIndex < 0 OrElse workerIndex > _workerRunning.GetUpperBound(0) Then Return False
        Do
            If Threading.Volatile.Read(_shuttingDown) <> 0 Then Return False
            If Threading.Interlocked.CompareExchange(_workerRunning(workerIndex), 1, 0) = 0 Then Return True
            Threading.Thread.Sleep(5)
        Loop
    End Function

    Private Sub EnsureWorkerWatch()
        If Threading.Interlocked.Exchange(_workerWatchOn, 1) <> 0 Then Return
        Task.Run(Sub()
                     While Threading.Volatile.Read(_shuttingDown) = 0
                         Threading.Thread.Sleep(1000)
                         Try
                             WatchWorkerWindows()
                         Catch ex As Exception
                             Logger.LogError("WorkerWatch", 0, "", Nothing, ex)
                         End Try
                     End While
                 End Sub)
    End Sub

    Private Sub WatchWorkerWindows()
        Dim n As Integer
        Try
            n = _workers.Count
        Catch
            Return
        End Try
        For i = 0 To n - 1
            If Threading.Volatile.Read(_shuttingDown) <> 0 Then Return
            If WorkerIsDead(i) Then Continue For
            If Threading.Volatile.Read(_workerReplacing(i)) <> 0 Then Continue For
            If Threading.Interlocked.CompareExchange(_workerRunning(i), -1, 0) <> 0 Then Continue For
            Dim closed As Boolean = False
            Try
                Dim ac As AspenChrome = Nothing
                Try
                    If i < _workers.Count Then ac = _workers(i)
                Catch
                    Exit For
                End Try
                closed = Not RhiIsOpen(i) AndAlso (ac Is Nothing OrElse Not ac.IsOpen())
            Finally
                Threading.Interlocked.Exchange(_workerRunning(i), 0)
            End Try
            If closed Then KillWorker(i)
        Next
    End Sub

    Private Sub ReviveDeadWorkers()
        If Threading.Volatile.Read(_shuttingDown) <> 0 Then Return
        If _workers Is Nothing OrElse _workers.Count = 0 Then Return
        Dim n = _workers.Count
        Dim revived(n - 1) As AspenChrome
        Dim revivedRhi(n - 1) As RhiPlay
        Dim slot(n - 1) As Boolean
        Dim wantPlaywright = (_insurer = "08")
        Dim wantClaimPw = (_runMode = MhcRunMode.TrialPw OrElse _runMode = MhcRunMode.ClaimPw)
        For i = 0 To n - 1
            If Not WorkerIsDead(i) Then Continue For
            slot(i) = True
            Threading.Interlocked.Exchange(_workerReplacing(i), 1)
        Next
        If Not slot.Any(Function(s) s) Then Return
        Parallel.For(0, n, Sub(i)
                               If Not slot(i) Then Return
                               Logger.UseWorker(i + 1)
                               Try
                                   QuitSeleniumSlot(i)
                                   CloseRhiSlot(i)
                                   Try
                                       If wantPlaywright Then
                                           Dim rect = WorkerTileRect(i)
                                           revivedRhi(i) = RhiPlay.Launch(rect.X, rect.Y, rect.Width, rect.Height, i)
                                           NoteDebugPort(i)
                                       ElseIf wantClaimPw Then
                                           Dim rect = WorkerTileRect(i)
                                           revived(i) = New AspenChrome(PlayDriver.Launch(rect.X, rect.Y, rect.Width, rect.Height, i))
                                           NoteDebugPort(i)
                                       Else
                                           Dim ac = NewACB(0)
                                           ac.CreateAndTitleNewTab("W" & (i + 1))
                                           revived(i) = ac
                                       End If
                                   Catch ex As Exception
                                       Logger.LogError("ReviveWorker", 0, If(_insurer, ""), Nothing, ex)
                                   End Try
                               Finally
                                   Logger.UseWorker(0)
                               End Try
                           End Sub)
        Dim placed As New HashSet(Of Integer)
        EnsureRhiList()
        For i = 0 To n - 1
            If Not slot(i) Then Continue For
            If revived(i) IsNot Nothing OrElse revivedRhi(i) IsNot Nothing Then
                _workers(i) = revived(i)
                _rhi(i) = revivedRhi(i)
                StampLogWorker(i)
                Threading.Interlocked.Exchange(_workerNeedsLaunch(i), If(_mhcStarted, 1, 0))
                Threading.Interlocked.Exchange(_workerDead(i), 0)
                placed.Add(i)
            End If
        Next
        If placed.Count > 0 Then TileWorkers(placed)
        For i = 0 To n - 1
            If Not slot(i) Then Continue For
            Threading.Interlocked.Exchange(_workerReplacing(i), 0)
            If revived(i) IsNot Nothing OrElse revivedRhi(i) IsNot Nothing Then ShowWorkerStatus(i, "W" & (i + 1), Color.FromArgb(236, 239, 241))
        Next
    End Sub

    Private Sub LaunchRevivedWorkers()
        If Not _mhcStarted OrElse _mhcQueue Is Nothing Then Return
        Dim queue = _mhcQueue
        For i = 0 To _workers.Count - 1
            If Threading.Interlocked.Exchange(_workerNeedsLaunch(i), 0) <> 1 Then Continue For
            If WorkerIsDead(i) Then Continue For
            Dim idx = i
            Threading.Interlocked.Increment(_liveWorkers)
            Dim gen = Threading.Interlocked.Increment(_workerGeneration(idx))
            Task.Run(Sub() RunMhcWorker(idx, queue, Nothing, gen))
        Next
    End Sub

    Private Sub ShutdownAfterStop()
        If Threading.Interlocked.Exchange(_shuttingDown, 1) <> 0 Then Return
        Try
            KillAllChromeDriver()
            KillAllChromeWithAutomation()
        Catch ex As Exception
            Logger.LogError("Shutdown", 0, "", Nothing, ex)
        End Try
        Application.Exit()
    End Sub

    Private Sub btnPause_Click(sender As Object, e As EventArgs)
        If Threading.Volatile.Read(_stopRequested) <> 0 Then Return
        If _mhcArmed AndAlso Not _mhcStarted Then
            StartArmedMhcQueue()
            Return
        End If
        If Not _mhcStarted Then Return
        If _pauseGate.IsSet Then
            HoldQueue()
            ReviveDeadWorkers()
        Else
            LaunchRevivedWorkers()
            LaunchUnstartedWorkers()
            ReleaseQueue()
        End If
    End Sub

    Private Sub HoldQueue()
        _pauseGate.Reset()
        btnPause.Text = "PLAY"
        btnPause.BackColor = Color.LimeGreen
        btnPause.ForeColor = Color.White
    End Sub

    Private Sub ReleaseQueue()
        _pauseGate.Set()
        btnPause.Text = "PAUSE"
        btnPause.BackColor = Color.RoyalBlue
        btnPause.ForeColor = Color.White
    End Sub

    Private Sub btnStep_Click(sender As Object, e As EventArgs)
        If Threading.Volatile.Read(_trialPwWaiting) = 0 Then Return
        _trialPwGate.Set()
    End Sub

    Private Function WaitTrialPw(workerIndex As Integer, text As String) As Boolean
        If Threading.Volatile.Read(_stopRequested) <> 0 Then Return False
        _trialPwGate.Reset()
        Threading.Interlocked.Exchange(_trialPwWaiting, 1)
        ShowWorkerStatus(workerIndex, text, Color.Goldenrod)
        Logger.Log("01A", 1, TrialTag() & " " & text.Replace(vbCrLf, " "))
        Try
            BeginInvoke(New Action(AddressOf RefreshStage))
        Catch
        End Try
        Do
            If _trialPwGate.WaitOne(250) Then Exit Do
            If Threading.Volatile.Read(_stopRequested) <> 0 Then Exit Do
        Loop
        Dim halted = Threading.Volatile.Read(_stopRequested) <> 0
        Threading.Interlocked.Exchange(_trialPwWaiting, 0)
        Try
            BeginInvoke(New Action(AddressOf RefreshStage))
        Catch
        End Try
        Return Not halted
    End Function

    Private Sub btnStop_Click(sender As Object, e As EventArgs)
        Threading.Interlocked.Exchange(_stopRequested, 1)
        _pauseGate.Set()
        _trialPwGate.Set()
        btnStop.Enabled = False
        btnPause.Enabled = False
        If btnStep IsNot Nothing Then btnStep.Enabled = False
        If Not _busy OrElse Threading.Volatile.Read(_liveWorkers) = 0 Then ShutdownAfterStop()
    End Sub

    Private Sub LaunchUnstartedWorkers()
        If _mhcQueue Is Nothing Then Return
        Dim queue = _mhcQueue
        While _launchedWorkers < _workers.Count
            Dim idx = _launchedWorkers
            _launchedWorkers += 1
            If WorkerIsDead(idx) Then Continue While
            Threading.Interlocked.Exchange(_workerNeedsLaunch(idx), 0)
            Threading.Interlocked.Increment(_liveWorkers)
            Dim gen = Threading.Interlocked.Increment(_workerGeneration(idx))
            Task.Run(Sub() RunMhcWorker(idx, queue, Nothing, gen))
        End While
    End Sub

    Private Sub FinishMhcRun()
        _busy = False
        _mhcArmed = False
        _mhcStarted = False
        _launchedWorkers = 0
        For i = 0 To _workerNeedsLaunch.GetUpperBound(0)
            Threading.Interlocked.Exchange(_workerNeedsLaunch(i), 0)
        Next
        Threading.Interlocked.Exchange(_ingest, 0)
        Try
            BeginInvoke(New Action(AddressOf RefreshStage))
        Catch
        End Try
        RequestBoardRefresh()
        If Threading.Volatile.Read(_stopRequested) <> 0 Then
            Try
                BeginInvoke(New Action(AddressOf ShutdownAfterStop))
            Catch
            End Try
        End If
    End Sub

    Private Function EnsureSeleniumClaim(workerIndex As Integer) As Boolean
        Dim existing = If(workerIndex >= 0 AndAlso workerIndex < _workers.Count, _workers(workerIndex), Nothing)
        If existing IsNot Nothing AndAlso existing.IsOpen() AndAlso Not TypeOf existing.chrome Is PlayDriver Then Return True
        Threading.Interlocked.Exchange(_workerReplacing(workerIndex), 1)
        Try
            QuitSeleniumSlot(workerIndex)
            CloseRhiSlot(workerIndex)
            Dim ac = NewACB(0)
            ac.CreateAndTitleNewTab("W" & (workerIndex + 1))
            _workers(workerIndex) = ac
            Return ac.IsOpen()
        Catch ex As Exception
            Logger.LogError("TrialSl", 0, "01A", Nothing, ex)
            Return False
        Finally
            Threading.Interlocked.Exchange(_workerReplacing(workerIndex), 0)
        End Try
    End Function

    Private Sub ShowPlayWorkerLabel(workerIndex As Integer, ac As AspenChrome, chip As String)
        If ac Is Nothing Then Return
        Dim play = TryCast(ac.chrome, PlayDriver)
        If play Is Nothing Then Return
        Dim title = "W" & (workerIndex + 1).ToString()
        If Not String.IsNullOrWhiteSpace(chip) Then title &= " - " & chip.Trim()
        play.ShowWorkerLabel(title)
    End Sub

    Private Function EnsurePlayClaim(workerIndex As Integer) As Boolean
        Dim existing = If(workerIndex >= 0 AndAlso workerIndex < _workers.Count, _workers(workerIndex), Nothing)
        If existing IsNot Nothing AndAlso TypeOf existing.chrome Is PlayDriver AndAlso existing.IsOpen() Then
            NoteDebugPort(workerIndex)
            Return True
        End If
        Threading.Interlocked.Exchange(_workerReplacing(workerIndex), 1)
        Try
            QuitSeleniumSlot(workerIndex)
            CloseRhiSlot(workerIndex)
            Dim rect = WorkerTileRect(workerIndex)
            Dim ac = New AspenChrome(PlayDriver.Launch(rect.X, rect.Y, rect.Width, rect.Height, workerIndex))
            _workers(workerIndex) = ac
            NoteDebugPort(workerIndex)
            ShowPlayWorkerLabel(workerIndex, ac, "")
            Return ac.IsOpen()
        Catch ex As Exception
            Logger.LogError("TrialPw", 0, "01A", Nothing, ex)
            Return False
        Finally
            Threading.Interlocked.Exchange(_workerReplacing(workerIndex), 0)
        End Try
    End Function

    Private Function EnsureWorkerEngine(workerIndex As Integer, playwright As Boolean) As Boolean
        If playwright Then
            If RhiIsOpen(workerIndex) Then
                NoteDebugPort(workerIndex)
                Return True
            End If
        ElseIf SeleniumIsOpen(workerIndex) Then
            Return True
        End If
        Threading.Interlocked.Exchange(_workerReplacing(workerIndex), 1)
        Try
            If playwright Then
                QuitSeleniumSlot(workerIndex)
                Dim rect = WorkerTileRect(workerIndex)
                Dim session = RhiPlay.Launch(rect.X, rect.Y, rect.Width, rect.Height, workerIndex)
                EnsureRhiList()
                _rhi(workerIndex) = session
                NoteDebugPort(workerIndex)
                Return session IsNot Nothing AndAlso session.IsOpen
            End If
            CloseRhiSlot(workerIndex)
            Dim ac = NewACB(0)
            ac.CreateAndTitleNewTab("W" & (workerIndex + 1))
            _workers(workerIndex) = ac
            TileWorkers(New HashSet(Of Integer) From {workerIndex})
            Return ac.IsOpen()
        Catch ex As Exception
            Logger.LogError("WorkerEngine", 0, If(_insurer, ""), Nothing, ex)
            Return False
        Finally
            Threading.Interlocked.Exchange(_workerReplacing(workerIndex), 0)
        End Try
    End Function

    Private Function RhiIsOpen(workerIndex As Integer) As Boolean
        If workerIndex < 0 OrElse workerIndex >= _rhi.Count Then Return False
        Dim session = _rhi(workerIndex)
        Return session IsNot Nothing AndAlso session.IsOpen
    End Function

    Private Function SeleniumIsOpen(workerIndex As Integer) As Boolean
        If workerIndex < 0 OrElse workerIndex >= _workers.Count Then Return False
        Dim ac = _workers(workerIndex)
        Return ac IsNot Nothing AndAlso ac.IsOpen()
    End Function

    Private Sub EnsureRhiList()
        While _rhi.Count < _workers.Count
            _rhi.Add(Nothing)
        End While
    End Sub

    Private Sub QuitSeleniumSlot(workerIndex As Integer)
        If workerIndex < 0 OrElse workerIndex >= _workers.Count Then Return
        Dim ac = _workers(workerIndex)
        _workers(workerIndex) = Nothing
        Try
            If ac IsNot Nothing Then ac.Quit()
        Catch
        End Try
    End Sub

    Private Sub CloseRhiSlot(workerIndex As Integer)
        If workerIndex < 0 OrElse workerIndex >= _rhi.Count Then Return
        Dim session = _rhi(workerIndex)
        _rhi(workerIndex) = Nothing
        Try
            If session IsNot Nothing Then session.Close()
        Catch
        End Try
    End Sub

    Private Sub CloseAllRhi()
        For i = 0 To _rhi.Count - 1
            CloseRhiSlot(i)
        Next
        RhiPlay.DisposeShared()
    End Sub

    Private Function WorkerTileRect(index As Integer) As Rectangle
        Dim area = WorkerScreen().WorkingArea
        Dim n = Math.Max(_workers.Count, 1)
        Dim pattern = WorkerRows(n)
        Dim rows = pattern.Length
        Dim rowH = area.Height \ rows
        Dim extraH = area.Height Mod rows
        Dim i = 0
        For r = 0 To rows - 1
            Dim inRow = pattern(r)
            Dim h = rowH + If(r < extraH, 1, 0)
            Dim y = area.Y + r * rowH + Math.Min(r, extraH)
            For col = 0 To inRow - 1
                Dim w As Integer
                Dim x As Integer
                If inRow >= 4 Then
                    w = area.Width \ 3
                    x = area.X + col * ((area.Width - w) \ Math.Max(1, inRow - 1))
                    If col = inRow - 1 Then x = area.Right - w
                Else
                    Dim baseW = area.Width \ inRow
                    Dim extraW = area.Width Mod inRow
                    w = baseW + If(col < extraW, 1, 0)
                    x = area.X
                    For c = 0 To col - 1
                        x += baseW + If(c < extraW, 1, 0)
                    Next
                End If
                If i = index Then Return New Rectangle(x, y, w, h)
                i += 1
            Next
        Next
        Return area
    End Function

    Private Sub ApplyWorkerCount(sender As Object, e As EventArgs)
        If Not StageReady() OrElse Not WorkerPoolIdle() Then Return
        Dim target = Math.Max(MhcWorkerMin, Math.Min(MhcWorkerMax, _workerTarget))
        If target < _workers.Count Then
            For i = _workers.Count - 1 To target Step -1
                If _mhcStarted Then ReleaseRunningWorker(i)
                Try
                    If _workers(i) IsNot Nothing Then _workers(i).Quit()
                Catch ex As Exception
                    Logger.LogError("CloseWorker", 0, "", Nothing, ex)
                End Try
                CloseRhiSlot(i)
                Threading.Interlocked.Exchange(_workerDead(i), 0)
                Threading.Interlocked.Exchange(_workerNeedsLaunch(i), 0)
                _workers.RemoveAt(i)
                If i < _rhi.Count Then _rhi.RemoveAt(i)
            Next
            If _mhcStarted Then _launchedWorkers = _workers.Count
        ElseIf target > _workers.Count Then
            Dim first = _workers.Count
            Dim opened(target - first - 1) As AspenChrome
            Dim openedRhi(target - first - 1) As RhiPlay
            For i = 0 To opened.Length - 1
                Threading.Interlocked.Exchange(_workerReplacing(first + i), 1)
                Threading.Interlocked.Exchange(_workerDead(first + i), 0)
                _workers.Add(Nothing)
            Next
            Dim rhi = (_insurer = "08")
            Dim play = OpenPlaywrightWorkers()
            Parallel.For(0, opened.Length, Sub(i)
                                               Dim slot = first + i
                                               Dim ac As AspenChrome = Nothing
                                               If rhi Then
                                                   Dim rect = WorkerTileRect(slot)
                                                   openedRhi(i) = RhiPlay.Launch(rect.X, rect.Y, rect.Width, rect.Height, slot)
                                                   NoteDebugPort(slot)
                                               ElseIf play Then
                                                   ac = NewPlayWorker(slot)
                                               Else
                                                   ac = NewACB(0)
                                                   ac.CreateAndTitleNewTab("W" & (slot + 1))
                                               End If
                                               opened(i) = ac
                                           End Sub)
            EnsureRhiList()
            For i = 0 To opened.Length - 1
                Dim slot = first + i
                _workers(slot) = opened(i)
                If openedRhi(i) IsNot Nothing Then _rhi(slot) = openedRhi(i)
                If opened(i) IsNot Nothing OrElse openedRhi(i) IsNot Nothing Then
                    Threading.Interlocked.Exchange(_workerDead(slot), 0)
                End If
                Threading.Interlocked.Exchange(_workerReplacing(slot), 0)
            Next
        End If
        RebuildWorkerLabels()
        TileWorkers()
        CascadeWindows(WorkerMap())
        If _mhcArmed AndAlso Not _mhcStarted Then RebindPausedWorkers()
        If _mhcStarted Then PaintQueueBoard()
        FitQueueBoard()
        RefreshStage()
    End Sub

    Private Sub ReleaseRunningWorker(workerIndex As Integer)
        Threading.Interlocked.Increment(_workerGeneration(workerIndex))
        Dim slot = workerIndex + 1
        Dim job = _boardJobs.FirstOrDefault(Function(j) j.Worker = slot AndAlso j.State = "Working")
        If job Is Nothing Then Return
        ReturnJobToQueue(job)
    End Sub

    Private Sub RebindPausedWorkers()
        For Each job In _boardJobs
            If job.State = "Paused" OrElse job.State = "Queued" Then
                job.State = "Queued"
                job.Worker = 0
                job.ActiveScheme = ""
            End If
        Next
        Dim openJobs = _boardJobs.Where(Function(j) j.State = "Queued").OrderBy(Function(j) j.Rank).ToList()
        Dim alive As New List(Of Integer)
        For i = 0 To _workers.Count - 1
            If Not WorkerIsDead(i) Then alive.Add(i)
        Next
        Dim take = Math.Min(alive.Count, openJobs.Count)
        _mhcFirst = New ClinicJob(Math.Max(0, _workers.Count - 1)) {}
        For n = 0 To take - 1
            Dim i = alive(n)
            openJobs(n).State = "Paused"
            openJobs(n).Worker = i + 1
            _mhcFirst(i) = openJobs(n)
        Next
        _mhcQueue = New ConcurrentQueue(Of ClinicJob)(openJobs.Skip(take))
        RebuildQueueBoard()
        For i = 0 To _workers.Count - 1
            Dim job = If(_mhcFirst Is Nothing OrElse i > _mhcFirst.GetUpperBound(0), Nothing, _mhcFirst(i))
            If job Is Nothing Then
                ShowWorkerStatus(i, "W" & (i + 1), Color.Transparent)
            Else
                Dim scheme = job.Schemes(0)
                Dim n = SchemeClaimCount(job, scheme)
                ShowWorkerStatus(i, ClaimStatusText(job.Code, scheme, n, n), Color.LightSkyBlue)
            End If
        Next
    End Sub

    Private Sub RebuildWorkerLabels()
        For Each lbl In _workerStatus.Values.ToList()
            If grpWorkers IsNot Nothing Then grpWorkers.Controls.Remove(lbl)
            lbl.Dispose()
        Next
        _workerStatus.Clear()
        BuildStoreStatusLabels()
    End Sub

    Private Function ShownWorkerCount() As Integer
        If _workers.Count > 0 Then Return _workers.Count
        Return _workerTarget
    End Function

    Private Sub BuildStoreStatusLabels()
        Dim host As Control = If(grpWorkers, Me)
        For i = 0 To ShownWorkerCount() - 1
            Dim dead = WorkerIsDead(i)
            Dim lbl As New Label With {
                .AutoSize = False,
                .Font = New Font("Source Sans Pro", 16.0!, FontStyle.Bold),
                .ForeColor = If(dead, Color.FromArgb(97, 97, 97), Color.FromArgb(32, 32, 32)),
                .BackColor = If(dead, Color.FromArgb(158, 158, 158), Color.FromArgb(236, 239, 241)),
                .TextAlign = ContentAlignment.MiddleCenter,
                .Padding = New Padding(6, 0, 6, 0),
                .Text = "W" & (i + 1),
                .Name = "lblWorker" & (i + 1)
            }
            AddHandler lbl.Paint, AddressOf PaintToneBorder
            host.Controls.Add(lbl)
            lbl.BringToFront()
            _workerStatus(i) = lbl
        Next
    End Sub

End Class
