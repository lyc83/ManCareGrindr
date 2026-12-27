Imports System.Collections.Concurrent
Imports System.Data.SqlClient
Imports ManCareGrindr.AspenChrome
Imports OpenQA.Selenium

Partial Public Class Form1

    Private _selection As ClaimSelectionPanel

    Private selectedScheme As ManagedCareScheme
    Private selectedLogin As ManagedCareLogin
    Private selectedStores As New List(Of Integer)
    Private selectedYear As Integer = DateTime.Now.Year
    Private selectedMonth As Integer = 0

    Private palScheme As List(Of Color) = New List(Of Color) From {
        Color.FromArgb(255, 105, 97),
        Color.FromArgb(255, 180, 128),
        Color.FromArgb(248, 243, 141),
        Color.FromArgb(66, 214, 164),
        Color.FromArgb(8, 202, 209),
        Color.FromArgb(89, 173, 246),
        Color.FromArgb(157, 148, 255),
        Color.FromArgb(199, 128, 232)
    }

    Private ACBs As New Dictionary(Of Integer, AspenChrome)
    Private claimGroups As New Dictionary(Of Integer, List(Of ManagedCareClaim))
    Private Const MhcWorkerDefault As Integer = 6
    Private Const MhcWorkerMin As Integer = 1
    Private Const MhcWorkerMax As Integer = 12
    Private Const MhcChipColumns As Integer = 6
    Private _workerTarget As Integer = MhcWorkerDefault
    Private _workers As New List(Of AspenChrome)
    Private _rhi As New List(Of RhiPlay)
    Private _workerStatus As New Dictionary(Of Integer, Label)
    Private _runMode As MhcRunMode = MhcRunMode.Claim
    Private _queueLoaded As Boolean
    Private _insurer As String = ""
    Private grpWorkers As GroupBox
    Private grpQueue As GroupBox
    Private pnlWorkerCtrl As Panel
    Private btnWorkerLess As Button
    Private btnWorkerMore As Button
    Private btnApplyWorkers As Button
    Private lblWorkerCount As Label
    Private btnModeClaim As Button
    Private btnModeClaimAllPw As Button
    Private btnIngest As Button
    Private btnStep As Button
    Private ReadOnly _trialPwGate As New Threading.ManualResetEvent(False)
    Private _trialPwWaiting As Integer
    Private btnClaims As Button
    Private btnClaimRHI As Button
    Private btnClaimPWS As Button
    Private btnMapping As Button
    Private btnScraping As Button
    Private _header As Panel
    Private _lblAppTitle As Label
    Private Const HeaderBandHeight As Integer = 52
    Private btnSubstitutes As Button
    Private _rhiClaimReady As Integer
    Private _pwsReady As Integer
    Private btnChkRet As Button
    Private btnSubRet As Button
    Private btnChkPro As Button
    Private _scraping As Integer
    Private _chkRet As Integer
    Private _subRet As Integer
    Private _chkPro As Integer
    Private _ingest As Integer

    Private Enum MhcRunMode
        Claim
        TrialPw
        TrialSl
        ClaimPw
    End Enum

    Private Function SteppedTrial() As Boolean
        Return _runMode = MhcRunMode.TrialPw OrElse _runMode = MhcRunMode.TrialSl
    End Function

    Private Function TrialTag() As String
        If _runMode = MhcRunMode.TrialSl Then Return "TrialSl"
        Return "TrialPw"
    End Function

    Private ssX As Integer = SystemInformation.WorkingArea.Width
    Private ssY As Integer = SystemInformation.WorkingArea.Height

    Public Sub New()
        InitializeComponent()

        Me.DoubleBuffered = True
        Me.SetStyle(ControlStyles.DoubleBuffer Or ControlStyles.OptimizedDoubleBuffer Or
                    ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint, True)
        Me.UpdateStyles()

        PopulateRefTables()
        KillAllChromeDriver()
        KillAllChromeWithAutomation()

        InitSelectionPanel()
        EnsureWorkerWatch()
    End Sub

    Private Sub InitSelectionPanel()
        _selection = New ClaimSelectionPanel(Me, New Point(8, 8))
        _selection.Build(stores, logins, monthsBack:=6)
        AddHandler _selection.MonthSelected, AddressOf OnMonthSelected
    End Sub

#Region "Selection events"

    Private Sub OnMonthSelected(month As Integer, year As Integer)
        selectedMonth = month
        selectedYear = year
        _selection.HighlightMonth(month, year)
        RefreshStage()
    End Sub

#End Region

#Region "Chrome / windows"

    Private Sub InitDictionaries()
        ACBs = New Dictionary(Of Integer, AspenChrome)
        claimGroups = New Dictionary(Of Integer, List(Of ManagedCareClaim))
        For Each store In stores
            ACBs.Add(store.ID, Nothing)
            claimGroups.Add(store.ID, Nothing)
        Next
    End Sub

    Private Sub ResizeRepositionForm()
        Me.WindowState = FormWindowState.Normal
        Dim scr As Screen = ConsoleScreen()
        Dim x = scr.WorkingArea.Right - Me.Width
        Dim y = scr.WorkingArea.Bottom - Me.Height
        If x < scr.WorkingArea.Left Then x = scr.WorkingArea.Left
        If y < scr.WorkingArea.Top Then y = scr.WorkingArea.Top
        Me.Location = New Point(x, y)
        Me.DrawBorders(3, Color.Navy)
    End Sub

#End Region

#Region "Claims"

    Private _busy As Boolean
    Private _refreshToken As Integer
    Private _stopRequested As Integer
    Private _shuttingDown As Integer
    Private _pauseGate As New Threading.ManualResetEventSlim(False)
    Private _storeStatus As New Dictionary(Of Integer, Label)
    Private btnPause As Button
    Private btnStop As Button

    Private Sub ShowWorkerStatus(workerIndex As Integer, text As String, back As Color)
        Dim lbl As Label = Nothing
        If Not _workerStatus.TryGetValue(workerIndex, lbl) Then Return
        Dim dead = WorkerIsDead(workerIndex)
        If dead Then
            text = "W" & (workerIndex + 1)
            back = Color.FromArgb(158, 158, 158)
        End If
        Dim fore = If(dead, Color.FromArgb(97, 97, 97), Color.FromArgb(32, 32, 32))
        Dim apply As Action = Sub()
                                  lbl.Text = text
                                  lbl.BackColor = back
                                  lbl.ForeColor = fore
                                  lbl.Invalidate()
                              End Sub
        Try
            If lbl.IsHandleCreated AndAlso lbl.InvokeRequired Then
                lbl.BeginInvoke(apply)
            Else
                apply()
            End If
        Catch
        End Try
    End Sub

    Private Sub ShowClaimProgress(storeId As Integer, workerIndex As Integer, text As String, back As Color)
        If workerIndex >= 0 Then
            ShowWorkerStatus(workerIndex, text, back)
        Else
            ShowStoreStatus(storeId, text, back)
        End If
    End Sub

    Private Sub ShowStoreStatus(storeId As Integer, text As String, back As Color)
        Dim lbl As Label = Nothing
        If Not _storeStatus.TryGetValue(storeId, lbl) Then Return
        Dim apply As Action = Sub()
                                  lbl.Text = text
                                  lbl.BackColor = back
                                  lbl.Invalidate()
                              End Sub
        Try
            If lbl.IsHandleCreated AndAlso lbl.InvokeRequired Then
                lbl.BeginInvoke(apply)
            Else
                apply()
            End If
        Catch
        End Try
    End Sub

    Private Function ClaimStatusText(code As String, schemeNumber As String, total As Integer, left As Integer) As String
        Dim done = Math.Max(0, total - left)
        Return $"{code}   {schemeNumber}   {done} / {total}"
    End Function

    Private Function StoreCode(storeId As Integer) As String
        Dim store = stores.FirstOrDefault(Function(s) s.ID = storeId)
        If store Is Nothing OrElse String.IsNullOrWhiteSpace(store.Code) Then Return storeId.ToString()
        Return store.Code
    End Function

#End Region

    Private Sub btnClaimMHCAll_Click(sender As Object, e As EventArgs) Handles btnClaimMHCAll.Click
        SetInsurer("01")
    End Sub

    Private Sub btnClaimFHNAll_Click(sender As Object, e As EventArgs) Handles btnClaimFHNAll.Click
        SetInsurer("03")
    End Sub

    Private Sub RequestBoardRefresh()
        Try
            If IsHandleCreated AndAlso InvokeRequired Then
                BeginInvoke(New Action(AddressOf PaintQueueBoard))
            Else
                PaintQueueBoard()
            End If
        Catch
        End Try
    End Sub

    Private Sub RebuildQueueBoard()
        If _board Is Nothing Then Return
        _board.SuspendLayout()
        _board.Controls.Clear()
        _chips.Clear()
        For Each job In _boardJobs
            Dim chip As New ClinicChip()
            chip.Host = New Panel With {
                .Size = New Size(148, 78),
                .Margin = New Padding(5),
                .BackColor = Color.White
            }
            chip.Title = New Label With {
                .AutoSize = False,
                .Font = New Font("Source Sans Pro", 14.0!, FontStyle.Bold),
                .ForeColor = Color.FromArgb(32, 32, 32),
                .BackColor = Color.Transparent
            }
            chip.Bar = New Panel With {
                .Size = New Size(8, 8),
                .BackColor = Color.FromArgb(25, 118, 210)
            }
            chip.Detail = New Label With {
                .AutoSize = False,
                .Font = New Font("Source Sans Pro", 11.0!, FontStyle.Regular),
                .ForeColor = Color.FromArgb(60, 60, 60),
                .BackColor = Color.Transparent
            }
            chip.Badge = New Panel With {
                .Size = New Size(50, 30),
                .BackColor = Color.Black,
                .Visible = False
            }
            chip.BadgeText = New Label With {
                .Size = New Size(48, 28),
                .Location = New Point(1, 1),
                .Font = New Font("Source Sans Pro", 15.0!, FontStyle.Bold),
                .TextAlign = ContentAlignment.MiddleCenter,
                .BackColor = Color.White,
                .ForeColor = Color.Black
            }
            chip.Badge.Controls.Add(chip.BadgeText)
            chip.Host.Controls.Add(chip.Title)
            chip.Host.Controls.Add(chip.Bar)
            chip.Host.Controls.Add(chip.Detail)
            chip.Host.Controls.Add(chip.Badge)
            AddHandler chip.Host.Paint, AddressOf PaintToneBorder
            _board.Controls.Add(chip.Host)
            _chips(job.StoreId) = chip
        Next
        _board.ResumeLayout()
        LayoutClinicChips()
        PaintQueueBoard()
    End Sub

    Private Sub PaintQueueBoard()
        If _lblQueueTitle Is Nothing OrElse _board Is Nothing Then Return
        Dim total = _boardJobs.Sum(Function(j) j.Total)
        Dim left = _boardJobs.Sum(Function(j) j.LeftCount)
        _lblQueueTitle.Text = $"Claims   Total {total}   Left {left}"
        PaintRunRate()
        UpdateWorkerControls()

        For Each job In _boardJobs
            Dim chip As ClinicChip = Nothing
            If Not _chips.TryGetValue(job.StoreId, chip) Then Continue For
            Dim back As Color
            Dim detail As String
            Dim bar As Color
            If job.State = "Working" Then
                back = Color.FromArgb(255, 236, 179)
                bar = Color.FromArgb(245, 127, 23)
                detail = job.ActiveScheme
            ElseIf job.State = "Done" Then
                back = Color.FromArgb(200, 230, 201)
                bar = Color.FromArgb(46, 125, 50)
                detail = "done"
            ElseIf job.State = "Failed" Then
                back = Color.FromArgb(255, 205, 210)
                bar = Color.FromArgb(198, 40, 40)
                detail = "login failed"
            ElseIf job.State = "Paused" Then
                back = Color.FromArgb(187, 222, 251)
                bar = Color.FromArgb(21, 101, 192)
                detail = "paused"
            ElseIf job.State = "Stopped" Then
                back = Color.FromArgb(255, 205, 210)
                bar = Color.FromArgb(198, 40, 40)
                detail = "stopped"
            Else
                back = Color.White
                bar = Color.FromArgb(144, 164, 174)
                detail = "waiting"
            End If
            chip.Host.BackColor = back
            chip.Host.Invalidate()
            chip.Title.Text = $"{job.Code}   {job.LeftCount} claims"
            chip.Title.Width = Math.Max(10, chip.Host.Width - If(job.Worker > 0, 60, 20))
            chip.Detail.Text = $"{job.Total} claims   {detail}"
            If job.Worker > 0 Then
                chip.BadgeText.Text = "W" & job.Worker
                Dim badgeFace = Color.White
                If job.State = "Working" Then
                    badgeFace = Color.Yellow
                ElseIf job.State = "Done" Then
                    badgeFace = Color.FromArgb(245, 245, 245)
                End If
                chip.Badge.BackColor = badgeFace
                chip.BadgeText.BackColor = badgeFace
                chip.Badge.Visible = True
                chip.Badge.BringToFront()
            Else
                chip.Badge.Visible = False
            End If
            Dim track = Math.Max(8, chip.Host.Width - 20)
            Dim barWidth = CInt(track * job.LeftCount / Math.Max(1, _boardMax))
            If barWidth > track Then barWidth = track
            chip.Bar.Size = New Size(Math.Max(0, barWidth), 8)
            chip.Bar.BackColor = bar
        Next
    End Sub

    Private Sub PaintRunRate()
        If _lblQueueRate Is Nothing Then Return
        Dim done = Threading.Interlocked.CompareExchange(_runDone, 0, 0)
        Dim elapsed = If(_runStarted = DateTime.MinValue, TimeSpan.Zero, DateTime.Now.Subtract(_runStarted))
        If elapsed < TimeSpan.Zero Then elapsed = TimeSpan.Zero
        Dim mins = elapsed.TotalMinutes
        Dim rate = If(mins < 0.05, 0D, Math.Round(CDec(done / mins), 2))
        _lblQueueRate.Text = $"{done} done in {FormatRunTime(elapsed)} ({rate:0.00} / min)"
    End Sub

    Private Function FormatRunTime(elapsed As TimeSpan) As String
        If elapsed.TotalHours >= 1 Then
            Return $"{CInt(Math.Floor(elapsed.TotalHours))}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
        End If
        Return $"{CInt(Math.Floor(elapsed.TotalMinutes))}:{elapsed.Seconds:00}"
    End Function

    Private Function ToneBorder(back As Color) As Color
        If back.A = 0 Then Return Color.Black
        Return Color.FromArgb(255,
                               Math.Max(0, CInt(back.R * 0.45)),
                               Math.Max(0, CInt(back.G * 0.45)),
                               Math.Max(0, CInt(back.B * 0.45)))
    End Function

    Private Sub PaintToneBorder(sender As Object, e As PaintEventArgs)
        Dim box = DirectCast(sender, Control)
        Using pen As New Pen(ToneBorder(box.BackColor), 1)
            e.Graphics.DrawRectangle(pen, 0, 0, box.Width - 1, box.Height - 1)
        End Using
    End Sub

    Private Async Sub Form1_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        BuildGroups()
        BuildStoreStatusLabels()
        BuildRunButtons()
        BuildQueueBoard()
        ResizeRepositionForm()
        FitQueueBoard()
        EnableDrag(Me)
        InitDictionaries()
        RefreshStage()
        Await ApplyPlaytestStartupAsync()
    End Sub

    Private Sub BuildGroups()
        Dim boxFont = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
        grpWorkers = New GroupBox With {.Text = "Workers", .Font = boxFont}
        grpQueue = New GroupBox With {.Text = "Queue", .Font = boxFont}
        pnlWorkerCtrl = New Panel With {.BackColor = Color.FromArgb(236, 239, 241)}
        lblWorkerCount = New Label With {
            .Text = _workerTarget.ToString(),
            .Font = boxFont,
            .TextAlign = ContentAlignment.MiddleCenter,
            .AutoSize = False
        }
        Dim caption = New Label With {
            .Text = "Workers",
            .Font = boxFont,
            .TextAlign = ContentAlignment.MiddleLeft,
            .AutoSize = False
        }
        btnWorkerLess = New Button With {.Text = "−", .Font = boxFont, .FlatStyle = FlatStyle.Flat}
        btnWorkerMore = New Button With {.Text = "+", .Font = boxFont, .FlatStyle = FlatStyle.Flat}
        btnApplyWorkers = New Button With {
            .Text = "APPLY",
            .Font = boxFont,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.Maroon,
            .ForeColor = Color.White
        }
        btnModeClaim = New Button With {.Text = "CLAIM", .Font = boxFont, .FlatStyle = FlatStyle.Flat}
        btnModeClaimAllPw = New Button With {.Text = "CLAIMPW", .Font = boxFont, .FlatStyle = FlatStyle.Flat}
        btnIngest = New Button With {.Text = "INGEST", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(0, 77, 64), .ForeColor = Color.White, .Enabled = False}
        btnClaims = New Button With {.Text = "CLAIMS", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(33, 33, 33), .ForeColor = Color.White}
        btnClaimRHI = New Button With {.Text = "RHI", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(224, 224, 224), .ForeColor = Color.FromArgb(40, 40, 40)}
        btnClaimPWS = New Button With {.Text = "PWS", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(224, 224, 224), .ForeColor = Color.FromArgb(40, 40, 40)}
        btnMapping = New Button With {.Text = "MAPPING", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(69, 90, 100), .ForeColor = Color.White}
        btnScraping = New Button With {.Text = "SCRAPING", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(69, 90, 100), .ForeColor = Color.White}
        btnSubstitutes = New Button With {.Text = "SUBSTITUTES", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(0, 51, 102), .ForeColor = Color.White}


        btnChkRet = New Button With {.Text = "ChkRet", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(21, 101, 192), .ForeColor = Color.White, .Enabled = False}
        btnSubRet = New Button With {.Text = "SubRet", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(230, 81, 0), .ForeColor = Color.White, .Enabled = False}
        btnChkPro = New Button With {.Text = "CHKPRO", .Font = boxFont, .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(106, 27, 154), .ForeColor = Color.White, .Enabled = False}
        btnWorkerLess.FlatAppearance.BorderSize = 0
        btnWorkerMore.FlatAppearance.BorderSize = 0
        btnApplyWorkers.FlatAppearance.BorderSize = 0
        btnModeClaim.FlatAppearance.BorderSize = 0
        btnModeClaimAllPw.FlatAppearance.BorderSize = 0
        btnIngest.FlatAppearance.BorderSize = 0
        btnClaims.FlatAppearance.BorderSize = 0
        btnClaimRHI.FlatAppearance.BorderSize = 0
        btnClaimPWS.FlatAppearance.BorderSize = 0
        btnMapping.FlatAppearance.BorderSize = 0
        btnScraping.FlatAppearance.BorderSize = 0
        _header = New Panel With {.BackColor = Color.FromArgb(33, 33, 33)}
        _lblAppTitle = New Label With {
            .Text = "ClaimGrinder",
            .ForeColor = Color.White,
            .TextAlign = ContentAlignment.MiddleLeft,
            .AutoSize = False,
            .Font = New Font("Source Sans Pro", 18.0!, FontStyle.Bold)
        }
        _header.Controls.Add(_lblAppTitle)
        _header.Controls.Add(btnMapping)
        _header.Controls.Add(btnScraping)
        Controls.Add(_header)
        btnSubstitutes.FlatAppearance.BorderSize = 0


        btnChkRet.FlatAppearance.BorderSize = 0
        btnSubRet.FlatAppearance.BorderSize = 0
        btnChkPro.FlatAppearance.BorderSize = 0
        pnlWorkerCtrl.Controls.Add(caption)
        pnlWorkerCtrl.Controls.Add(btnWorkerLess)
        pnlWorkerCtrl.Controls.Add(lblWorkerCount)
        pnlWorkerCtrl.Controls.Add(btnWorkerMore)
        pnlWorkerCtrl.Controls.Add(btnApplyWorkers)
        pnlWorkerCtrl.Controls.Add(btnModeClaim)
        pnlWorkerCtrl.Controls.Add(btnModeClaimAllPw)
        pnlWorkerCtrl.Controls.Add(btnIngest)
        grpWorkers.Controls.Add(pnlWorkerCtrl)
        grpWorkers.Controls.Add(btnChkRet)
        grpWorkers.Controls.Add(btnSubRet)
        grpWorkers.Controls.Add(btnChkPro)
        grpWorkers.Controls.Add(btnSubstitutes)
        Controls.Add(grpWorkers)
        Controls.Add(grpQueue)
        AddHandler btnWorkerLess.Click, Sub() NudgeWorkers(-1)
        AddHandler btnWorkerMore.Click, Sub() NudgeWorkers(1)
        AddHandler btnApplyWorkers.Click, AddressOf ApplyWorkerCount
        AddHandler btnModeClaim.Click, Sub() SetRunMode(MhcRunMode.Claim)
        AddHandler btnModeClaimAllPw.Click, Sub() SetRunMode(MhcRunMode.ClaimPw)
        AddHandler btnIngest.Click, AddressOf IngestClick
        AddHandler btnClaims.Click, AddressOf ShowClaims
        AddHandler btnClaimRHI.Click, Sub() SetInsurer("08")
        AddHandler btnClaimPWS.Click, Sub() SetInsurer("04")
        AddHandler btnMapping.Click, AddressOf ShowMapping
        AddHandler btnScraping.Click, AddressOf ShowScraping
        AddHandler btnSubstitutes.Click, Sub()
                                             Using dlg As New AlternateListForm()
                                                 dlg.ShowDialog(Me)
                                             End Using
                                         End Sub

        AddHandler btnChkRet.Click, AddressOf ChkRetClick
        AddHandler btnSubRet.Click, AddressOf SubRetClick
        AddHandler btnChkPro.Click, AddressOf ChkProClick
        caption.SetBounds(8, 2, 90, 32)
        btnWorkerLess.SetBounds(104, 2, 36, 32)
        lblWorkerCount.SetBounds(144, 2, 48, 32)
        btnWorkerMore.SetBounds(196, 2, 36, 32)
        btnApplyWorkers.SetBounds(244, 2, 88, 32)
        btnModeClaim.SetBounds(352, 2, 90, 32)
        btnModeClaimAllPw.SetBounds(450, 2, 110, 32)
        btnIngest.SetBounds(568, 2, 100, 32)
        SetRunMode(MhcRunMode.Claim)
    End Sub

    Private Async Sub SetRunMode(mode As MhcRunMode)
        If mode <> MhcRunMode.Claim AndAlso _insurer <> "01" Then Return
        _runMode = mode
        PaintModeButton(btnModeClaim, mode = MhcRunMode.Claim, Color.FromArgb(27, 94, 32))
        PaintModeButton(btnModeClaimAllPw, mode = MhcRunMode.ClaimPw, Color.FromArgb(0, 105, 92))
        If btnPause IsNot Nothing Then FitQueueBoard()
        Await LoadMhcForModeAsync()
    End Sub

    Private Sub PaintModeButton(btn As Button, selected As Boolean, onColor As Color)
        If btn Is Nothing Then Return
        btn.BackColor = If(selected, onColor, Color.FromArgb(224, 224, 224))
        btn.ForeColor = If(selected, Color.White, Color.FromArgb(40, 40, 40))
    End Sub

    Private Sub NudgeWorkers(delta As Integer)
        _workerTarget = Math.Max(MhcWorkerMin, Math.Min(MhcWorkerMax, _workerTarget + delta))
        lblWorkerCount.Text = _workerTarget.ToString()
    End Sub

    Private Function WorkerPoolIdle() As Boolean
        If Threading.Volatile.Read(_stopRequested) <> 0 Then Return False
        If _mhcStarted Then
            Dim live = Threading.Volatile.Read(_liveWorkers)
            Dim parked = Threading.Volatile.Read(_workersAtGate)
            Return Not _pauseGate.IsSet AndAlso live > 0 AndAlso parked >= live
        End If
        If _boardJobs IsNot Nothing AndAlso _boardJobs.Any(Function(j) j.State = "Working") Then Return False
        Return True
    End Function

    Private Sub UpdateWorkerControls()
        RefreshStage()
    End Sub

    Private Function StageReady() As Boolean
        Return selectedMonth <> 0 AndAlso _insurer <> ""
    End Function

    Private Function QueueStoreIds() As HashSet(Of Integer)
        Dim ids As New HashSet(Of Integer)
        If stores Is Nothing OrElse logins Is Nothing Then Return ids
        Dim fhn = _insurer = "03"
        For Each store In stores
            Dim storeId = store.ID
            Dim ok = logins.Any(Function(l) l.StoreID = storeId AndAlso Not l.Inactive AndAlso
                                            If(fhn,
                                               l.ManagedCareNumber IsNot Nothing AndAlso l.ManagedCareNumber.StartsWith("03"),
                                               l.ManagedCareNumber = "01A"))
            If ok Then ids.Add(storeId)
        Next
        Return ids
    End Function

    Private Sub ShowMapping(sender As Object, e As EventArgs)
        Using dlg As New MappingForm()
            dlg.ShowDialog(Me)
        End Using
    End Sub

    Private Sub ShowScraping(sender As Object, e As EventArgs)
        Using dlg As New ScrapingForm(AddressOf StartMhcFullScrape, AddressOf StartPwsFullScrape, AddressOf StartRhiFullScrape)
            dlg.ShowDialog(Me)
        End Using
    End Sub

    Private Sub ShowClaims(sender As Object, e As EventArgs)
        If Not StageReady() Then Return
        Dim codes As New Dictionary(Of Integer, String)
        If stores IsNot Nothing Then
            For Each store In stores
                codes(store.ID) = store.Code
            Next
        End If
        Using dlg As New ClaimViewerForm(selectedYear, selectedMonth, _insurer, codes, QueueStoreIds())
            dlg.ShowDialog(Me)
        End Using
    End Sub

    Private Sub ChkRetClick(sender As Object, e As EventArgs)
        If _insurer <> "03" OrElse _workers.Count = 0 OrElse _mhcStarted Then Return
        If Threading.Volatile.Read(_chkRet) <> 0 OrElse Threading.Volatile.Read(_subRet) <> 0 OrElse Threading.Volatile.Read(_chkPro) <> 0 Then Return
        If Not _mhcArmed OrElse _mhcQueue Is Nothing Then Return
        Threading.Interlocked.Exchange(_chkRet, 1)
        StartArmedMhcQueue()
        If Not _mhcStarted Then
            Threading.Interlocked.Exchange(_chkRet, 0)
            RefreshStage()
        End If
    End Sub

    Private Sub SubRetClick(sender As Object, e As EventArgs)
        If _insurer <> "03" OrElse _workers.Count = 0 OrElse _mhcStarted Then Return
        If Threading.Volatile.Read(_chkRet) <> 0 OrElse Threading.Volatile.Read(_subRet) <> 0 OrElse Threading.Volatile.Read(_chkPro) <> 0 Then Return
        If Not _mhcArmed OrElse _mhcQueue Is Nothing Then Return
        Threading.Interlocked.Exchange(_subRet, 1)
        StartArmedMhcQueue()
        If Not _mhcStarted Then
            Threading.Interlocked.Exchange(_subRet, 0)
            RefreshStage()
        End If
    End Sub

    Private Async Sub IngestClick(sender As Object, e As EventArgs)
        If _insurer <> "01" OrElse _workers.Count = 0 OrElse _mhcStarted OrElse _busy OrElse selectedMonth = 0 Then Return
        _busy = True
        btnIngest.Enabled = False
        Try
            Dim month = selectedMonth
            Dim year = selectedYear
            Dim jobs = Await Task.Run(Function() BuildMhcClinicJobs(schemesMHC, month, year, True, False))
            If jobs.Count = 0 Then
                MessageBox.Show(Me, "No claimed MHC visits in this month are missing a portal visit number.", "INGEST", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            ArmClinicJobs(jobs)
            Threading.Interlocked.Exchange(_ingest, 1)
            StartArmedMhcQueue()
            If Not _mhcStarted Then
                Threading.Interlocked.Exchange(_ingest, 0)
                _mhcArmed = False
                _mhcQueue = Nothing
            End If
        Catch ex As Exception
            Threading.Interlocked.Exchange(_ingest, 0)
            Logger.LogError("Ingest", 0, "01", Nothing, ex)
            MessageBox.Show(Me, ex.Message, "INGEST", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Finally
            If Not _mhcStarted Then _busy = False
            RefreshStage()
        End Try
    End Sub

    Private Async Sub ChkProClick(sender As Object, e As EventArgs)
        If _insurer <> "03" OrElse _workers.Count = 0 OrElse _mhcStarted OrElse _busy Then Return
        If Threading.Volatile.Read(_chkRet) <> 0 OrElse Threading.Volatile.Read(_subRet) <> 0 OrElse Threading.Volatile.Read(_chkPro) <> 0 Then Return
        _busy = True
        btnChkPro.Enabled = False
        Try
            Dim jobs = Await Task.Run(Function() BuildChkProJobs())
            If jobs.Count = 0 Then
                MessageBox.Show(Me, "No CHKPRO claims with a visit number.", "CHKPRO", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            ArmClinicJobs(jobs)
            Threading.Interlocked.Exchange(_chkPro, 1)
            StartArmedMhcQueue()
            If Not _mhcStarted Then
                Threading.Interlocked.Exchange(_chkPro, 0)
                _mhcArmed = False
                _mhcQueue = Nothing
            End If
        Catch ex As Exception
            Threading.Interlocked.Exchange(_chkPro, 0)
            Logger.LogError("ChkPro", 0, "03A", Nothing, ex)
            MessageBox.Show(Me, ex.Message, "CHKPRO", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Finally
            If Not _mhcStarted Then _busy = False
            RefreshStage()
        End Try
    End Sub

    Private Function StoreOneLogin(number As String) As ManagedCareLogin
        If logins Is Nothing Then Return Nothing
        Return logins.FirstOrDefault(Function(l) l.StoreID = 1 AndAlso l.ManagedCareNumber = number AndAlso Not l.Inactive)
    End Function

    Private Sub RefreshStage()
        Dim picked = StageReady()
        Dim idle = WorkerPoolIdle()
        Dim applied = _workers.Count > 0
        Dim alive = Threading.Volatile.Read(_stopRequested) = 0
        If pnlWorkerCtrl IsNot Nothing Then pnlWorkerCtrl.Enabled = picked AndAlso idle
        If btnModeClaim IsNot Nothing Then btnModeClaim.Enabled = applied
        If btnModeClaimAllPw IsNot Nothing Then btnModeClaimAllPw.Enabled = applied AndAlso _insurer = "01"
        If btnIngest IsNot Nothing Then btnIngest.Enabled = applied AndAlso _insurer = "01" AndAlso Not _mhcStarted AndAlso idle
        If btnStep IsNot Nothing Then btnStep.Enabled = alive AndAlso SteppedTrial() AndAlso Threading.Volatile.Read(_trialPwWaiting) <> 0
        If btnClaims IsNot Nothing Then btnClaims.Enabled = picked
        Dim returnIdle = _insurer = "03" AndAlso applied AndAlso Not _mhcStarted AndAlso WorkerPoolIdle() AndAlso Threading.Volatile.Read(_chkRet) = 0 AndAlso Threading.Volatile.Read(_subRet) = 0 AndAlso Threading.Volatile.Read(_chkPro) = 0
        If btnChkRet IsNot Nothing Then btnChkRet.Enabled = returnIdle
        If btnSubRet IsNot Nothing Then btnSubRet.Enabled = returnIdle
        If btnChkPro IsNot Nothing Then btnChkPro.Enabled = returnIdle
        Dim runReady = picked AndAlso applied AndAlso alive
        If btnPause IsNot Nothing Then btnPause.Enabled = runReady
        If btnStop IsNot Nothing Then btnStop.Enabled = runReady

    End Sub

    Private Sub BuildRunButtons()
        btnPause = New Button With {
            .Name = "btnPause",
            .Text = "PLAY",
            .BackColor = Color.LimeGreen,
            .ForeColor = Color.White,
            .Font = New Font("Source Sans Pro", 24.0!, FontStyle.Bold),
            .TextAlign = ContentAlignment.MiddleCenter,
            .FlatStyle = FlatStyle.Flat,
            .Enabled = False
        }
        btnStop = New Button With {
            .Name = "btnStop",
            .Text = "STOP",
            .BackColor = Color.Firebrick,
            .ForeColor = Color.White,
            .Font = New Font("Source Sans Pro", 24.0!, FontStyle.Bold),
            .TextAlign = ContentAlignment.MiddleCenter,
            .FlatStyle = FlatStyle.Flat,
            .Enabled = False
        }
        btnStep = New Button With {
            .Name = "btnStep",
            .Text = "STEP",
            .BackColor = Color.Goldenrod,
            .ForeColor = Color.Black,
            .Font = New Font("Source Sans Pro", 24.0!, FontStyle.Bold),
            .TextAlign = ContentAlignment.MiddleCenter,
            .FlatStyle = FlatStyle.Flat,
            .Enabled = False,
            .Visible = False
        }
        btnPause.FlatAppearance.BorderSize = 0
        btnStop.FlatAppearance.BorderSize = 0
        btnStep.FlatAppearance.BorderSize = 0
        grpWorkers.Controls.Add(btnPause)
        grpWorkers.Controls.Add(btnStep)
        grpWorkers.Controls.Add(btnStop)
        btnPause.BringToFront()
        btnStop.BringToFront()
        AddHandler btnPause.Click, AddressOf btnPause_Click
        AddHandler btnStep.Click, AddressOf btnStep_Click
        AddHandler btnStop.Click, AddressOf btnStop_Click

        btnClaimMHCAll.Font = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
        btnClaimMHCAll.FlatStyle = FlatStyle.Flat
        btnClaimMHCAll.TextAlign = ContentAlignment.MiddleCenter
        btnClaimMHCAll.Text = "MHC"
        btnClaimMHCAll.BringToFront()
        btnClaimFHNAll.Font = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
        btnClaimFHNAll.FlatStyle = FlatStyle.Flat
        btnClaimFHNAll.TextAlign = ContentAlignment.MiddleCenter
        btnClaimFHNAll.Text = "FHN"
        btnClaimFHNAll.BringToFront()
        PaintModeButton(btnClaimMHCAll, False, Color.FromArgb(27, 94, 32))
        PaintModeButton(btnClaimFHNAll, False, Color.FromArgb(21, 101, 192))
        If btnClaims IsNot Nothing Then
            btnClaims.Font = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
            btnClaims.TextAlign = ContentAlignment.MiddleCenter
            If btnClaims.Parent IsNot Me Then Controls.Add(btnClaims)
            btnClaims.BringToFront()
        End If
        If btnClaimRHI IsNot Nothing Then
            btnClaimRHI.Font = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
            btnClaimRHI.TextAlign = ContentAlignment.MiddleCenter
            If btnClaimRHI.Parent IsNot Me Then Controls.Add(btnClaimRHI)
            btnClaimRHI.BringToFront()
        End If
        If btnClaimPWS IsNot Nothing Then
            btnClaimPWS.Font = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
            btnClaimPWS.TextAlign = ContentAlignment.MiddleCenter
            If btnClaimPWS.Parent IsNot Me Then Controls.Add(btnClaimPWS)
            btnClaimPWS.BringToFront()
        End If
        If _header IsNot Nothing Then
            Dim headerFont = New Font("Source Sans Pro", 12.0!, FontStyle.Bold)
            If btnMapping IsNot Nothing Then
                btnMapping.Font = headerFont
                btnMapping.TextAlign = ContentAlignment.MiddleCenter
                If btnMapping.Parent IsNot _header Then _header.Controls.Add(btnMapping)
            End If
            If btnScraping IsNot Nothing Then
                btnScraping.Font = headerFont
                btnScraping.TextAlign = ContentAlignment.MiddleCenter
                If btnScraping.Parent IsNot _header Then _header.Controls.Add(btnScraping)
            End If
        End If
    End Sub

    Private Sub BuildQueueBoard()
        _lblQueueTitle = New Label With {
            .AutoSize = False,
            .Font = New Font("Source Sans Pro", 20.0!, FontStyle.Bold),
            .ForeColor = Color.FromArgb(20, 20, 20),
            .Text = "Claims   Total 0   Left 0"
        }
        _lblQueueRate = New Label With {
            .AutoSize = False,
            .Font = New Font("Source Sans Pro", 20.0!, FontStyle.Regular),
            .ForeColor = Color.FromArgb(20, 20, 20),
            .TextAlign = ContentAlignment.MiddleRight,
            .Text = "0 done in 0:00 (0.00 / min)"
        }
        _board = New Panel With {
            .AutoScroll = True,
            .BackColor = Color.FromArgb(236, 239, 241)
        }
        Dim host As Control = If(grpQueue, Me)
        host.Controls.Add(_lblQueueTitle)
        host.Controls.Add(_lblQueueRate)
        host.Controls.Add(_board)
    End Sub

    Private Sub FitQueueBoard()
        If _board Is Nothing OrElse _lblQueueTitle Is Nothing OrElse grpWorkers Is Nothing Then Return
        Dim gap = 6
        Dim chipH = 64
        Dim slots = Math.Max(1, ShownWorkerCount())
        Dim chipRows = CInt(Math.Ceiling(slots / CDbl(MhcChipColumns)))
        Dim playH = 56
        Dim toolRowY = 62
        Dim chipY = toolRowY + 36 + gap
        Dim playTop = chipY + chipRows * (chipH + gap)
        Dim workersH = playTop + playH + 8
        If _header IsNot Nothing Then
            _header.SetBounds(0, 0, ClientSize.Width, HeaderBandHeight)
            _header.BringToFront()
            If _lblAppTitle IsNot Nothing Then _lblAppTitle.SetBounds(16, 0, 360, HeaderBandHeight)
            If btnScraping IsNot Nothing Then btnScraping.SetBounds(_header.Width - 122, 6, 110, 40)
            If btnMapping IsNot Nothing Then btnMapping.SetBounds(_header.Width - 240, 6, 110, 40)
        End If
        Dim monthY = HeaderBandHeight + 8
        Dim insurerY = monthY + 48
        grpWorkers.SetBounds(8, insurerY + 48, ClientSize.Width - 16, workersH)
        Dim chkW = 100
        Dim subW = 100
        Dim proW = 110
        Dim subsW = 130
        pnlWorkerCtrl.SetBounds(8, 20, Math.Max(200, grpWorkers.Width - 16), 36)
        If btnChkRet IsNot Nothing Then btnChkRet.SetBounds(8, toolRowY, chkW, 36)
        If btnSubRet IsNot Nothing Then btnSubRet.SetBounds(16 + chkW, toolRowY, subW, 36)
        If btnChkPro IsNot Nothing Then btnChkPro.SetBounds(24 + chkW + subW, toolRowY, proW, 36)
        If btnSubstitutes IsNot Nothing Then btnSubstitutes.SetBounds(32 + chkW + subW + proW, toolRowY, subsW, 36)

        Dim inner = grpWorkers.ClientSize.Width - 16
        Dim labelW = Math.Max(60, (inner - gap * (MhcChipColumns - 1)) \ MhcChipColumns)
        For i = 0 To slots - 1
            Dim lbl As Label = Nothing
            If Not _workerStatus.TryGetValue(i, lbl) Then Continue For
            Dim col = i Mod MhcChipColumns
            Dim row = i \ MhcChipColumns
            lbl.SetBounds(8 + col * (labelW + gap), chipY + row * (chipH + gap), labelW, chipH)
            lbl.BringToFront()
        Next
        Dim playWidth = grpWorkers.ClientSize.Width
        If SteppedTrial() AndAlso btnStep IsNot Nothing Then
            Dim third = playWidth \ 3
            btnPause.SetBounds(0, playTop, third, playH)
            btnStep.SetBounds(third, playTop, third, playH)
            btnStep.Visible = True
            btnStop.SetBounds(third * 2, playTop, playWidth - (third * 2), playH)
            btnStep.BringToFront()
        Else
            Dim half = playWidth \ 2
            btnPause.SetBounds(0, playTop, half, playH)
            btnStop.SetBounds(half, playTop, playWidth - half, playH)
            If btnStep IsNot Nothing Then btnStep.Visible = False
        End If
        btnPause.BringToFront()
        btnStop.BringToFront()

        If _selection IsNot Nothing Then
            Dim monthX = 8
            For Each monthBtn In _selection.MonthButtons
                monthBtn.SetBounds(monthX, monthY, 108, 40)
                monthBtn.BringToFront()
                monthX += 109
            Next
        End If
        Dim leftButtons = {btnClaimMHCAll, btnClaimFHNAll, btnClaimRHI, btnClaimPWS}
        Dim left = 8
        For Each btn In leftButtons
            If btn Is Nothing Then Continue For
            btn.SetBounds(left, insurerY, 110, 40)
            btn.BringToFront()
            left += 110 + gap
        Next
        If btnClaims IsNot Nothing Then
            btnClaims.SetBounds(ClientSize.Width - 8 - 110, insurerY, 110, 40)
            btnClaims.BringToFront()
        End If

        Dim qTop = grpWorkers.Bottom + 8
        grpQueue.SetBounds(8, qTop, ClientSize.Width - 16, Math.Max(180, ClientSize.Height - qTop - 8))
        Dim titleW = Math.Max(220, grpQueue.ClientSize.Width \ 2)
        _lblQueueTitle.SetBounds(8, 20, titleW, 40)
        _lblQueueRate.SetBounds(titleW, 20, Math.Max(80, grpQueue.ClientSize.Width - titleW - 12), 40)
        _board.SetBounds(8, 64, grpQueue.ClientSize.Width - 16, Math.Max(80, grpQueue.ClientSize.Height - 72))
        _lblQueueTitle.BringToFront()
        _lblQueueRate.BringToFront()
        _board.BringToFront()
        LayoutClinicChips()
    End Sub

    Private Sub LayoutClinicChips()
        If _board Is Nothing OrElse _boardJobs Is Nothing OrElse _boardJobs.Count = 0 Then Return
        Const cols As Integer = 5
        Const gap As Integer = 8
        Const chipH As Integer = 92
        Const inset As Integer = 8
        Dim rows = CInt(Math.Ceiling(_boardJobs.Count / CDbl(cols)))
        Dim neededH = inset + rows * chipH + Math.Max(0, rows - 1) * gap + inset
        Dim scroll = If(neededH > _board.ClientSize.Height, SystemInformation.VerticalScrollBarWidth, 0)
        Dim innerW = Math.Max(cols * 40, _board.ClientSize.Width - inset * 2 - scroll)
        Dim baseW = (innerW - gap * (cols - 1)) \ cols
        Dim extra = innerW - (baseW * cols + gap * (cols - 1))
        Dim i = 0
        For Each job In _boardJobs
            Dim chip As ClinicChip = Nothing
            If Not _chips.TryGetValue(job.StoreId, chip) Then Continue For
            Dim col = i Mod cols
            Dim row = i \ cols
            Dim w = baseW + If(col < extra, 1, 0)
            Dim x = inset
            For c = 0 To col - 1
                x += baseW + If(c < extra, 1, 0) + gap
            Next
            chip.Host.SetBounds(x, inset + row * (chipH + gap), w, chipH)
            chip.Badge.SetBounds(w - 50, 0, 50, 30)
            chip.Title.SetBounds(10, 9, Math.Max(10, w - 60), 30)
            chip.Detail.SetBounds(10, 56, Math.Max(10, w - 20), 26)
            chip.Bar.Location = New Point(10, 47)
            i += 1
        Next
    End Sub

    Private _dragAttached As New HashSet(Of Control)

    Private Sub EnableDrag(root As Control)
        If root Is Nothing OrElse Not _dragAttached.Add(root) Then Return
        If Not TypeOf root Is Button Then
            AddHandler root.MouseDown, AddressOf ClickDragHandler
        End If
        AddHandler root.ControlAdded, AddressOf PassiveControlAdded
        For Each child As Control In root.Controls
            EnableDrag(child)
        Next
    End Sub

    Private Sub PassiveControlAdded(sender As Object, e As ControlEventArgs)
        EnableDrag(e.Control)
    End Sub

    Private Async Function ApplyPlaytestStartupAsync() As Task
        Const Enabled As Boolean = True
        If Not Enabled Then Return
        _workerTarget = 1
        If lblWorkerCount IsNot Nothing Then lblWorkerCount.Text = "1"
        Dim monthBtn = _selection.MonthButtons.ElementAtOrDefault(0)
        If monthBtn IsNot Nothing Then monthBtn.PerformClick()
        If btnClaimMHCAll IsNot Nothing Then btnClaimMHCAll.PerformClick()
        If btnApplyWorkers IsNot Nothing Then btnApplyWorkers.PerformClick()
        If btnModeClaim IsNot Nothing Then btnModeClaim.PerformClick()
        RefreshStage()
        Await Task.CompletedTask
    End Function

    Private Sub Form1_FormClosing(sender As Object, e As FormClosingEventArgs) Handles MyBase.FormClosing
        Threading.Interlocked.Exchange(_shuttingDown, 1)
        CloseAllRhi()
        KillAllChromeDriver()
        KillAllChromeWithAutomation()
    End Sub

End Class
