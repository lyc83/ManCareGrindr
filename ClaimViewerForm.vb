Imports System.Data.Entity
Imports System.Data.SqlClient
Imports System.Globalization

Public Class ClaimViewerForm
    Inherits Form

    Private ReadOnly _year As Integer
    Private ReadOnly _month As Integer
    Private ReadOnly _prefix As String
    Private ReadOnly _storeCodes As Dictionary(Of Integer, String)
    Private ReadOnly _queueStores As HashSet(Of Integer)
    Private ReadOnly _table As New DataTable()
    Private ReadOnly _grid As New DataGridView()
    Private ReadOnly _scheme As New ComboBox()
    Private ReadOnly _store As New ComboBox()
    Private ReadOnly _status As New ComboBox()
    Private ReadOnly _queue As New ComboBox()
    Private ReadOnly _trouble As New ComboBox()
    Private _troubleChoices As New List(Of String)
    Private ReadOnly _search As New TextBox()
    Private ReadOnly _count As New Label()
    Private ReadOnly _remarks As New TextBox()
    Private ReadOnly _caption As New Panel()
    Private ReadOnly _title As New Label()
    Private ReadOnly _close As New Button()
    Private ReadOnly _actions As New Panel()
    Private ReadOnly _btnReset As New Button()
    Private ReadOnly _btnContext As New Button()
    Private ReadOnly _btnWatch As New Button()
    Private ReadOnly _watchMenu As New ContextMenuStrip()
    Private ReadOnly _watchBar As New Panel()
    Private ReadOnly _watchText As New Label()
    Private ReadOnly _btnStep As New Button()
    Private ReadOnly _btnRun As New Button()
    Private ReadOnly _btnStop As New Button()
    Private _countBeforeWatch As String = ""
    Private _watchStage As String = ""
    Private _context As AspenChrome
    Private _contextStore As Integer = -1
    Private _contextScheme As String = ""
    Private _watch As ClaimWatch
    Private _watching As Integer
    Private _countText As String = ""
    Private _uiFont As Font
    Private _uiFontBold As Font
    Private Shared ReadOnly TitleColor As Color = Color.FromArgb(0, 51, 102)

    Public Sub New(year As Integer, month As Integer, insurerPrefix As String, storeCodes As Dictionary(Of Integer, String), queueStores As HashSet(Of Integer))
        _year = year
        _month = month
        _prefix = If(insurerPrefix, "")
        _storeCodes = If(storeCodes, New Dictionary(Of Integer, String))
        _queueStores = If(queueStores, New HashSet(Of Integer))
        Build()
    End Sub

    Private Sub Build()
        Dim title = New Date(_year, _month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture)
        Dim insurer = If(_prefix = "03", "FHN", "MHC")
        Text = "Claims · " & title & " · " & insurer
        _uiFont = MakeFont(FontStyle.Regular)
        _uiFontBold = MakeFont(FontStyle.Bold)
        Font = _uiFont
        FormBorderStyle = FormBorderStyle.None
        KeyPreview = True
        ShowInTaskbar = False
        StartPosition = FormStartPosition.Manual
        Padding = New Padding(1)
        BackColor = TitleColor
        ClientSize = New Size(800, 640)

        _caption.Dock = DockStyle.Top
        _caption.Height = 36
        _caption.BackColor = TitleColor
        _title.Text = Text
        _title.Dock = DockStyle.Fill
        _title.ForeColor = Color.White
        _title.TextAlign = ContentAlignment.MiddleLeft
        _title.Padding = New Padding(12, 0, 0, 0)
        _close.Text = "✕"
        _close.Dock = DockStyle.Right
        _close.Width = 46
        _close.FlatStyle = FlatStyle.Flat
        _close.ForeColor = Color.White
        _close.BackColor = TitleColor
        _close.FlatAppearance.BorderSize = 0
        _close.FlatAppearance.MouseOverBackColor = Color.FromArgb(198, 40, 40)
        _close.TabStop = False
        _caption.Controls.Add(_title)
        _caption.Controls.Add(_close)
        AddClickDragHandler(_caption, _title)
        AddHandler _close.Click, Sub() Close()

        Dim bar As New Panel With {.Dock = DockStyle.Top, .Height = 42, .BackColor = Color.FromArgb(236, 239, 241)}
        Dim x = 8
        x = AddFilter(bar, "Scheme", _scheme, x, 68, 84)
        x = AddFilter(bar, "Store", _store, x, 52, 84)
        x = AddFilter(bar, "Status", _status, x, 58, 120)
        x = AddFilter(bar, "Queue", _queue, x, 58, 72)
        x = AddFilter(bar, "Trouble", _trouble, x, 62, 150)
        _trouble.DropDownWidth = 280
        Dim searchLbl As New Label With {.Text = "Find", .AutoSize = False, .TextAlign = ContentAlignment.MiddleLeft, .Bounds = New Rectangle(x, 8, 40, 26)}
        _search.Bounds = New Rectangle(x + 42, 9, 180, 24)
        _count.AutoSize = False
        _count.TextAlign = ContentAlignment.MiddleRight
        _count.Bounds = New Rectangle(_search.Right + 12, 6, 240, 30)
        _count.Text = "Loading..."
        bar.Controls.Add(searchLbl)
        bar.Controls.Add(_search)
        bar.Controls.Add(_count)

        _actions.Dock = DockStyle.Top
        _actions.Height = 42
        _actions.BackColor = Color.FromArgb(236, 239, 241)
        _actions.Padding = New Padding(8, 5, 8, 5)
        _btnReset.Text = "RESET CLAIM"
        _btnReset.Dock = DockStyle.Right
        _btnReset.Width = 140
        _btnReset.FlatStyle = FlatStyle.Flat
        _btnReset.BackColor = Color.Maroon
        _btnReset.ForeColor = Color.White
        _btnReset.FlatAppearance.BorderSize = 0
        _btnContext.Text = "LOAD CONTEXT"
        _btnContext.Dock = DockStyle.Right
        _btnContext.Width = 150
        _btnContext.FlatStyle = FlatStyle.Flat
        _btnContext.BackColor = Color.FromArgb(0, 51, 102)
        _btnContext.ForeColor = Color.White
        _btnContext.FlatAppearance.BorderSize = 0
        _btnWatch.Text = "WATCH CLAIM  ▾"
        _btnWatch.Dock = DockStyle.Right
        _btnWatch.Width = 168
        _btnWatch.FlatStyle = FlatStyle.Flat
        _btnWatch.BackColor = Color.FromArgb(20, 90, 40)
        _btnWatch.ForeColor = Color.White
        _btnWatch.FlatAppearance.BorderSize = 0
        _btnWatch.Text = "WATCH CLAIM  ▾"
        For Each stage In New String() {"Select patient", "Procedures", "Drugs", "Submit"}
            Dim chosen = stage
            Dim item As New ToolStripMenuItem(chosen)
            AddHandler item.Click, Sub() WatchClaim(chosen)
            _watchMenu.Items.Add(item)
        Next
        _actions.Controls.Add(_btnWatch)
        _actions.Controls.Add(_btnContext)
        _actions.Controls.Add(_btnReset)
        AddClickDragHandler(_actions)
        AddHandler _btnReset.Click, AddressOf ResetClaims
        AddHandler _btnContext.Click, AddressOf LoadContext
        AddHandler _btnWatch.Click, Sub() _watchMenu.Show(_btnWatch, New Point(0, _btnWatch.Height))

        _watchBar.Dock = DockStyle.Top
        _watchBar.Height = 36
        _watchBar.BackColor = Color.FromArgb(255, 248, 225)
        _watchBar.Visible = False
        _watchText.Dock = DockStyle.Fill
        _watchText.TextAlign = ContentAlignment.MiddleLeft
        _watchText.Padding = New Padding(12, 0, 8, 0)
        _btnStop.Text = "STOP"
        _btnStop.Dock = DockStyle.Right
        _btnStop.Width = 90
        _btnStop.FlatStyle = FlatStyle.Flat
        _btnStop.BackColor = Color.FromArgb(183, 28, 28)
        _btnStop.ForeColor = Color.White
        _btnStop.FlatAppearance.BorderSize = 0
        _btnStop.Enabled = False
        _btnRun.Text = "RUN"
        _btnRun.Dock = DockStyle.Right
        _btnRun.Width = 90
        _btnRun.FlatStyle = FlatStyle.Flat
        _btnRun.BackColor = Color.FromArgb(21, 101, 192)
        _btnRun.ForeColor = Color.White
        _btnRun.FlatAppearance.BorderSize = 0
        _btnRun.Enabled = False
        _btnStep.Text = "STEP"
        _btnStep.Dock = DockStyle.Right
        _btnStep.Width = 90
        _btnStep.FlatStyle = FlatStyle.Flat
        _btnStep.BackColor = Color.FromArgb(46, 125, 50)
        _btnStep.ForeColor = Color.White
        _btnStep.FlatAppearance.BorderSize = 0
        _btnStep.Enabled = False
        _watchBar.Controls.Add(_watchText)
        _watchBar.Controls.Add(_btnStep)
        _watchBar.Controls.Add(_btnRun)
        _watchBar.Controls.Add(_btnStop)
        AddHandler _btnStep.Click, Sub()
                                       _btnStep.Enabled = False
                                       _btnRun.Enabled = False
                                       _watch?.Advance()
                                   End Sub
        AddHandler _btnRun.Click, Sub()
                                      _btnStep.Enabled = False
                                      _btnRun.Enabled = False
                                      _watchText.Text = "Running until " & _watchStage
                                      _watch?.RunThrough()
                                  End Sub
        AddHandler _btnStop.Click, Sub()
                                       _btnStep.Enabled = False
                                       _btnRun.Enabled = False
                                       _btnStop.Enabled = False
                                       _watchText.Text = "Stopping"
                                       UseWaitCursor = False
                                       Cursor.Current = Cursors.Default
                                       _watch?.Abort()
                                   End Sub

        Dim foot As New Panel With {.Dock = DockStyle.Bottom, .Height = 40, .BackColor = Color.FromArgb(250, 250, 250)}
        _remarks.Dock = DockStyle.Fill
        _remarks.ReadOnly = True
        _remarks.BorderStyle = BorderStyle.None
        _remarks.BackColor = Color.FromArgb(250, 250, 250)
        _remarks.TabStop = False
        _remarks.ShortcutsEnabled = True
        foot.Controls.Add(_remarks)
        foot.Padding = New Padding(8, 8, 8, 8)
        AddHandler _remarks.MouseDoubleClick, Sub() CopyText(_remarks.Text)

        _grid.Dock = DockStyle.Fill
        _grid.ReadOnly = True
        _grid.AllowUserToAddRows = False
        _grid.AllowUserToDeleteRows = False
        _grid.AllowUserToResizeRows = False
        _grid.RowHeadersVisible = False
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
        _grid.MultiSelect = True
        _grid.AutoGenerateColumns = False
        _grid.BackgroundColor = Color.White
        _grid.BorderStyle = BorderStyle.None
        _grid.RowTemplate.Height = 24
        _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None
        _grid.ShowCellToolTips = True
        _grid.ColumnHeadersHeight = 28
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        _grid.EnableHeadersVisualStyles = False
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(33, 33, 33)
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(227, 242, 253)
        _grid.DefaultCellStyle.SelectionForeColor = Color.Black
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None
        AddCol("Store", "Store", 56, align:=DataGridViewContentAlignment.MiddleCenter)
        AddCol("Scheme", "Scheme", 56, align:=DataGridViewContentAlignment.MiddleCenter)
        AddCol("VisitDate", "VisitDate", 92, "dd-MMM-yy", DataGridViewContentAlignment.MiddleCenter)
        AddCol("NRIC", "NRIC", 104, align:=DataGridViewContentAlignment.MiddleCenter)
        AddCol("Member", "MemberID", 84, align:=DataGridViewContentAlignment.MiddleCenter)
        AddCol("Patient", "PatientName", 280)
        AddCol("Amount", "Amt", 58, "0.00", DataGridViewContentAlignment.MiddleRight)
        AddCol("TPAID", "TPAID", 98)
        AddCol("Status", "Status", 96, align:=DataGridViewContentAlignment.MiddleCenter)
        AddCol("Trouble", "Trouble", 150)
        AddCol("Queue", "Queue", 52, align:=DataGridViewContentAlignment.MiddleCenter)
        AddCol("Remarks", "Remarks", 430)
        AddCol("ClaimId", "ClaimId", 0)
        AddCol("DateClaim", "DateClaim", 0)
        AddCol("StoreId", "StoreId", 0)
        AddCol("TroubleKey", "TroubleKey", 0)
        AddCol("TroubleDetail", "TroubleDetail", 0)
        _grid.Columns("ClaimId").Visible = False
        _grid.Columns("DateClaim").Visible = False
        _grid.Columns("StoreId").Visible = False
        _grid.Columns("TroubleKey").Visible = False
        _grid.Columns("TroubleDetail").Visible = False

        Controls.Add(_grid)
        Controls.Add(foot)
        Controls.Add(_watchBar)
        Controls.Add(_actions)
        Controls.Add(bar)
        Controls.Add(_caption)
        ApplyFont(Me)
        _title.Font = _uiFontBold
        _btnReset.Font = _uiFontBold
        _btnContext.Font = _uiFontBold
        _btnWatch.Font = _uiFontBold
        _btnStep.Font = _uiFontBold
        _btnRun.Font = _uiFontBold
        _btnStop.Font = _uiFontBold
        _watchMenu.Font = _uiFont
        _grid.Columns("Queue").DefaultCellStyle.Font = _uiFontBold

        AddHandler _scheme.SelectedIndexChanged, AddressOf FilterChanged
        AddHandler _store.SelectedIndexChanged, AddressOf FilterChanged
        AddHandler _status.SelectedIndexChanged, AddressOf FilterChanged
        AddHandler _queue.SelectedIndexChanged, AddressOf FilterChanged
        AddHandler _trouble.SelectedIndexChanged, AddressOf FilterChanged
        AddHandler _search.TextChanged, AddressOf FilterChanged
        AddHandler _grid.SelectionChanged, AddressOf GridSelectionChanged
        AddHandler _grid.CurrentCellChanged, Sub() _grid.Invalidate()
        AddHandler _grid.CellFormatting, AddressOf GridCellFormatting
        AddHandler _grid.CellDoubleClick, AddressOf GridCellDoubleClick
        AddHandler _grid.CellToolTipTextNeeded, AddressOf GridToolTip
    End Sub

    Private Function AddFilter(bar As Panel, caption As String, box As ComboBox, x As Integer, labelWidth As Integer, boxWidth As Integer) As Integer
        Dim lbl As New Label With {.Text = caption, .AutoSize = False, .TextAlign = ContentAlignment.MiddleLeft, .Bounds = New Rectangle(x, 8, labelWidth, 26)}
        box.DropDownStyle = ComboBoxStyle.DropDownList
        box.Bounds = New Rectangle(x + labelWidth + 8, 9, boxWidth, 24)
        bar.Controls.Add(lbl)
        bar.Controls.Add(box)
        Return box.Right + 16
    End Function

    Private Sub AddCol(name As String, header As String, width As Integer, Optional format As String = "", Optional align As DataGridViewContentAlignment = DataGridViewContentAlignment.MiddleLeft, Optional wrap As Boolean = False)
        Dim col As New DataGridViewTextBoxColumn With {.Name = name, .DataPropertyName = name, .HeaderText = header, .Width = width, .SortMode = DataGridViewColumnSortMode.Automatic}
        If format <> "" Then col.DefaultCellStyle.Format = format
        col.DefaultCellStyle.Alignment = align
        col.HeaderCell.Style.Alignment = align
        If wrap Then col.DefaultCellStyle.WrapMode = DataGridViewTriState.True
        _grid.Columns.Add(col)
    End Sub

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        Dim scr = If(Owner IsNot Nothing, Screen.FromControl(Owner), Screen.PrimaryScreen)
        Dim area = scr.WorkingArea
        Dim columns = 0
        For Each col As DataGridViewColumn In _grid.Columns
            If col.Visible Then columns += col.Width
        Next
        Dim wanted = columns + Padding.Horizontal + SystemInformation.VerticalScrollBarWidth
        Dim w = Math.Min(wanted, Math.Max(760, area.Width - 24))
        Dim h = CInt(Math.Round(scr.Bounds.Height * 0.8))
        If h > area.Height - 8 Then h = area.Height - 8
        ClientSize = New Size(w, h)
        Dim x = area.Right - Width - 50
        If x < area.Left Then x = area.Left
        Location = New Point(x, area.Top + (area.Height - Height) \ 2)
        _count.Width = Math.Max(120, ClientSize.Width - _count.Left - 12)
        BeginInvoke(New Action(AddressOf LoadRows))
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If keyData = Keys.Escape Then
            Close()
            Return True
        End If
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Private Function MakeFont(style As FontStyle) As Font
        Dim dpiY As Single = 96.0F
        Using g = CreateGraphics()
            dpiY = g.DpiY
        End Using
        If dpiY <= 0 Then dpiY = 96.0F
        Return New Font("Source Sans Pro", 9.0F + (2.0F * 72.0F / dpiY), style, GraphicsUnit.Point)
    End Function

    Private Sub ApplyFont(root As Control)
        root.Font = _uiFont
        For Each child As Control In root.Controls
            ApplyFont(child)
        Next
        _grid.DefaultCellStyle.Font = _uiFont
        _grid.ColumnHeadersDefaultCellStyle.Font = _uiFontBold
        _grid.RowsDefaultCellStyle.Font = _uiFont
    End Sub

    Private Sub LoadRows()
        Try
            Dim fromDate = New Date(_year, _month, 1)
            Dim toDate = fromDate.AddMonths(1)
            Dim raw As IList
            Using db As New ProdDB
                raw = db.ManagedCareClaims.AsNoTracking().
                    Where(Function(x) x.Inactive = False AndAlso
                                      x.VisitDate >= fromDate AndAlso
                                      x.VisitDate < toDate AndAlso
                                      x.Scheme.StartsWith(_prefix)).
                    Select(Function(x) New With {
                        x.ID, x.StoreID, x.VisitDate, x.Scheme, x.PatientName, x.NRIC, x.MemberID,
                        x.Amount, x.TPAID, x.DoneBy, x.DateClaim, x.Remarks
                    }).ToList()
            End Using

            _table.Columns.Add("Store", GetType(String))
            _table.Columns.Add("VisitDate", GetType(Date))
            _table.Columns.Add("Scheme", GetType(String))
            _table.Columns.Add("Patient", GetType(String))
            _table.Columns.Add("NRIC", GetType(String))
            _table.Columns.Add("Member", GetType(String))
            _table.Columns.Add("Amount", GetType(Decimal))
            _table.Columns.Add("TPAID", GetType(String))
            _table.Columns.Add("Status", GetType(String))
            _table.Columns.Add("Queue", GetType(String))
            _table.Columns.Add("Remarks", GetType(String))
            _table.Columns.Add("ClaimId", GetType(Integer))
            _table.Columns.Add("DateClaim", GetType(Date))
            _table.Columns.Add("StoreId", GetType(Integer))
            _table.Columns.Add("Trouble", GetType(String))
            _table.Columns.Add("TroubleKey", GetType(String))
            _table.Columns.Add("TroubleDetail", GetType(String))

            Dim troubles = LoadTroubles(fromDate, toDate)

            For Each row In raw
                Dim storeId As Integer = CInt(row.StoreID)
                If storeId = 99 Then Continue For
                Dim code As String = Nothing
                If Not _storeCodes.TryGetValue(storeId, code) OrElse String.IsNullOrWhiteSpace(code) Then code = storeId.ToString()
                Dim remarks = Convert.ToString(row.Remarks)
                Dim doneObj = row.DoneBy
                Dim doneBy As Integer? = If(doneObj Is Nothing OrElse IsDBNull(doneObj), CType(Nothing, Integer?), CInt(doneObj))
                Dim scheme = Convert.ToString(row.Scheme)
                Dim amountMissing = row.Amount Is Nothing OrElse IsDBNull(row.Amount)
                Dim claimId = CInt(row.ID)
                Dim troubleText = ""
                Dim troubleKey = ""
                Dim troubleDetail = ""
                Dim lines As List(Of TroubleLine) = Nothing
                If troubles.TryGetValue(claimId, lines) AndAlso lines IsNot Nothing AndAlso lines.Count > 0 Then
                    Dim codes As New List(Of String)
                    Dim details As New List(Of String)
                    For Each line In lines
                        If Not codes.Contains(line.Code) Then codes.Add(line.Code)
                        Dim text = line.Code & " · " & line.Status
                        If line.Note <> "" Then text &= " · " & line.Note.Replace(vbCr, " ").Replace(vbLf, " ")
                        details.Add(text)
                    Next
                    troubleText = String.Join(", ", codes)
                    troubleKey = "|" & String.Join("|", codes) & "|"
                    troubleDetail = String.Join(vbCrLf, details)
                End If
                _table.Rows.Add(
                    code,
                    CDate(row.VisitDate),
                    scheme,
                    Convert.ToString(row.PatientName),
                    Convert.ToString(row.NRIC),
                    Convert.ToString(row.MemberID),
                    DbOrNull(row.Amount),
                    Convert.ToString(row.TPAID),
                    StatusOf(doneBy, Convert.ToString(row.TPAID), remarks),
                    QueueMark(storeId, scheme, amountMissing, Not doneBy.HasValue),
                    remarks,
                    claimId,
                    DbOrNull(row.DateClaim),
                    storeId,
                    troubleText,
                    troubleKey,
                    troubleDetail)
            Next

            FillChoices()
            _grid.DataSource = _table.DefaultView
            _grid.Sort(_grid.Columns("Remarks"), System.ComponentModel.ListSortDirection.Ascending)
            ApplyFilter()
        Catch ex As Exception
            _count.Text = "Load failed"
            _remarks.Text = ex.Message
        End Try
    End Sub

    Private Function QueueMark(storeId As Integer, scheme As String, amountMissing As Boolean, notDone As Boolean) As String
        If ClaimQueries.OnWorkerQueue(storeId, scheme, amountMissing, notDone, _prefix, _queueStores) Then Return "✓"
        Return ""
    End Function

    Private Shared Function DbOrNull(value As Object) As Object
        If value Is Nothing OrElse IsDBNull(value) Then Return DBNull.Value
        Return value
    End Function

    Private Shared Function StatusOf(doneBy As Integer?, tpa As String, remarks As String) As String
        Dim note = If(remarks, "").Trim()
        If note.StartsWith("Changed From", StringComparison.OrdinalIgnoreCase) Then Return "Waiting"
        If doneBy.HasValue AndAlso Not String.IsNullOrWhiteSpace(tpa) Then Return "Done"
        If note <> "" Then Return "Failed"
        If doneBy.HasValue Then Return "No VisitID"
        Return "Waiting"
    End Function

    Private Sub FillChoices()
        FillCombo(_scheme, DistinctValues("Scheme"))
        FillCombo(_store, StoreChoices())
        FillCombo(_status, New String() {"Done", "No VisitID", "Failed", "Waiting"}, "Failed")
        FillCombo(_queue, New String() {"Yes", "No"})
        FillCombo(_trouble, _troubleChoices)
    End Sub

    Private Function StoreChoices() As IEnumerable(Of String)
        Dim idByCode As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each kvp In _storeCodes
            If kvp.Key = 99 OrElse String.IsNullOrWhiteSpace(kvp.Value) Then Continue For
            Dim existing As Integer
            If Not idByCode.TryGetValue(kvp.Value, existing) OrElse kvp.Key < existing Then idByCode(kvp.Value) = kvp.Key
        Next
        Return DistinctValues("Store").
            Where(Function(code) Not String.Equals(code, "99", StringComparison.OrdinalIgnoreCase)).
            OrderBy(Function(code)
                        Dim id As Integer
                        If idByCode.TryGetValue(code, id) Then Return id
                        If Integer.TryParse(code, id) Then Return id
                        Return Integer.MaxValue
                    End Function).
            ThenBy(Function(code) code)
    End Function

    Private Function DistinctValues(column As String) As IEnumerable(Of String)
        Return _table.AsEnumerable().
            Select(Function(r) r.Field(Of String)(column)).
            Where(Function(s) Not String.IsNullOrWhiteSpace(s)).
            Distinct().
            OrderBy(Function(s) s)
    End Function

    Private Sub FillCombo(box As ComboBox, values As IEnumerable(Of String), Optional selected As String = Nothing)
        RemoveHandler box.SelectedIndexChanged, AddressOf FilterChanged
        box.Items.Clear()
        box.Items.Add("All")
        For Each value In values
            box.Items.Add(value)
        Next
        Dim index = 0
        If Not String.IsNullOrEmpty(selected) Then
            Dim found = box.Items.IndexOf(selected)
            If found >= 0 Then index = found
        End If
        box.SelectedIndex = index
        AddHandler box.SelectedIndexChanged, AddressOf FilterChanged
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        _watch?.Abort()
        MyBase.OnFormClosed(e)
        Dim ac = _context
        _context = Nothing
        _contextStore = -1
        If ac Is Nothing Then Return
        Try
            ac.Quit()
        Catch
        End Try
    End Sub

    Private Async Sub LoadContext(sender As Object, e As EventArgs)
        If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.IsNewRow Then
            MessageBox.Show(Me, "Highlight a claim first.", "LOAD CONTEXT", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim drv = TryCast(_grid.CurrentRow.DataBoundItem, DataRowView)
        If drv Is Nothing Then Return
        Dim storeId = CInt(drv("StoreId"))
        Dim scheme = Convert.ToString(drv("Scheme"))
        If scheme Is Nothing Then scheme = ""
        Dim fhn = scheme.StartsWith("03", StringComparison.OrdinalIgnoreCase)
        If Not fhn AndAlso Not scheme.StartsWith("01", StringComparison.OrdinalIgnoreCase) Then
            MessageBox.Show(Me, "LOAD CONTEXT logs into MHC or FHN. This claim is " & scheme & ".", "LOAD CONTEXT", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim loginNumber = If(fhn, scheme, "01A")
        Dim login = logins.FirstOrDefault(Function(l) l.StoreID = storeId AndAlso l.ManagedCareNumber = loginNumber AndAlso Not l.Inactive)
        If login Is Nothing Then
            MessageBox.Show(Me, "No " & loginNumber & " login for this clinic.", "LOAD CONTEXT", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If

        _btnContext.Enabled = False
        UseWaitCursor = True
        Try
            Dim claimId = CInt(drv("ClaimId"))
            Dim spot As New Rectangle(Left - Width, Top, Width, Height)
            Await Task.Run(Sub()
                               If fhn Then
                                   OpenFhnContext(login, scheme, spot)
                                   Return
                               End If
                               OpenClaimContext(login, scheme, spot)
                               Dim stub As New ManagedCareClaim()
                               stub.ID = claimId
                               Dim full = stub.FullLoad()
                               If full Is Nothing Then Throw New InvalidOperationException("Claim not found.")
                               Dim handler As New MhcClaimHandler()
                               handler.OpenAddNormalVisitFirstSearch(_context, full)
                           End Sub)
            _count.Text = "Context " & Convert.ToString(drv("Store")) & " " & scheme & If(fhn, " logged in", " searched")
        Catch ex As Exception
            MessageBox.Show(Me, ex.Message, "LOAD CONTEXT", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Finally
            UseWaitCursor = False
            _btnContext.Enabled = True
        End Try
    End Sub

    Private Async Sub WatchClaim(stage As String)
        If Threading.Interlocked.Exchange(_watching, 1) = 1 Then Return
        Dim drv As DataRowView = Nothing
        Try
            If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.IsNewRow Then
                MessageBox.Show(Me, "Highlight a Failed or Waiting claim first.", "WATCH CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            drv = TryCast(_grid.CurrentRow.DataBoundItem, DataRowView)
            If drv Is Nothing Then Return
            Dim status = Convert.ToString(drv("Status"))
            If Not String.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase) AndAlso
               Not String.Equals(status, "Waiting", StringComparison.OrdinalIgnoreCase) Then
                MessageBox.Show(Me, "WATCH CLAIM only runs on Failed or Waiting claims.", "WATCH CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            Dim scheme = Convert.ToString(drv("Scheme"))
            If scheme Is Nothing Then scheme = ""
            Dim fhn = scheme.StartsWith("03", StringComparison.OrdinalIgnoreCase)
            If Not fhn AndAlso Not scheme.StartsWith("01", StringComparison.OrdinalIgnoreCase) Then
                MessageBox.Show(Me, "WATCH CLAIM logs into MHC or FHN. This claim is " & scheme & ".", "WATCH CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            Dim storeId = CInt(drv("StoreId"))
            Dim loginNumber = If(fhn, scheme, "01A")
            Dim login = logins.FirstOrDefault(Function(l) l.StoreID = storeId AndAlso l.ManagedCareNumber = loginNumber AndAlso Not l.Inactive)
            If login Is Nothing Then
                MessageBox.Show(Me, "No " & loginNumber & " login for this clinic.", "WATCH CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If

            _btnWatch.Enabled = False
            _btnContext.Enabled = False
            _btnStep.Enabled = False
            _btnRun.Enabled = False
            _btnStop.Enabled = True
            _watchStage = stage
            _countBeforeWatch = _count.Text
            _watchBar.Visible = True
            _watchText.Text = "Starting"
            Dim spot As New Rectangle(Left - Width, Top, Width, Height)
            Dim watch As New ClaimWatch(stage)
            _watch = watch
            AddHandler watch.Waiting, AddressOf OnWatchWaiting
            Dim needContext = _context Is Nothing OrElse Not _context.IsOpen() OrElse _contextStore <> storeId OrElse Not String.Equals(_contextScheme, scheme, StringComparison.OrdinalIgnoreCase)
            If needContext Then
                UseWaitCursor = True
                Await Task.Run(Sub()
                                   If fhn Then
                                       OpenFhnContext(login, scheme, spot)
                                   Else
                                       OpenClaimContext(login, scheme, spot)
                                   End If
                               End Sub)
                UseWaitCursor = False
            End If
            If watch.Aborted Then
                Try
                    If _context IsNot Nothing AndAlso _context.IsOpen() Then
                        _context.chrome.Navigate().GoToUrl("about:blank")
                    End If
                Catch
                End Try
                Return
            End If

            Dim claimId = CInt(drv("ClaimId"))
            Dim full As ManagedCareClaim = Nothing
            Dim result = Await Task.Run(Function()
                                            Dim stub As New ManagedCareClaim()
                                            stub.ID = claimId
                                            full = stub.FullLoad()
                                            If full Is Nothing Then Return ClaimResult.Failed
                                            full.Watch = watch
                                            Return full.Process(_context)
                                        End Function)
            If watch.Aborted Then
                Try
                    If _context IsNot Nothing AndAlso _context.IsOpen() Then
                        _context.chrome.Navigate().GoToUrl("about:blank")
                    End If
                Catch
                End Try
                Return
            End If
            If result = ClaimResult.Stopped Then
                _watchText.Text = "Stopped before " & stage
            ElseIf result = ClaimResult.Success Then
                PaintWatchedRow(drv, full)
                _watchText.Text = "Done"
            Else
                PaintWatchedRow(drv, full)
                _watchText.Text = "Stopped on " & result.ToString()
            End If
            _count.Text = "Watched " & Convert.ToString(drv("Store")) & " " & scheme
        Catch ex As ClaimWatchHalted
        Catch ex As Exception
            If Not IsDisposed Then MessageBox.Show(Me, ex.Message, "WATCH CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Finally
            If _watch IsNot Nothing Then RemoveHandler _watch.Waiting, AddressOf OnWatchWaiting
            Dim aborted = _watch IsNot Nothing AndAlso _watch.Aborted
            _watch = Nothing
            If aborted Then
                _watchBar.Visible = False
                _count.Text = _countBeforeWatch
            End If
            _btnStep.Enabled = False
            _btnRun.Enabled = False
            _btnStop.Enabled = False
            _btnWatch.Enabled = True
            _btnContext.Enabled = True
            UseWaitCursor = False
            Threading.Interlocked.Exchange(_watching, 0)
        End Try
    End Sub

    Private Sub OnWatchWaiting(label As String)
        If IsDisposed Then
            _watch?.Abort()
            Return
        End If
        Try
            BeginInvoke(New Action(Sub()
                                       If IsDisposed Then
                                           _watch?.Abort()
                                           Return
                                       End If
                                       _watchBar.Visible = True
                                       _watchText.Text = label
                                       _btnStep.Enabled = True
                                       _btnRun.Enabled = True
                                       _btnStop.Enabled = True
                                   End Sub))
        Catch
            _watch?.Abort()
        End Try
    End Sub

    Private Sub PaintWatchedRow(drv As DataRowView, claim As ManagedCareClaim)
        If drv Is Nothing OrElse claim Is Nothing Then Return
        Dim row = drv.Row
        row("Remarks") = If(claim.Remarks, "")
        row("Member") = If(claim.MemberID, "")
        row("TPAID") = If(claim.TPAID, "")
        row("Amount") = If(claim.Amount.HasValue, CObj(claim.Amount.Value), DBNull.Value)
        row("DateClaim") = If(claim.DateClaim.HasValue, CObj(claim.DateClaim.Value), DBNull.Value)
        row("Status") = StatusOf(claim.DoneBy, claim.TPAID, claim.Remarks)
        row("Queue") = QueueMark(claim.StoreID, claim.Scheme, Not claim.Amount.HasValue, Not claim.DoneBy.HasValue)
        _remarks.Text = Convert.ToString(row("Remarks"))
    End Sub

    Private Sub OpenClaimContext(login As ManagedCareLogin, scheme As String, spot As Rectangle)
        EnsureContextWindow(login, spot)
        If _contextStore <> login.StoreID OrElse ContextIsFhn() Then
            If Not login.LoginChrome(_context, True) Then Throw New InvalidOperationException("Login failed.")
            _contextStore = login.StoreID
        End If
        _context.SwitchMHCScheme(scheme)
        _contextScheme = scheme
        _context.Resize(spot.Width, spot.Height)
        _context.Reposition(spot.Left, spot.Top)
    End Sub

    Private Sub OpenFhnContext(login As ManagedCareLogin, scheme As String, spot As Rectangle)
        OTPService.StartForClaims(scheme)
        EnsureContextWindow(login, spot)
        Dim same = _contextStore = login.StoreID AndAlso String.Equals(_contextScheme, scheme, StringComparison.OrdinalIgnoreCase)
        If Not same Then
            If Not login.LoginChrome(_context, True) Then Throw New InvalidOperationException("Login failed.")
            _contextStore = login.StoreID
            _contextScheme = scheme
        End If
        _context.Resize(spot.Width, spot.Height)
        _context.Reposition(spot.Left, spot.Top)
    End Sub

    Private Sub EnsureContextWindow(login As ManagedCareLogin, spot As Rectangle)
        If _context Is Nothing OrElse Not _context.IsOpen() Then
            If _context IsNot Nothing Then
                Try
                    _context.Quit()
                Catch
                End Try
            End If
            _context = New AspenChrome("", spot.Width, spot.Height, spot.Left, spot.Top, login.StoreID)
            _contextStore = -1
            _contextScheme = ""
        End If
        _context.Resize(spot.Width, spot.Height)
        _context.Reposition(spot.Left, spot.Top)
    End Sub

    Private Function ContextIsFhn() As Boolean
        Return _contextScheme IsNot Nothing AndAlso _contextScheme.StartsWith("03", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Sub ResetClaims(sender As Object, e As EventArgs)
        Dim picked = _grid.SelectedRows.Cast(Of DataGridViewRow)().
            Select(Function(r) TryCast(r.DataBoundItem, DataRowView)).
            Where(Function(v) v IsNot Nothing).
            Select(Function(v) v.Row).
            ToList()
        If picked.Count = 0 Then
            MessageBox.Show(Me, "Select one or more failed claims.", "RESET CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If picked.Any(Function(r) Not String.Equals(Convert.ToString(r("Status")), "Failed", StringComparison.OrdinalIgnoreCase)) Then
            MessageBox.Show(Me, "RESET CLAIM only works on Failed claims. Nothing was changed.", "RESET CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        If MessageBox.Show(Me, "Reset " & picked.Count.ToString() & " failed claim(s) so they can be claimed again?", "RESET CLAIM", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return

        Dim missed As New List(Of String)
        Dim resetCount = 0
        For Each row As DataRow In picked
            Dim id = CInt(row("ClaimId"))
            Try
                Dim claim As ManagedCareClaim
                Using db As New ProdDB
                    claim = db.ManagedCareClaims.AsNoTracking().FirstOrDefault(Function(c) c.ID = id)
                End Using
                If claim Is Nothing OrElse Not claim.ResetForRetry() Then
                    missed.Add(id.ToString())
                    Continue For
                End If
                row("Amount") = DBNull.Value
                row("TPAID") = ""
                row("Remarks") = ""
                row("DateClaim") = DBNull.Value
                row("Status") = "Waiting"
                row("Queue") = QueueMark(CInt(row("StoreId")), Convert.ToString(row("Scheme")), True, True)
                resetCount += 1
            Catch ex As Exception
                missed.Add(id.ToString())
            End Try
        Next
        ApplyFilter()
        If resetCount > 0 Then _count.Text &= " · reset " & resetCount.ToString()
        If missed.Count > 0 Then
            MessageBox.Show(Me, "Could not reset claim " & String.Join(", ", missed) & ".", "RESET CLAIM", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    Private Sub FilterChanged(sender As Object, e As EventArgs)
        ApplyFilter()
    End Sub

    Private Sub ApplyFilter()
        If _table.Columns.Count = 0 Then Return
        Dim parts As New List(Of String)
        AddEquals(parts, "Scheme", _scheme)
        AddEquals(parts, "Store", _store)
        AddEquals(parts, "Status", _status)
        AddTrouble(parts)
        If _queue.SelectedIndex = 1 Then
            parts.Add("Queue <> ''")
        ElseIf _queue.SelectedIndex = 2 Then
            parts.Add("Queue = ''")
        End If
        Dim find = _search.Text.Trim()
        If find <> "" Then
            Dim safe = find.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("*", "[*]")
            parts.Add("(Patient LIKE '%" & safe & "%' OR NRIC LIKE '%" & safe & "%' OR Member LIKE '%" & safe & "%' OR TPAID LIKE '%" & safe & "%' OR Remarks LIKE '%" & safe & "%')")
        End If
        _table.DefaultView.RowFilter = String.Join(" AND ", parts)
        Dim done = 0, missing = 0, failed = 0, waiting = 0
        For Each rv As DataRowView In _table.DefaultView
            Select Case CStr(rv("Status"))
                Case "Done" : done += 1
                Case "No VisitID" : missing += 1
                Case "Failed" : failed += 1
                Case Else : waiting += 1
            End Select
        Next
        _countText = _table.DefaultView.Count.ToString() & " shown · " & done & " done · " & missing & " no VisitID · " & failed & " failed · " & waiting & " waiting"
        ShowCount()
        GridSelectionChanged(Nothing, EventArgs.Empty)
    End Sub

    Private Sub AddTrouble(parts As List(Of String))
        If _trouble.SelectedIndex <= 0 Then Return
        Dim code = CStr(_trouble.SelectedItem)
        Dim safe = code.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("*", "[*]")
        parts.Add("TroubleKey LIKE '%|" & safe & "|%'")
    End Sub

    Private Function LoadTroubles(fromDate As Date, toDate As Date) As Dictionary(Of Integer, List(Of TroubleLine))
        Dim map As New Dictionary(Of Integer, List(Of TroubleLine))
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        Using cn As New SqlConnection(connPROD)
            cn.Open()
            Using cm As New SqlCommand("
                SELECT t.ClaimId, t.TroubleCode, t.Status, t.Note
                FROM mnc.ClaimTrouble t
                INNER JOIN med.ManagedCareClaim c ON c.ID = t.ClaimId
                WHERE c.Inactive = 0
                  AND c.StoreID <> 99
                  AND c.VisitDate >= @from
                  AND c.VisitDate < @to
                  AND c.Scheme LIKE @prefix
                ORDER BY t.ClaimId, t.CreatedAt, t.Id", cn)
                cm.Parameters.Add("@from", SqlDbType.DateTime).Value = fromDate
                cm.Parameters.Add("@to", SqlDbType.DateTime).Value = toDate
                cm.Parameters.Add("@prefix", SqlDbType.NVarChar, 12).Value = _prefix & "%"
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        Dim code = If(rd.IsDBNull(1), "", rd.GetString(1).Trim())
                        If code = "" Then Continue While
                        Dim claimId = rd.GetInt32(0)
                        Dim status = If(rd.IsDBNull(2), "", rd.GetString(2).Trim())
                        Dim note = If(rd.IsDBNull(3), "", rd.GetString(3).Trim())
                        Dim list As List(Of TroubleLine) = Nothing
                        If Not map.TryGetValue(claimId, list) Then
                            list = New List(Of TroubleLine)
                            map(claimId) = list
                        End If
                        list.Add(New TroubleLine With {.Code = code, .Status = status, .Note = note})
                        seen.Add(code)
                    End While
                End Using
            End Using
        End Using
        _troubleChoices = seen.ToList()
        _troubleChoices.Sort(StringComparer.OrdinalIgnoreCase)
        Return map
    End Function

    Private Class TroubleLine
        Public Code As String
        Public Status As String
        Public Note As String
    End Class

    Private Shared Sub AddEquals(parts As List(Of String), column As String, box As ComboBox)
        If box.SelectedIndex <= 0 Then Return
        parts.Add(column & " = '" & CStr(box.SelectedItem).Replace("'", "''") & "'")
    End Sub

    Private Sub ShowCount()
        Dim n = If(_grid.SelectedRows Is Nothing, 0, _grid.SelectedRows.Count)
        _count.Text = _countText & If(n > 1, " · " & n.ToString() & " selected", "")
    End Sub

    Private Sub GridSelectionChanged(sender As Object, e As EventArgs)
        ShowCount()
        _grid.Invalidate()
        If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.IsNewRow Then
            _remarks.Text = ""
            Return
        End If
        Dim value = _grid.CurrentRow.Cells("Remarks").Value
        _remarks.Text = If(value Is Nothing OrElse IsDBNull(value), "", CStr(value))
    End Sub

    Private Sub GridCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 Then Return
        Dim isCurrent = _grid.CurrentCell IsNot Nothing AndAlso _grid.CurrentCell.RowIndex = e.RowIndex
        Dim isSelected = _grid.Rows(e.RowIndex).Selected
        If _grid.Columns(e.ColumnIndex).Name = "Status" Then
            e.CellStyle.Font = _uiFontBold
            Dim status = If(e.Value, "").ToString()
            Select Case status
                Case "Done"
                    e.CellStyle.BackColor = Color.FromArgb(27, 94, 32)
                    e.CellStyle.ForeColor = Color.White
                Case "No VisitID"
                    e.CellStyle.BackColor = Color.FromArgb(255, 193, 7)
                    e.CellStyle.ForeColor = Color.Black
                Case "Failed"
                    e.CellStyle.BackColor = Color.FromArgb(198, 40, 40)
                    e.CellStyle.ForeColor = Color.White
                Case Else
                    If Not isCurrent AndAlso Not isSelected Then Return
                    e.CellStyle.BackColor = If(isCurrent, Color.FromArgb(21, 101, 192), Color.FromArgb(187, 222, 251))
                    e.CellStyle.ForeColor = If(isCurrent, Color.White, Color.Black)
            End Select
            e.CellStyle.SelectionBackColor = e.CellStyle.BackColor
            e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor
            Return
        End If
        If isCurrent Then
            e.CellStyle.BackColor = Color.FromArgb(21, 101, 192)
            e.CellStyle.ForeColor = Color.White
        ElseIf isSelected Then
            e.CellStyle.BackColor = Color.FromArgb(187, 222, 251)
            e.CellStyle.ForeColor = Color.Black
        Else
            Return
        End If
        e.CellStyle.SelectionBackColor = e.CellStyle.BackColor
        e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor
    End Sub

    Private Sub GridCellDoubleClick(sender As Object, e As DataGridViewCellEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim colName = _grid.Columns(e.ColumnIndex).Name
        Dim text As String
        Select Case colName
            Case "Remarks"
                text = Convert.ToString(BoundValue(e.RowIndex, "Remarks"))
            Case "NRIC", "Member", "Patient", "TPAID", "Amount"
                text = Convert.ToString(_grid.Rows(e.RowIndex).Cells(e.ColumnIndex).FormattedValue)
            Case "Store"
                text = Convert.ToString(BoundValue(e.RowIndex, "ClaimId"))
            Case Else
                Return
        End Select
        CopyText(text)
    End Sub

    Private Sub CopyText(text As String)
        text = If(text, "").Trim()
        If text = "" Then Return
        Dim payload = text
        BeginInvoke(New MethodInvoker(Sub()
                                          For attempt = 1 To 5
                                              Try
                                                  Clipboard.SetDataObject(payload, True)
                                                  Exit For
                                              Catch
                                                  Threading.Thread.Sleep(30)
                                              End Try
                                          Next
                                      End Sub))
        ShowCount()
        Dim preview = payload.Replace(vbCr, " ").Replace(vbLf, " ")
        If preview.Length > 80 Then preview = preview.Substring(0, 80)
        _count.Text &= " · copied " & preview
    End Sub

    Private Function BoundValue(rowIndex As Integer, column As String) As Object
        If rowIndex < 0 OrElse rowIndex >= _grid.Rows.Count Then Return Nothing
        Dim drv = TryCast(_grid.Rows(rowIndex).DataBoundItem, DataRowView)
        If drv Is Nothing Then Return Nothing
        Dim value = drv(column)
        If value Is Nothing OrElse IsDBNull(value) Then Return Nothing
        Return value
    End Function

    Private Sub GridToolTip(sender As Object, e As DataGridViewCellToolTipTextNeededEventArgs)
        If e.RowIndex < 0 Then Return
        If _grid.Columns(e.ColumnIndex).Name = "Trouble" Then
            Dim detail = Convert.ToString(BoundValue(e.RowIndex, "TroubleDetail"))
            If detail <> "" Then
                e.ToolTipText = detail
                Return
            End If
        End If
        If _grid.Columns(e.ColumnIndex).Name = "Status" Then
            Dim status = Convert.ToString(_grid.Rows(e.RowIndex).Cells(e.ColumnIndex).FormattedValue)
            Dim claimed = BoundValue(e.RowIndex, "DateClaim")
            If status = "Done" AndAlso claimed IsNot Nothing AndAlso Not IsDBNull(claimed) Then
                e.ToolTipText = CDate(claimed).ToString("dd MMM HH:mm:ss")
                Return
            End If
        End If
        Dim text = Convert.ToString(_grid.Rows(e.RowIndex).Cells(e.ColumnIndex).FormattedValue)
        If text <> "" Then e.ToolTipText = text
    End Sub
End Class
