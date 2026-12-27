Imports System.Data
Imports System.Data.SqlClient
Imports System.Drawing
Imports System.Windows.Forms

Public Class DiagMapForm
    Inherits Form

    Private ReadOnly _uiFont As Font
    Private ReadOnly _uiFontBold As Font
    Private ReadOnly _rankFont As Font
    Private ReadOnly _rxFont As Font
    Private ReadOnly _grid As New DataGridView()
    Private ReadOnly _find As New TextBox()
    Private ReadOnly _unmapped As New CheckBox()
    Private ReadOnly _status As New Label()
    Private ReadOnly _note As New Label()
    Private ReadOnly _mhc As New Button()
    Private ReadOnly _fhn As New Button()
    Private ReadOnly _rhi As New Button()
    Private ReadOnly _pws As New Button()
    Private ReadOnly _catalogueFind As New TextBox()
    Private ReadOnly _hits As New DataGridView()
    Private ReadOnly _map As New Button()
    Private ReadOnly _clear As New Button()
    Private _group As String = "MHC"
    Private _loadId As Integer
    Private _binding As Boolean

    Public Sub New()
        _uiFont = MakeFont(FontStyle.Regular)
        _uiFontBold = MakeFont(FontStyle.Bold)
        _rankFont = MakeFont(FontStyle.Bold)
        _rxFont = MakeFont(FontStyle.Italic)
        Font = _uiFont
        Text = "Diagnosis mapping"
        FormBorderStyle = FormBorderStyle.None
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterScreen
        Padding = New Padding(1)
        BackColor = Color.FromArgb(0, 51, 102)
        KeyPreview = True
        ClientSize = New Size(1355 + SystemInformation.VerticalScrollBarWidth + Padding.Horizontal, 1250)

        Dim caption As New Panel With {.Dock = DockStyle.Top, .Height = 36, .BackColor = Color.FromArgb(0, 51, 102)}
        Dim title As New Label With {
            .Text = "Diagnosis mapping",
            .Dock = DockStyle.Fill,
            .ForeColor = Color.White,
            .TextAlign = ContentAlignment.MiddleLeft,
            .Padding = New Padding(12, 0, 0, 0)
        }
        Dim btnClose As New Button With {
            .Text = "✕",
            .Dock = DockStyle.Right,
            .Width = 46,
            .FlatStyle = FlatStyle.Flat,
            .ForeColor = Color.White,
            .BackColor = Color.FromArgb(0, 51, 102),
            .TabStop = False
        }
        btnClose.FlatAppearance.BorderSize = 0
        btnClose.FlatAppearance.MouseOverBackColor = Color.FromArgb(198, 40, 40)
        caption.Controls.Add(title)
        caption.Controls.Add(btnClose)
        AddClickDragHandler(caption, title)
        AddHandler btnClose.Click, Sub() Close()
        AddHandler KeyDown, Sub(sender, e)
                                If e.KeyCode = Keys.Escape Then Close()
                            End Sub

        Dim switcher As New Panel With {.Dock = DockStyle.Top, .Height = 44, .BackColor = Color.FromArgb(245, 245, 245)}
        _mhc.Text = "MHC"
        _fhn.Text = "FHN"
        _rhi.Text = "RHI"
        _pws.Text = "PWS"
        _mhc.SetBounds(12, 6, 90, 32)
        _fhn.SetBounds(110, 6, 90, 32)
        _rhi.SetBounds(208, 6, 90, 32)
        _pws.SetBounds(306, 6, 90, 32)
        _find.SetBounds(404, 8, 280, 28)
        Dim search As New Button With {.Text = "FIND", .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(33, 33, 33), .ForeColor = Color.White}
        search.FlatAppearance.BorderSize = 0
        search.SetBounds(692, 6, 80, 32)
        _unmapped.Text = "Unmapped only"
        _unmapped.AutoSize = True
        _unmapped.SetBounds(784, 12, 150, 24)
        _status.TextAlign = ContentAlignment.MiddleLeft
        _status.AutoEllipsis = True
        switcher.Controls.AddRange({_mhc, _fhn, _rhi, _pws, _find, search, _unmapped, _status})

        Dim foot As New Panel With {.Dock = DockStyle.Bottom, .Height = 320, .BackColor = Color.FromArgb(250, 250, 250)}
        _catalogueFind.SetBounds(12, 8, 460, 28)
        Dim catSearch As New Button With {.Text = "FORMULARY", .FlatStyle = FlatStyle.Flat, .BackColor = Color.FromArgb(33, 33, 33), .ForeColor = Color.White}
        catSearch.FlatAppearance.BorderSize = 0
        catSearch.SetBounds(480, 6, 130, 32)
        _note.SetBounds(620, 8, ClientSize.Width - 620 - 16 - 120 - 8 - 110 - 8, 28)
        _note.TextAlign = ContentAlignment.MiddleLeft
        _note.AutoEllipsis = True
        _map.Text = "MAP (M)"
        _map.FlatStyle = FlatStyle.Flat
        _map.BackColor = Color.FromArgb(27, 94, 32)
        _map.ForeColor = Color.White
        _map.FlatAppearance.BorderSize = 0
        _map.SetBounds(ClientSize.Width - 16 - 110 - 8 - 120, 6, 120, 32)
        _clear.Text = "CLEAR"
        _clear.FlatStyle = FlatStyle.Flat
        _clear.BackColor = Color.Maroon
        _clear.ForeColor = Color.White
        _clear.FlatAppearance.BorderSize = 0
        _clear.SetBounds(ClientSize.Width - 16 - 110, 6, 110, 32)
        PrepareGrid(_hits)
        AddHitCol("DrugCode", "Code", 160, DataGridViewContentAlignment.MiddleLeft)
        AddHitCol("DrugName", "Name", 900, DataGridViewContentAlignment.MiddleLeft)
        AddHitCol("ID", "ID", 0, DataGridViewContentAlignment.MiddleLeft)
        _hits.Columns("ID").Visible = False
        _hits.SetBounds(8, 48, ClientSize.Width - 16, 264)
        foot.Controls.AddRange({_catalogueFind, catSearch, _note, _map, _clear, _hits})

        _grid.Dock = DockStyle.Fill
        _grid.ReadOnly = True
        _grid.AllowUserToAddRows = False
        _grid.AllowUserToDeleteRows = False
        _grid.AllowUserToResizeRows = False
        _grid.RowHeadersVisible = False
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
        _grid.MultiSelect = False
        _grid.AutoGenerateColumns = False
        _grid.BackgroundColor = Color.White
        _grid.BorderStyle = BorderStyle.None
        _grid.RowTemplate.Height = 24
        _grid.ColumnHeadersHeight = 28
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        _grid.EnableHeadersVisualStyles = False
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(227, 242, 253)
        _grid.DefaultCellStyle.SelectionForeColor = Color.Black
        AddCol("Rank", "#", 36, DataGridViewContentAlignment.MiddleRight)
        AddCol("RxCount", "Rx", 44, DataGridViewContentAlignment.MiddleRight)
        AddCol("Code", "Code", 120, DataGridViewContentAlignment.MiddleLeft)
        AddCol("Term", "Diagnosis", 520, DataGridViewContentAlignment.MiddleLeft)
        AddCol("DrugCode", "Formulary code", 150, DataGridViewContentAlignment.MiddleLeft)
        AddCol("DrugName", "Formulary name", 480, DataGridViewContentAlignment.MiddleLeft)
        AddCol("ID", "ID", 0, DataGridViewContentAlignment.MiddleLeft)
        AddCol("CatId", "Cat", 0, DataGridViewContentAlignment.MiddleLeft)
        _grid.Columns("ID").Visible = False
        _grid.Columns("CatId").Visible = False
        QuietHeaders(_grid)
        QuietHeaders(_hits)

        Controls.Add(_grid)
        Controls.Add(foot)
        Controls.Add(switcher)
        Controls.Add(caption)
        ApplyFont(Me)
        _status.SetBounds(_unmapped.Right + 30, 6, ClientSize.Width - _unmapped.Right - 46, 32)
        title.Font = _uiFontBold
        btnClose.Font = _uiFontBold
        _mhc.Font = _uiFontBold
        _fhn.Font = _uiFontBold
        _rhi.Font = _uiFontBold
        _pws.Font = _uiFontBold
        search.Font = _uiFontBold
        catSearch.Font = _uiFontBold
        _map.Font = _uiFontBold
        _clear.Font = _uiFontBold
        _grid.DefaultCellStyle.Font = _uiFont
        _grid.ColumnHeadersDefaultCellStyle.Font = _uiFontBold
        _hits.DefaultCellStyle.Font = _uiFont
        _hits.ColumnHeadersDefaultCellStyle.Font = _uiFontBold

        AddHandler _mhc.Click, Sub() SetGroup("MHC")
        AddHandler _fhn.Click, Sub() SetGroup("FHN")
        AddHandler _rhi.Click, Sub() SetGroup("RHI")
        AddHandler _pws.Click, Sub() SetGroup("PWS")
        AddHandler search.Click, Sub() RequestLoad()
        AddHandler _find.KeyDown, Sub(sender, e)
                                      If e.KeyCode = Keys.Enter Then
                                          e.SuppressKeyPress = True
                                          RequestLoad()
                                      End If
                                  End Sub
        AddHandler _unmapped.CheckedChanged, Sub() RequestLoad()
        AddHandler _grid.CellClick, AddressOf MainGridCellClick
        AddHandler _grid.CellFormatting, AddressOf GridCellFormatting
        AddHandler _hits.KeyDown, AddressOf HitsKeyDown
        AddHandler catSearch.Click, Sub() SearchCatalogue()
        AddHandler _catalogueFind.KeyDown, Sub(sender, e)
                                               If e.KeyCode = Keys.Enter Then
                                                   e.SuppressKeyPress = True
                                                   SearchCatalogue()
                                               End If
                                           End Sub
        AddHandler _map.Click, AddressOf SaveMap
        AddHandler _clear.Click, AddressOf ClearMap
        AddHandler Shown, Sub() SetGroup("MHC")
    End Sub

    Private Sub SetGroup(group As String)
        _group = group
        PaintToggle(_mhc, group = "MHC", Color.FromArgb(27, 94, 32))
        PaintToggle(_fhn, group = "FHN", Color.FromArgb(21, 101, 192))
        PaintToggle(_rhi, group = "RHI", Color.FromArgb(183, 28, 28))
        PaintToggle(_pws, group = "PWS", Color.FromArgb(230, 81, 0))
        _hits.DataSource = Nothing
        RequestLoad()
    End Sub

    Private Sub RequestLoad()
        Dim id = Threading.Interlocked.Increment(_loadId)
        Dim group = _group
        Dim find = _find.Text.Trim()
        Dim unmapped = _unmapped.Checked
        _status.Text = "Loading " & group & "..."
        Threading.Tasks.Task.Run(
            Sub()
                Dim table As DataTable = Nothing
                Dim err As String = Nothing
                Dim since As Date = Date.Today.AddMonths(-6)
                Try
                    table = LoadItems(group, find, unmapped, since)
                Catch ex As Exception
                    err = ex.Message
                End Try
                If IsDisposed Then Return
                BeginInvoke(
                    Sub()
                        If id <> _loadId OrElse IsDisposed Then Return
                        If err IsNot Nothing Then
                            _status.Text = err
                            Return
                        End If
                        Bind(table, since)
                    End Sub)
            End Sub)
    End Sub

    Private Sub Bind(table As DataTable, since As Date)
        _binding = True
        _grid.DataSource = table
        _binding = False
        Dim prescribed = 0
        For Each row As DataRow In table.Rows
            If Convert.ToInt32(row("RxCount")) > 0 Then prescribed += 1
        Next
        _status.Text = _group & " since " & since.ToString("dd MMM yyyy") &
                       "     " & table.Rows.Count.ToString() & " listed     " & prescribed.ToString() & " prescribed"
        If _grid.Rows.Count > 0 Then _grid.Rows(0).Selected = True
    End Sub

    Private Shared Function LoadItems(group As String, find As String, unmapped As Boolean, since As Date) As DataTable
        If group = "PWS" Then Return LoadPwsItems(find, unmapped, since)
        Dim codeCol = If(group = "RHI", "d.DiagnosisCode", "d.Code")
        Dim prefix = SchemePrefix(group)
        Dim prescribedOnly = If(find = "", 1, 0)
        Dim sql =
            "SELECT TOP (400) r.ID, r.Code, ISNULL(NULLIF(r.Term, N''), r.DisplayText) AS Term," &
            " ISNULL(rx.RxCount, 0) AS RxCount, d.Id AS CatId, " & codeCol & " AS DrugCode, d.Description AS DrugName" &
            " FROM med.REF_Diagnosis r" &
            " LEFT JOIN (" &
            "   SELECT vd.DiagnosisID, COUNT_BIG(*) AS RxCount" &
            "   FROM med.VisitDiagnosis vd" &
            "   INNER JOIN med.ManagedCareClaim c ON c.VisitULID = vd.VisitULID" &
            "   WHERE c.Inactive = 0 AND c.VisitDate >= @from AND c.Scheme LIKE @prefix" &
            "     AND ISNULL(vd.Void, 0) = 0" &
            "   GROUP BY vd.DiagnosisID" &
            " ) rx ON rx.DiagnosisID = r.ID" &
            " LEFT JOIN " & MapTable(group) & " m ON m.DiagCode = r.Code" &
            " LEFT JOIN " & CatTable(group) & " d ON d.Id = m." & CatKey(group) &
            " WHERE (@find = N'' OR r.Code LIKE @find OR r.Term LIKE @find OR r.DisplayText LIKE @find)" &
            "   AND (@unmapped = 0 OR m.DiagCode IS NULL)" &
            "   AND (@prescribed = 0 OR ISNULL(rx.RxCount, 0) > 0)" &
            " ORDER BY ISNULL(rx.RxCount, 0) DESC, r.Term"
        Dim table As New DataTable()
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.CommandTimeout = 90
                cm.Parameters.Add("@from", SqlDbType.Date).Value = since
                cm.Parameters.Add("@prefix", SqlDbType.NVarChar, 10).Value = prefix
                cm.Parameters.Add("@find", SqlDbType.NVarChar, 200).Value = If(find = "", "", "%" & find & "%")
                cm.Parameters.Add("@unmapped", SqlDbType.Int).Value = If(unmapped, 1, 0)
                cm.Parameters.Add("@prescribed", SqlDbType.Int).Value = prescribedOnly
                Using da As New SqlDataAdapter(cm)
                    da.Fill(table)
                End Using
            End Using
        End Using
        table.Columns.Add("Rank", GetType(Integer))
        Dim rank = 1
        For Each row As DataRow In table.Rows
            row("Rank") = rank
            rank += 1
        Next
        Return table
    End Function

    Private Shared Function LoadPwsItems(find As String, unmapped As Boolean, since As Date) As DataTable
        Dim prescribedOnly = If(find = "", 1, 0)
        Dim sql =
            "SELECT TOP (400) r.ID, r.Code, ISNULL(NULLIF(r.Term, N''), r.DisplayText) AS Term," &
            " ISNULL(rx.RxCount, 0) AS RxCount, d.DiagnosisNo AS CatId," &
            " ISNULL(NULLIF(d.IcdCode, N''), CONVERT(nvarchar(20), d.DiagnosisNo)) AS DrugCode," &
            " d.DiagnosisName AS DrugName" &
            " FROM med.REF_Diagnosis r" &
            " LEFT JOIN (" &
            "   SELECT vd.DiagnosisID, COUNT_BIG(*) AS RxCount" &
            "   FROM med.VisitDiagnosis vd" &
            "   INNER JOIN med.ManagedCareClaim c ON c.VisitULID = vd.VisitULID" &
            "   WHERE c.Inactive = 0 AND c.VisitDate >= @from AND c.Scheme LIKE @prefix" &
            "     AND ISNULL(vd.Void, 0) = 0" &
            "   GROUP BY vd.DiagnosisID" &
            " ) rx ON rx.DiagnosisID = r.ID" &
            " LEFT JOIN mnc.DiagnosisPWSMap m ON m.DiagCode = r.Code" &
            " LEFT JOIN mnc.DiagnosisPWS d ON d.DiagnosisNo = m.DiagnosisNo" &
            " WHERE (@find = N'' OR r.Code LIKE @find OR r.Term LIKE @find OR r.DisplayText LIKE @find)" &
            "   AND (@unmapped = 0 OR m.DiagCode IS NULL)" &
            "   AND (@prescribed = 0 OR ISNULL(rx.RxCount, 0) > 0)" &
            " ORDER BY ISNULL(rx.RxCount, 0) DESC, r.Term"
        Dim table As New DataTable()
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.CommandTimeout = 90
                cm.Parameters.Add("@from", SqlDbType.Date).Value = since
                cm.Parameters.Add("@prefix", SqlDbType.NVarChar, 10).Value = "04%"
                cm.Parameters.Add("@find", SqlDbType.NVarChar, 200).Value = If(find = "", "", "%" & find & "%")
                cm.Parameters.Add("@unmapped", SqlDbType.Int).Value = If(unmapped, 1, 0)
                cm.Parameters.Add("@prescribed", SqlDbType.Int).Value = prescribedOnly
                Using da As New SqlDataAdapter(cm)
                    da.Fill(table)
                End Using
            End Using
        End Using
        table.Columns.Add("Rank", GetType(Integer))
        Dim rank = 1
        For Each row As DataRow In table.Rows
            row("Rank") = rank
            rank += 1
        Next
        Return table
    End Function

    Private Sub SearchCatalogue()
        Dim text = _catalogueFind.Text.Trim()
        If text.Length < 2 Then
            _note.Text = "Type at least 2 characters of the formulary name or code."
            Return
        End If
        Dim group = _group
        _note.Text = "Searching..."
        Threading.Tasks.Task.Run(
            Sub()
                Dim found As DataTable = Nothing
                Dim err As String = Nothing
                Try
                    found = LoadCatalogue(group, text)
                Catch ex As Exception
                    err = ex.Message
                End Try
                If IsDisposed Then Return
                BeginInvoke(
                    Sub()
                        If IsDisposed OrElse group <> _group Then Return
                        If err IsNot Nothing Then
                            _note.Text = err
                            Return
                        End If
                        _hits.DataSource = found
                        _note.Text = found.Rows.Count.ToString() & " formulary rows"
                        If _hits.Rows.Count > 0 Then
                            _hits.Rows(0).Selected = True
                            _hits.CurrentCell = _hits.Rows(0).Cells("DrugCode")
                            _hits.Focus()
                        Else
                            _catalogueFind.Focus()
                        End If
                    End Sub)
            End Sub)
    End Sub

    Private Shared Function LoadCatalogue(group As String, text As String) As DataTable
        Dim sql As String
        If group = "PWS" Then
            sql = "SELECT TOP (80) DiagnosisNo AS ID," &
                  " ISNULL(NULLIF(IcdCode, N''), CONVERT(nvarchar(20), DiagnosisNo)) AS DrugCode," &
                  " DiagnosisName AS DrugName" &
                  " FROM mnc.DiagnosisPWS" &
                  " WHERE DiagnosisName LIKE @find OR IcdCode LIKE @find OR Description LIKE @find" &
                  " ORDER BY DiagnosisName"
        ElseIf group = "RHI" Then
            sql = "SELECT TOP (80) Id AS ID, DiagnosisCode AS DrugCode, Description AS DrugName" &
                  " FROM mnc.DiagnosisRHI" &
                  " WHERE (Description LIKE @find OR DiagnosisCode LIKE @find)" &
                  " ORDER BY Description"
        Else
            sql = "SELECT TOP (80) ID, Code AS DrugCode, Description AS DrugName" &
                  " FROM " & CatTable(group) &
                  " WHERE (Description LIKE @find OR Code LIKE @find)" &
                  " ORDER BY Description"
        End If
        Dim found As New DataTable()
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@find", SqlDbType.NVarChar, 200).Value = "%" & text & "%"
                Using da As New SqlDataAdapter(cm)
                    da.Fill(found)
                End Using
            End Using
        End Using
        Return found
    End Function

    Private Sub SaveMap(sender As Object, e As EventArgs)
        Dim diagCode = SelectedCode()
        If diagCode = "" Then
            _note.Text = "Select a diagnosis first."
            Return
        End If
        If (_group = "MHC" OrElse _group = "FHN") AndAlso diagCode.Length > 10 Then
            _note.Text = "This code is longer than 10 characters, which is the map key."
            Return
        End If
        If _hits.CurrentRow Is Nothing Then
            _note.Text = "Search the formulary and select a row."
            Return
        End If
        Dim catId = Convert.ToInt64(_hits.CurrentRow.Cells("ID").Value)
        Dim catCode = Convert.ToString(_hits.CurrentRow.Cells("DrugCode").Value)
        Dim catName = Convert.ToString(_hits.CurrentRow.Cells("DrugName").Value)
        Dim group = _group
        Try
            Using cn As New SqlConnection(connPROD)
                cn.Open()
                If group = "PWS" Then
                    Using cm As New SqlCommand("
                        UPDATE mnc.DiagnosisPWSMap SET DiagnosisNo = @cat WHERE DiagCode = @code
                        IF @@ROWCOUNT = 0
                            INSERT INTO mnc.DiagnosisPWSMap (DiagCode, DiagnosisNo)
                            VALUES (@code, @cat)", cn)
                        cm.Parameters.Add("@code", SqlDbType.NVarChar, 20).Value = diagCode
                        cm.Parameters.Add("@cat", SqlDbType.Int).Value = catId
                        cm.ExecuteNonQuery()
                    End Using
                ElseIf group = "RHI" Then
                    Using cm As New SqlCommand("
                        UPDATE mnc.DiagnosisRHIMap SET RHIID = @cat WHERE DiagCode = @code
                        IF @@ROWCOUNT = 0
                            INSERT INTO mnc.DiagnosisRHIMap (DiagCode, RHIID)
                            VALUES (@code, @cat)", cn)
                        cm.Parameters.Add("@code", SqlDbType.NVarChar, 20).Value = diagCode
                        cm.Parameters.Add("@cat", SqlDbType.BigInt).Value = catId
                        cm.ExecuteNonQuery()
                    End Using
                ElseIf group = "FHN" Then
                    Using cm As New SqlCommand("
                        UPDATE mnc.DiagnosisFHNMap SET FHNID = @cat, FHNICD10 = @icd WHERE DiagCode = @code
                        IF @@ROWCOUNT = 0
                            INSERT INTO mnc.DiagnosisFHNMap (DiagCode, FHNID, FHNICD10)
                            VALUES (@code, @cat, @icd)", cn)
                        cm.Parameters.Add("@code", SqlDbType.NVarChar, 10).Value = diagCode
                        cm.Parameters.Add("@cat", SqlDbType.Int).Value = catId
                        cm.Parameters.Add("@icd", SqlDbType.NVarChar, 10).Value = Clip(catCode, 10)
                        cm.ExecuteNonQuery()
                    End Using
                Else
                    Using cm As New SqlCommand("
                        UPDATE mnc.DiagnosisMHCMap SET MHCID = @cat WHERE DiagCode = @code
                        IF @@ROWCOUNT = 0
                            INSERT INTO mnc.DiagnosisMHCMap (DiagCode, MHCID)
                            VALUES (@code, @cat)", cn)
                        cm.Parameters.Add("@code", SqlDbType.NVarChar, 10).Value = diagCode
                        cm.Parameters.Add("@cat", SqlDbType.Int).Value = catId
                        cm.ExecuteNonQuery()
                    End Using
                End If
            End Using
            RefreshMemoryMaps(group)
            _note.Text = "Mapped to " & catCode & "  " & catName
            Dim index = _grid.CurrentRow.Index
            _grid.CurrentRow.Cells("DrugCode").Value = catCode
            _grid.CurrentRow.Cells("DrugName").Value = catName
            _grid.CurrentRow.Cells("CatId").Value = catId
            _grid.InvalidateRow(index)
            If index + 1 < _grid.Rows.Count AndAlso Not _grid.Rows(index + 1).IsNewRow Then
                Dim nextRow = _grid.Rows(index + 1)
                nextRow.Selected = True
                _grid.CurrentCell = nextRow.Cells("Term")
            End If
            FocusFormularySearch()
        Catch ex As Exception
            _note.Text = ex.Message
        End Try
    End Sub

    Private Sub ClearMap(sender As Object, e As EventArgs)
        Dim diagCode = SelectedCode()
        If diagCode = "" Then
            _note.Text = "Select a diagnosis first."
            Return
        End If
        Dim group = _group
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("DELETE FROM " & MapTable(group) & " WHERE DiagCode = @code", cn)
                    cm.Parameters.Add("@code", SqlDbType.NVarChar, 20).Value = diagCode
                    cn.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
            RefreshMemoryMaps(group)
            _note.Text = "Map cleared."
            RequestLoad()
        Catch ex As Exception
            _note.Text = ex.Message
        End Try
    End Sub

    Private Shared Function MapTable(group As String) As String
        If group = "PWS" Then Return "mnc.DiagnosisPWSMap"
        If group = "RHI" Then Return "mnc.DiagnosisRHIMap"
        If group = "FHN" Then Return "mnc.DiagnosisFHNMap"
        Return "mnc.DiagnosisMHCMap"
    End Function

    Private Shared Function CatTable(group As String) As String
        If group = "RHI" Then Return "mnc.DiagnosisRHI"
        If group = "FHN" Then Return "mnc.DiagnosisFHN"
        Return "mnc.DiagnosisMHC"
    End Function

    Private Shared Function CatKey(group As String) As String
        If group = "RHI" Then Return "RHIID"
        If group = "FHN" Then Return "FHNID"
        Return "MHCID"
    End Function

    Private Shared Function SchemePrefix(group As String) As String
        If group = "PWS" Then Return "04%"
        If group = "RHI" Then Return "08%"
        If group = "FHN" Then Return "03%"
        Return "01%"
    End Function

    Private Shared Sub RefreshMemoryMaps(group As String)
        If group = "RHI" OrElse group = "PWS" Then Return
        If group = "FHN" Then
            fhnDiagMap = GetAllWithInclude(Of DiagnosisFHNMap)("DiagnosisFHN")
        Else
            mhcDiagMap = GetAllWithInclude(Of DiagnosisMHCMap)("DiagnosisMHC")
        End If
    End Sub

    Private Function SelectedCode() As String
        If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.IsNewRow Then Return ""
        Dim value = _grid.CurrentRow.Cells("Code").Value
        If value Is Nothing OrElse IsDBNull(value) Then Return ""
        Return Convert.ToString(value).Trim()
    End Function

    Private Shared Function Clip(value As String, max As Integer) As String
        If String.IsNullOrEmpty(value) OrElse value.Length <= max Then Return If(value, "")
        Return value.Substring(0, max)
    End Function

    Private Sub MainGridCellClick(sender As Object, e As DataGridViewCellEventArgs)
        If e.RowIndex < 0 Then Return
        FocusFormularySearch()
    End Sub

    Private Sub HitsKeyDown(sender As Object, e As KeyEventArgs)
        If e.KeyCode <> Keys.M OrElse e.Control OrElse e.Alt Then Return
        e.Handled = True
        e.SuppressKeyPress = True
        SaveMap(Nothing, EventArgs.Empty)
    End Sub

    Private Sub FocusFormularySearch()
        BeginInvoke(New Action(Sub()
                                  If IsDisposed Then Return
                                  _catalogueFind.Focus()
                                  _catalogueFind.SelectAll()
                              End Sub))
    End Sub

    Private Sub GridCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim column = _grid.Columns(e.ColumnIndex).Name
        If column = "Rank" Then e.CellStyle.Font = _rankFont
        If column = "RxCount" Then e.CellStyle.Font = _rxFont
        If _grid.Rows(e.RowIndex).Selected Then Return
        If column = "Code" OrElse column = "Term" Then
            e.CellStyle.BackColor = Color.FromArgb(220, 237, 200)
            Return
        End If
        Dim text = If(e.Value Is Nothing OrElse IsDBNull(e.Value), "", Convert.ToString(e.Value).Trim())
        If text = "" Then Return
        If column = "DrugCode" OrElse column = "DrugName" Then
            e.CellStyle.BackColor = Color.FromArgb(255, 249, 196)
        End If
    End Sub

    Private Sub PrepareGrid(grid As DataGridView)
        grid.ReadOnly = True
        grid.AllowUserToAddRows = False
        grid.AllowUserToDeleteRows = False
        grid.AllowUserToResizeRows = False
        grid.RowHeadersVisible = False
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
        grid.MultiSelect = False
        grid.AutoGenerateColumns = False
        grid.BackgroundColor = Color.White
        grid.BorderStyle = BorderStyle.FixedSingle
        grid.RowTemplate.Height = 24
        grid.ColumnHeadersHeight = 28
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        grid.EnableHeadersVisualStyles = False
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(227, 242, 253)
        grid.DefaultCellStyle.SelectionForeColor = Color.Black
        QuietHeaders(grid)
    End Sub

    Private Shared Sub QuietHeaders(grid As DataGridView)
        Dim header As Color = Color.FromArgb(33, 33, 33)
        grid.EnableHeadersVisualStyles = False
        grid.ColumnHeadersDefaultCellStyle.BackColor = header
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = header
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White
        For Each col As DataGridViewColumn In grid.Columns
            col.HeaderCell.Style.BackColor = header
            col.HeaderCell.Style.ForeColor = Color.White
            col.HeaderCell.Style.SelectionBackColor = header
            col.HeaderCell.Style.SelectionForeColor = Color.White
        Next
    End Sub

    Private Sub AddHitCol(name As String, header As String, width As Integer, align As DataGridViewContentAlignment)
        Dim col As New DataGridViewTextBoxColumn With {
            .Name = name,
            .HeaderText = header,
            .DataPropertyName = name,
            .Width = width,
            .SortMode = DataGridViewColumnSortMode.Automatic
        }
        col.DefaultCellStyle.Alignment = align
        col.HeaderCell.Style.Alignment = align
        _hits.Columns.Add(col)
    End Sub

    Private Sub AddCol(name As String, header As String, width As Integer, align As DataGridViewContentAlignment)
        Dim col As New DataGridViewTextBoxColumn With {
            .Name = name,
            .HeaderText = header,
            .DataPropertyName = name,
            .Width = width,
            .SortMode = DataGridViewColumnSortMode.Automatic
        }
        col.DefaultCellStyle.Alignment = align
        col.HeaderCell.Style.Alignment = align
        _grid.Columns.Add(col)
    End Sub

    Private Sub PaintToggle(btn As Button, selected As Boolean, onColor As Color)
        btn.BackColor = If(selected, onColor, Color.FromArgb(224, 224, 224))
        btn.ForeColor = If(selected, Color.White, Color.FromArgb(40, 40, 40))
        btn.FlatStyle = FlatStyle.Flat
        btn.FlatAppearance.BorderSize = 0
    End Sub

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
    End Sub
End Class
