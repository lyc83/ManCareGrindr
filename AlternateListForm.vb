Imports System.Data.SqlClient

Public Class AlternateListForm
    Inherits Form

    Private Enum ListKind
        Drug
        Procedure
    End Enum

    Private ReadOnly _grid As New DataGridView()
    Private ReadOnly _name As New TextBox()
    Private ReadOnly _alternate As New TextBox()
    Private ReadOnly _sort As New NumericUpDown()
    Private ReadOnly _status As New Label()
    Private ReadOnly _drugs As New Button()
    Private ReadOnly _procedures As New Button()
    Private _uiFont As Font
    Private _uiFontBold As Font
    Private _kind As ListKind = ListKind.Drug
    Private _loading As Boolean

    Public Sub New()
        InitializeComponent()
        _uiFont = MakeFont(FontStyle.Regular)
        _uiFontBold = MakeFont(FontStyle.Bold)
        Font = _uiFont
        Text = "Substitutes"
        FormBorderStyle = FormBorderStyle.None
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Padding = New Padding(1)
        BackColor = Color.FromArgb(0, 51, 102)
        KeyPreview = True
        ClientSize = New Size(860, 520)

        Dim caption As New Panel With {.Dock = DockStyle.Top, .Height = 36, .BackColor = Color.FromArgb(0, 51, 102)}
        Dim title As New Label With {
            .Text = "Substitutes",
            .Dock = DockStyle.Fill,
            .ForeColor = Color.White,
            .TextAlign = ContentAlignment.MiddleLeft,
            .Padding = New Padding(12, 0, 0, 0)
        }
        Dim btnClose As New Button With {.Text = "✕", .Dock = DockStyle.Right, .Width = 46, .FlatStyle = FlatStyle.Flat, .ForeColor = Color.White, .BackColor = Color.FromArgb(0, 51, 102), .TabStop = False}
        btnClose.FlatAppearance.BorderSize = 0
        btnClose.FlatAppearance.MouseOverBackColor = Color.FromArgb(198, 40, 40)
        caption.Controls.Add(title)
        caption.Controls.Add(btnClose)
        AddClickDragHandler(caption, title)
        AddHandler btnClose.Click, Sub() Me.Close()

        Dim switcher As New Panel With {.Dock = DockStyle.Top, .Height = 44, .BackColor = Color.FromArgb(245, 245, 245)}
        _drugs.Text = "DRUGS"
        _procedures.Text = "PROCEDURES"
        _drugs.SetBounds(12, 6, 120, 32)
        _procedures.SetBounds(140, 6, 150, 32)
        StyleToggle(_drugs)
        StyleToggle(_procedures)
        switcher.Controls.Add(_drugs)
        switcher.Controls.Add(_procedures)

        Dim foot As New Panel With {.Dock = DockStyle.Bottom, .Height = 84, .BackColor = Color.FromArgb(250, 250, 250)}
        Dim add As New Button With {.Text = "ADD"}
        add.SetBounds(620, 8, 110, 32)
        add.FlatStyle = FlatStyle.Flat
        add.BackColor = Color.FromArgb(27, 94, 32)
        add.ForeColor = Color.White
        add.FlatAppearance.BorderSize = 0
        Dim remove As New Button With {.Text = "REMOVE", .FlatStyle = FlatStyle.Flat, .BackColor = Color.Maroon, .ForeColor = Color.White}
        remove.SetBounds(738, 8, 110, 32)
        remove.FlatAppearance.BorderSize = 0
        _name.SetBounds(12, 8, 250, 28)
        _alternate.SetBounds(270, 8, 270, 28)
        _sort.SetBounds(548, 8, 64, 28)
        _sort.Minimum = 1
        _sort.Maximum = 99
        _sort.Value = 1
        _status.SetBounds(12, 46, 820, 28)
        _status.TextAlign = ContentAlignment.MiddleLeft
        foot.Controls.AddRange({_name, _alternate, _sort, add, remove, _status})

        _grid.Dock = DockStyle.Fill
        _grid.ReadOnly = False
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
        AddCol("Id", "Id", 0)
        AddCol("ItemName", "Name", 330)
        AddCol("AlternateName", "Substitute", 330)
        AddCol("Sort", "Sort", 60, DataGridViewContentAlignment.MiddleCenter)
        Dim inactive As New DataGridViewCheckBoxColumn With {.Name = "Inactive", .HeaderText = "Inactive", .DataPropertyName = "Inactive", .Width = 80, .SortMode = DataGridViewColumnSortMode.Automatic}
        inactive.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter
        inactive.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter
        _grid.Columns.Add(inactive)
        _grid.Columns("Id").Visible = False

        Controls.Add(_grid)
        Controls.Add(foot)
        Controls.Add(switcher)
        Controls.Add(caption)
        ApplyFont(Me)
        title.Font = _uiFontBold
        btnClose.Font = _uiFontBold
        _drugs.Font = _uiFontBold
        _procedures.Font = _uiFontBold
        add.Font = _uiFontBold
        remove.Font = _uiFontBold

        AddHandler _drugs.Click, Sub() ShowKind(ListKind.Drug)
        AddHandler _procedures.Click, Sub() ShowKind(ListKind.Procedure)
        AddHandler add.Click, AddressOf AddRow
        AddHandler remove.Click, AddressOf RemoveRows
        AddHandler _grid.CellEndEdit, AddressOf SaveCell
        AddHandler _grid.CurrentCellDirtyStateChanged, Sub()
                                                           If TypeOf _grid.CurrentCell Is DataGridViewCheckBoxCell Then _grid.CommitEdit(DataGridViewDataErrorContexts.Commit)
                                                       End Sub
        AddHandler _grid.CurrentCellChanged, Sub() _grid.Invalidate()
        AddHandler _grid.CellFormatting, AddressOf GridCellFormatting
        AddHandler Me.KeyDown, Sub(sender, e)
                                   If e.KeyCode = Keys.Escape Then Me.Close()
                               End Sub
        AddHandler Me.Shown, Sub() ShowKind(ListKind.Drug)
    End Sub

    Private Sub AddCol(name As String, header As String, width As Integer, Optional align As DataGridViewContentAlignment = DataGridViewContentAlignment.MiddleLeft)
        Dim col As New DataGridViewTextBoxColumn With {.Name = name, .DataPropertyName = name, .HeaderText = header, .Width = width, .SortMode = DataGridViewColumnSortMode.Automatic}
        col.DefaultCellStyle.Alignment = align
        col.HeaderCell.Style.Alignment = align
        _grid.Columns.Add(col)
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
        _grid.DefaultCellStyle.Font = _uiFont
        _grid.ColumnHeadersDefaultCellStyle.Font = _uiFontBold
        _grid.RowsDefaultCellStyle.Font = _uiFont
    End Sub

    Private Sub GridCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 Then Return
        Dim isCurrent = _grid.CurrentCell IsNot Nothing AndAlso _grid.CurrentCell.RowIndex = e.RowIndex
        Dim isSelected = _grid.Rows(e.RowIndex).Selected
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

    Private Shared Sub StyleToggle(btn As Button)
        btn.FlatStyle = FlatStyle.Flat
        btn.FlatAppearance.BorderSize = 0
    End Sub

    Private Sub ShowKind(kind As ListKind)
        _kind = kind
        _drugs.BackColor = If(kind = ListKind.Drug, Color.FromArgb(27, 94, 32), Color.FromArgb(224, 224, 224))
        _drugs.ForeColor = If(kind = ListKind.Drug, Color.White, Color.FromArgb(40, 40, 40))
        _procedures.BackColor = If(kind = ListKind.Procedure, Color.FromArgb(21, 101, 192), Color.FromArgb(224, 224, 224))
        _procedures.ForeColor = If(kind = ListKind.Procedure, Color.White, Color.FromArgb(40, 40, 40))
        _name.Clear()
        _alternate.Clear()
        _sort.Value = 1
        LoadRows()
    End Sub

    Private Function TableName() As String
        Return If(_kind = ListKind.Drug, "mnc.MHCAlternateDrug", "mnc.MHCAlternateProcedure")
    End Function

    Private Function NameColumn() As String
        Return If(_kind = ListKind.Drug, "DrugName", "ProcName")
    End Function

    Private Sub LoadRows()
        Dim table As New DataTable()
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("
                    SELECT Id, " & NameColumn() & " AS ItemName, AlternateName, Sort, Inactive
                    FROM " & TableName() & "
                    ORDER BY " & NameColumn() & ", Sort, Id", cn)
                    cn.Open()
                    Using da As New SqlDataAdapter(cm)
                        da.Fill(table)
                    End Using
                End Using
            End Using
            _status.Text = table.Rows.Count.ToString() & " rows"
            _status.ForeColor = Color.FromArgb(40, 40, 40)
        Catch ex As Exception
            _status.Text = ex.Message
            _status.ForeColor = Color.Maroon
        End Try
        _loading = True
        _grid.DataSource = table
        _loading = False
    End Sub

    Private Sub AddRow(sender As Object, e As EventArgs)
        Dim itemName = _name.Text.Trim()
        Dim alternate = _alternate.Text.Trim()
        If itemName = "" OrElse alternate = "" Then
            _status.Text = "Name and substitute are both required."
            _status.ForeColor = Color.Maroon
            Return
        End If
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("
                    INSERT INTO " & TableName() & " (" & NameColumn() & ", AlternateName, Sort)
                    VALUES (@Name, @Alternate, @Sort)", cn)
                    cm.Parameters.AddWithValue("@Name", itemName)
                    cm.Parameters.AddWithValue("@Alternate", alternate)
                    cm.Parameters.AddWithValue("@Sort", CInt(_sort.Value))
                    cn.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
            ShowKind(_kind)
        Catch ex As Exception
            _status.Text = ex.Message
            _status.ForeColor = Color.Maroon
        End Try
    End Sub

    Private Sub RemoveRows(sender As Object, e As EventArgs)
        Dim ids As New List(Of Integer)
        For Each row As DataGridViewRow In _grid.SelectedRows
            Dim id = row.Cells("Id").Value
            If id Is Nothing OrElse IsDBNull(id) Then Continue For
            ids.Add(CInt(id))
        Next
        If ids.Count = 0 Then Return
        If MessageBox.Show("Remove " & ids.Count.ToString() & " substitute" & If(ids.Count = 1, "", "s") & "?", "Substitutes", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
        Try
            Using cn As New SqlConnection(connPROD)
                cn.Open()
                For Each id In ids
                    Using cm As New SqlCommand("DELETE FROM " & TableName() & " WHERE Id = @Id", cn)
                        cm.Parameters.AddWithValue("@Id", id)
                        cm.ExecuteNonQuery()
                    End Using
                Next
            End Using
            LoadRows()
        Catch ex As Exception
            _status.Text = ex.Message
            _status.ForeColor = Color.Maroon
        End Try
    End Sub

    Private Sub SaveCell(sender As Object, e As DataGridViewCellEventArgs)
        If _loading OrElse e.RowIndex < 0 Then Return
        Dim row = _grid.Rows(e.RowIndex)
        Dim id = row.Cells("Id").Value
        If id Is Nothing OrElse IsDBNull(id) Then Return
        Dim itemName = Convert.ToString(row.Cells("ItemName").Value).Trim()
        Dim alternate = Convert.ToString(row.Cells("AlternateName").Value).Trim()
        Dim sortText = Convert.ToString(row.Cells("Sort").Value).Trim()
        Dim sortValue As Integer
        If itemName = "" OrElse alternate = "" OrElse Not Integer.TryParse(sortText, sortValue) Then
            _status.Text = "Name, substitute, and sort are required."
            _status.ForeColor = Color.Maroon
            LoadRows()
            Return
        End If
        Dim inactive = False
        If row.Cells("Inactive").Value IsNot Nothing AndAlso Not IsDBNull(row.Cells("Inactive").Value) Then inactive = CBool(row.Cells("Inactive").Value)
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("
                    UPDATE " & TableName() & "
                    SET " & NameColumn() & " = @Name, AlternateName = @Alternate, Sort = @Sort, Inactive = @Inactive
                    WHERE Id = @Id", cn)
                    cm.Parameters.AddWithValue("@Name", itemName)
                    cm.Parameters.AddWithValue("@Alternate", alternate)
                    cm.Parameters.AddWithValue("@Sort", sortValue)
                    cm.Parameters.AddWithValue("@Inactive", inactive)
                    cm.Parameters.AddWithValue("@Id", CInt(id))
                    cn.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
            _status.Text = "Saved"
            _status.ForeColor = Color.FromArgb(40, 40, 40)
        Catch ex As Exception
            _status.Text = ex.Message
            _status.ForeColor = Color.Maroon
            LoadRows()
        End Try
    End Sub
End Class
