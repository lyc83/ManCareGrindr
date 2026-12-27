Imports System.Collections.Concurrent
Imports System.Data.SqlClient
Imports ManCareGrindr.AspenChrome
Imports OpenQA.Selenium

Partial Public Class Form1
Private Class ClinicJob
        Public StoreId As Integer
        Public Code As String
        Public Total As Integer
        Public LeftCount As Integer
        Public Rank As Integer
        Public Worker As Integer
        Public State As String
        Public ActiveScheme As String
        Public ClaimCursor As Integer
        Public Schemes As List(Of String)
        Public Claims As Dictionary(Of String, List(Of ManagedCareClaim))
    End Class

    Private Class ClinicChip
        Public Host As Panel
        Public Title As Label
        Public Detail As Label
        Public Bar As Panel
        Public Badge As Panel
        Public BadgeText As Label
    End Class

    Private Function SchemeClaimCount(job As ClinicJob, scheme As String) As Integer
        If job Is Nothing OrElse job.Claims Is Nothing OrElse scheme Is Nothing Then Return 0
        If Not job.Claims.ContainsKey(scheme) Then Return 0
        Return job.Claims(scheme).Count
    End Function

    Private _board As Panel
    Private _lblQueueTitle As Label
    Private _lblQueueRate As Label
    Private _boardJobs As New List(Of ClinicJob)
    Private _chips As New Dictionary(Of Integer, ClinicChip)
    Private _boardMax As Integer = 1
    Private _runDone As Integer
    Private _runStarted As DateTime = DateTime.MinValue

    Private _mhcArmed As Boolean
    Private _mhcStarted As Boolean
    Private _mhcQueue As ConcurrentQueue(Of ClinicJob)
    Private _mhcFirst As ClinicJob()
    Private _liveWorkers As Integer
    Private _launchedWorkers As Integer
    Private _workersAtGate As Integer
    Private _workerGeneration(MhcWorkerMax - 1) As Integer
    Private _workerDead(MhcWorkerMax - 1) As Integer
    Private _workerNeedsLaunch(MhcWorkerMax - 1) As Integer
    Private _workerReplacing(MhcWorkerMax - 1) As Integer
    Private _workerWatchOn As Integer
    Private _workerRunning(MhcWorkerMax - 1) As Integer
    Private ReadOnly _queueLock As New Object()

    Private Enum GateResult
        Proceed
        Halt
        Released
    End Enum

    Private Sub ArmClinicJobs(jobs As List(Of ClinicJob))
        If jobs Is Nothing Then jobs = New List(Of ClinicJob)
        Dim ranked = 0
        For Each job In jobs
            ranked += 1
            job.Rank = ranked
            job.State = "Queued"
            job.LeftCount = job.Total
            job.Worker = 0
            job.ActiveScheme = ""
        Next
        Dim alive As New List(Of Integer)
        For i = 0 To _workers.Count - 1
            If Not WorkerIsDead(i) Then alive.Add(i)
        Next
        Dim take = Math.Min(alive.Count, jobs.Count)
        _mhcFirst = New ClinicJob(_workers.Count - 1) {}
        For n = 0 To take - 1
            Dim i = alive(n)
            Dim job = jobs(n)
            job.State = "Paused"
            job.Worker = i + 1
            _mhcFirst(i) = job
        Next
        _mhcQueue = New ConcurrentQueue(Of ClinicJob)(jobs.Skip(take))
        _boardJobs = jobs
        _boardMax = Math.Max(1, If(jobs.Count = 0, 1, jobs.Max(Function(j) j.Total)))
        Threading.Interlocked.Exchange(_runDone, 0)
        _runStarted = DateTime.MinValue
        _mhcArmed = jobs.Count > 0
        _mhcStarted = False
        RebuildQueueBoard()
        For i = 0 To _workers.Count - 1
            Dim job = _mhcFirst(i)
            If job Is Nothing Then
                ShowWorkerStatus(i, "W" & (i + 1), Color.Transparent)
            Else
                Dim n = SchemeClaimCount(job, job.Schemes(0))
                ShowWorkerStatus(i, ClaimStatusText(job.Code, job.Schemes(0), n, n), Color.LightSkyBlue)
            End If
        Next
        HoldQueue()
    End Sub

    Private Function BuildPwsLoginJob() As List(Of ClinicJob)
        Dim login = logins.FirstOrDefault(Function(l) l.StoreID = 1 AndAlso l.ManagedCareNumber = "04B" AndAlso l.IsEnabled AndAlso Not l.Inactive)
        If login Is Nothing Then Return New List(Of ClinicJob)
        Dim store = stores.FirstOrDefault(Function(s) s.ID = login.StoreID)
        Dim claims As New Dictionary(Of String, List(Of ManagedCareClaim))
        claims("04B") = New List(Of ManagedCareClaim)
        Return New List(Of ClinicJob) From {
            New ClinicJob With {
                .StoreId = login.StoreID,
                .Code = If(store Is Nothing OrElse store.Code Is Nothing, login.StoreID.ToString(), store.Code),
                .Total = 1,
                .Schemes = New List(Of String) From {"04B"},
                .Claims = claims
            }
        }
    End Function

    Private Function BuildRhiLoginJob() As List(Of ClinicJob)
        Dim jobs As New List(Of ClinicJob)
        For Each login In logins.Where(Function(l) l.ManagedCareNumber = "08B" AndAlso l.IsEnabled AndAlso Not l.Inactive AndAlso Not String.IsNullOrWhiteSpace(l.UserID)).OrderBy(Function(l) l.StoreID)
            Dim open = ClaimQueries.GetOpenRhiClaims(login.StoreID)
            If open.Count = 0 Then Continue For
            Dim store = stores.FirstOrDefault(Function(s) s.ID = login.StoreID)
            Dim code = If(store Is Nothing OrElse store.Code Is Nothing, login.StoreID.ToString(), store.Code)
            Logger.Log("08B", login.StoreID, "RhiQueue " & code & " " & open.Count.ToString())
            Dim claims As New Dictionary(Of String, List(Of ManagedCareClaim))
            claims("08B") = open
            jobs.Add(New ClinicJob With {
                .StoreId = login.StoreID,
                .Code = code,
                .Total = open.Count,
                .Schemes = New List(Of String) From {"08B"},
                .Claims = claims
            })
        Next
        Return jobs.OrderByDescending(Function(j) j.Total).ThenBy(Function(j) j.StoreId).ToList()
    End Function

    Private Function BuildChkProJobs() As List(Of ClinicJob)
        Dim jobs As New List(Of ClinicJob)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using reset As New SqlCommand("UPDATE mnc.ClaimTrouble SET Status='Waiting', TakenAt=NULL WHERE TroubleCode='CHKPRO' AND Status='Taken'", cn)
                Dim released = reset.ExecuteNonQuery()
                Debug.WriteLine("ChkPro reset taken rows=" & released.ToString())
            End Using
            Using cm As New SqlCommand("
                SELECT c.StoreID, c.Scheme, COUNT(*) AS N
                FROM med.ManagedCareClaim c
                WHERE c.Inactive = 0 AND c.StoreID <> 99
                  AND c.TPAID IS NOT NULL AND LTRIM(RTRIM(c.TPAID)) <> ''
                  AND c.Scheme LIKE '03%'
                  AND EXISTS (
                    SELECT 1 FROM mnc.ClaimTrouble t
                    WHERE t.ClaimId = c.ID AND t.TroubleCode = 'CHKPRO' AND t.Status = 'Waiting')
                GROUP BY c.StoreID, c.Scheme", cn)
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        Dim storeId = rd.GetInt32(0)
                        Dim scheme = rd.GetString(1).Trim()
                        Dim count = rd.GetInt32(2)
                        If scheme = "" OrElse count = 0 Then Continue While
                        Dim store = stores.FirstOrDefault(Function(s) s.ID = storeId)
                        If store Is Nothing Then
                            Debug.WriteLine("ChkPro store=" & storeId.ToString() & " not in clinic list")
                            Continue While
                        End If
                        Dim login = logins.FirstOrDefault(Function(l) l.StoreID = storeId AndAlso l.ManagedCareNumber = scheme AndAlso Not l.Inactive)
                        If login Is Nothing Then
                            Debug.WriteLine("ChkPro store=" & storeId.ToString() & " no login " & scheme)
                            Continue While
                        End If
                        Dim shells As New List(Of ManagedCareClaim)
                        For n = 1 To count
                            shells.Add(New ManagedCareClaim())
                        Next
                        jobs.Add(New ClinicJob With {
                            .StoreId = storeId,
                            .Code = If(store.Code, storeId.ToString()),
                            .Total = count,
                            .Schemes = New List(Of String) From {scheme},
                            .Claims = New Dictionary(Of String, List(Of ManagedCareClaim)) From {{scheme, shells}}
                        })
                    End While
                End Using
            End Using
        End Using
        Return jobs.OrderByDescending(Function(j) j.Total).ThenBy(Function(j) j.StoreId).ToList()
    End Function

    Private Sub StartArmedMhcQueue()
        If Not _mhcArmed OrElse _mhcStarted OrElse _mhcQueue Is Nothing Then Return
        OTPService.StartForClaims(_insurer)
        Try
            ReloadMhcMaps()
        Catch ex As Exception
            Logger.LogError("MhcWorkerQueue", 0, "01", Nothing, ex)
            Return
        End Try
        _mhcStarted = True
        _busy = True
        Dim runSerial = Logger.BeginRun()
        Logger.Log(If(String.IsNullOrEmpty(_insurer), "RUN", _insurer), 0, "start " & runSerial & "Z workers " & _workers.Count.ToString() & " " & _runMode.ToString())
        Threading.Interlocked.Exchange(_runDone, 0)
        _runStarted = DateTime.Now
        ReleaseQueue()
        UpdateWorkerControls()
        Dim queue = _mhcQueue
        Dim first = _mhcFirst
        Threading.Interlocked.Exchange(_workersAtGate, 0)
        Threading.Interlocked.Exchange(_liveWorkers, 0)
        _launchedWorkers = _workers.Count
        For i = 0 To _workers.Count - 1
            Threading.Interlocked.Exchange(_workerNeedsLaunch(i), 0)
            If WorkerIsDead(i) Then
                Dim stranded = If(first Is Nothing OrElse i > first.GetUpperBound(0), Nothing, first(i))
                If stranded IsNot Nothing Then
                    first(i) = Nothing
                    ReturnJobToQueue(stranded)
                End If
                Continue For
            End If
            Dim idx = i
            Dim opening = If(first Is Nothing OrElse idx > first.GetUpperBound(0), Nothing, first(idx))
            Dim gen = Threading.Interlocked.Increment(_workerGeneration(idx))
            Threading.Interlocked.Increment(_liveWorkers)
            Task.Run(Sub() RunMhcWorker(idx, queue, opening, gen))
        Next
    End Sub

    Private Function BuildTrialPwJob(month As Integer, year As Integer, Optional tag As String = "TrialPw") As List(Of ClinicJob)
        ' Temporary: TrialPW trials the catalogue popup on Store 2. TrialSL stays on Store 1.
        Dim storeId = If(String.Equals(tag, "TrialPw", StringComparison.OrdinalIgnoreCase), 2, 1)
        Dim rows = ClaimQueries.GetQueueClaims(New Integer() {storeId}, New String() {"01A"}, month, year, False, False)
        If rows Is Nothing OrElse rows.Count = 0 Then
            Logger.Log("01A", storeId, tag & " queue 0")
            Return New List(Of ClinicJob)
        End If
        Dim store = stores.FirstOrDefault(Function(s) s.ID = storeId)
        Dim code = If(store Is Nothing OrElse store.Code Is Nothing, storeId.ToString(), store.Code)
        Logger.Log("01A", storeId, tag & " queue " & code & " " & rows.Count.ToString())
        Dim claims As New Dictionary(Of String, List(Of ManagedCareClaim))
        claims("01A") = rows
        Return New List(Of ClinicJob) From {
            New ClinicJob With {
                .StoreId = storeId,
                .Code = code,
                .Total = rows.Count,
                .Schemes = New List(Of String) From {"01A"},
                .Claims = claims
            }
        }
    End Function

    ' Temporary. 01B, 01C, and 01G are down on the portal. Remove them from this list when they are back.
    Private Shared ReadOnly MhcPortalDown As String() = {"01B", "01C", "01G"}

    Private Function BuildMhcClinicJobs(schemesToRun As String(), month As Integer, year As Integer, ingestOnly As Boolean, selective As Boolean) As List(Of ClinicJob)
        If schemesToRun IsNot Nothing Then
            Dim kept = schemesToRun.Where(Function(s) Not MhcPortalDown.Contains(s)).ToArray()
            If kept.Length < schemesToRun.Length Then
                Logger.Log(If(String.IsNullOrEmpty(_insurer), "01", _insurer), 0, "queue skip 01B 01C 01G portal down")
                schemesToRun = kept
            End If
        End If
        Dim loginNumber = If(schemesToRun IsNot Nothing AndAlso schemesToRun.Length > 0 AndAlso schemesToRun(0).StartsWith("03"),
                             schemesToRun(0).Substring(0, 2),
                             "01A")
        Dim eligible = stores.Where(Function(store) logins.Any(Function(l) l.StoreID = store.ID AndAlso
                                                                            Not l.Inactive AndAlso
                                                                            If(loginNumber = "01A",
                                                                               l.ManagedCareNumber = "01A",
                                                                               l.ManagedCareNumber.StartsWith(loginNumber)))).ToList()
        Dim rows = ClaimQueries.GetQueueClaims(eligible.Select(Function(s) s.ID), schemesToRun, month, year, ingestOnly, selective)
        Dim found As New List(Of ClinicJob)
        For Each store In eligible
            Dim mine = rows.Where(Function(c) c.StoreID = store.ID).ToList()
            If mine.Count = 0 Then Continue For
            Dim job As New ClinicJob With {
                .StoreId = store.ID,
                .Code = If(store.Code, store.ID.ToString()),
                .Schemes = New List(Of String),
                .Claims = New Dictionary(Of String, List(Of ManagedCareClaim))
            }
            For Each scheme In schemesToRun
                Dim claims = mine.Where(Function(c) String.Equals(c.Scheme, scheme, StringComparison.OrdinalIgnoreCase)).
                    OrderBy(Function(c) c.VisitDate).ToList()
                If claims.Count = 0 Then Continue For
                job.Schemes.Add(scheme)
                job.Claims(scheme) = claims
                job.Total += claims.Count
            Next
            If job.Total > 0 Then found.Add(job)
        Next
        Return found.OrderByDescending(Function(j) j.Total).ThenBy(Function(j) j.StoreId).ToList()
    End Function

    Private Sub NoteClaimCursor(storeId As Integer, schemeNumber As String, claimIndex As Integer)
        Dim job = _boardJobs.FirstOrDefault(Function(j) j.StoreId = storeId AndAlso j.State = "Working")
        If job Is Nothing Then Return
        job.ActiveScheme = schemeNumber
        job.ClaimCursor = claimIndex
    End Sub

    Private Sub NoteBoardClaimDone(storeId As Integer)
        Dim job = _boardJobs.FirstOrDefault(Function(j) j.StoreId = storeId AndAlso j.State = "Working")
        If job Is Nothing Then Return
        job.LeftCount = Math.Max(0, job.LeftCount - 1)
        Threading.Interlocked.Increment(_runDone)
        RequestBoardRefresh()
    End Sub

    Private Sub ReturnJobToQueue(job As ClinicJob)
        If job Is Nothing Then Return
        SyncLock _queueLock
            TrimJobToRemaining(job)
            job.Worker = 0
            job.ActiveScheme = ""
            job.ClaimCursor = 0
            If job.LeftCount <= 0 OrElse job.Schemes Is Nothing OrElse job.Schemes.Count = 0 Then
                job.State = "Done"
                Return
            End If
            job.State = "Queued"
            Dim pending As New List(Of ClinicJob)
            Dim item As ClinicJob = Nothing
            While _mhcQueue IsNot Nothing AndAlso _mhcQueue.TryDequeue(item)
                If item IsNot job Then pending.Add(item)
            End While
            pending.Add(job)
            Dim ordered = pending.OrderByDescending(Function(j) j.LeftCount).ThenBy(Function(j) j.StoreId).ToList()
            If _mhcQueue Is Nothing Then _mhcQueue = New ConcurrentQueue(Of ClinicJob)()
            For Each queued In ordered
                _mhcQueue.Enqueue(queued)
            Next
        End SyncLock
        RequestBoardRefresh()
    End Sub

    Private Sub TrimJobToRemaining(job As ClinicJob)
        If job Is Nothing OrElse job.Schemes Is Nothing OrElse job.Claims Is Nothing Then Return
        Dim schemeAt = 0
        If Not String.IsNullOrEmpty(job.ActiveScheme) Then
            Dim found = job.Schemes.IndexOf(job.ActiveScheme)
            If found >= 0 Then schemeAt = found
        End If
        For i = 0 To schemeAt - 1
            job.Claims.Remove(job.Schemes(i))
        Next
        If schemeAt > 0 Then job.Schemes.RemoveRange(0, schemeAt)
        If job.Schemes.Count > 0 Then
            Dim scheme = job.Schemes(0)
            Dim list As List(Of ManagedCareClaim) = Nothing
            If job.Claims.TryGetValue(scheme, list) AndAlso list IsNot Nothing Then
                Dim skip = Math.Max(0, Math.Min(job.ClaimCursor, list.Count))
                If skip > 0 Then job.Claims(scheme) = list.Skip(skip).ToList()
                If job.Claims(scheme).Count = 0 Then
                    job.Claims.Remove(scheme)
                    job.Schemes.RemoveAt(0)
                End If
            End If
        End If
        job.LeftCount = 0
        For Each scheme In job.Schemes
            If job.Claims.ContainsKey(scheme) Then job.LeftCount += job.Claims(scheme).Count
        Next
    End Sub

End Class
