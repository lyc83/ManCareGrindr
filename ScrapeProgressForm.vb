Public Class ScrapeProgressForm
    Inherits Form

    Private ReadOnly _phase As New Label()
    Private ReadOnly _drugs As New Label()
    Private ReadOnly _procedures As New Label()
    Private ReadOnly _diagnoses As New Label()
    Private ReadOnly _log As New ListBox()
    Private ReadOnly _close As New Button()
    Private _uiFont As Font
    Private _uiFontBold As Font

    Public Sub New()
        _uiFont = MakeFont(FontStyle.Regular)
        _uiFontBold = MakeFont(FontStyle.Bold)
        Font = _uiFont
        Text = "Scrape MHC"
        FormBorderStyle = FormBorderStyle.None
        ShowInTaskbar = False
        StartPosition = FormStartPosition.Manual
        Padding = New Padding(1)
        BackColor = Color.FromArgb(0, 51, 102)
        KeyPreview = True
        ClientSize = New Size(640, 460)

        Dim caption As New Panel With {.Dock = DockStyle.Top, .Height = 36, .BackColor = Color.FromArgb(0, 51, 102)}
        Dim title As New Label With {
            .Text = "Scrape MHC",
            .Dock = DockStyle.Fill,
            .ForeColor = Color.White,
            .TextAlign = ContentAlignment.MiddleLeft,
            .Padding = New Padding(12, 0, 0, 0)
        }
        _close.Text = "✕"
        _close.Dock = DockStyle.Right
        _close.Width = 46
        _close.FlatStyle = FlatStyle.Flat
        _close.ForeColor = Color.White
        _close.BackColor = Color.FromArgb(0, 51, 102)
        _close.FlatAppearance.BorderSize = 0
        _close.FlatAppearance.MouseOverBackColor = Color.FromArgb(198, 40, 40)
        _close.Enabled = False
        caption.Controls.Add(title)
        caption.Controls.Add(_close)
        AddClickDragHandler(caption, title)
        AddHandler _close.Click, Sub() Close()

        _phase.Dock = DockStyle.Top
        _phase.Height = 42
        _phase.BackColor = Color.White
        _phase.ForeColor = Color.FromArgb(20, 20, 20)
        _phase.TextAlign = ContentAlignment.MiddleLeft
        _phase.Padding = New Padding(12, 0, 12, 0)
        _phase.Text = "Starting"

        Dim counts As New Panel With {.Dock = DockStyle.Top, .Height = 78, .BackColor = Color.FromArgb(236, 239, 241)}
        AddCounter(counts, "DRUGS", _drugs, 12)
        AddCounter(counts, "PROCEDURES", _procedures, 220)
        AddCounter(counts, "DIAGNOSES", _diagnoses, 428)

        _log.Dock = DockStyle.Fill
        _log.BorderStyle = BorderStyle.None
        _log.BackColor = Color.White
        _log.IntegralHeight = False

        Controls.Add(_log)
        Controls.Add(counts)
        Controls.Add(_phase)
        Controls.Add(caption)
        ApplyFont(Me)
        title.Font = _uiFontBold
        _close.Font = _uiFontBold
        _phase.Font = _uiFontBold
        _drugs.Font = New Font(_uiFontBold.FontFamily, _uiFontBold.Size + 8, FontStyle.Bold)
        _procedures.Font = _drugs.Font
        _diagnoses.Font = _drugs.Font
    End Sub

    Private Sub AddCounter(host As Panel, caption As String, value As Label, x As Integer)
        Dim cap As New Label With {
            .Text = caption,
            .Bounds = New Rectangle(x, 8, 180, 18),
            .ForeColor = Color.FromArgb(80, 80, 80)
        }
        value.Text = "0"
        value.Bounds = New Rectangle(x, 28, 180, 40)
        value.ForeColor = Color.FromArgb(20, 20, 20)
        host.Controls.Add(cap)
        host.Controls.Add(value)
    End Sub

    Public Sub Report(status As MhcScrapeProgress)
        If IsDisposed OrElse status Is Nothing Then Return
        If InvokeRequired Then
            BeginInvoke(New Action(Of MhcScrapeProgress)(AddressOf Report), status)
            Return
        End If
        _phase.Text = (status.Catalogue & "   " & status.Detail).Trim()
        _drugs.Text = status.Drugs.ToString("N0")
        _procedures.Text = status.Procedures.ToString("N0")
        _diagnoses.Text = status.Diagnoses.ToString("N0")
        If Not String.IsNullOrWhiteSpace(status.LogLine) Then
            _log.Items.Add(status.LogLine)
            _log.TopIndex = _log.Items.Count - 1
        End If
    End Sub

    Public Sub Finish(summary As String)
        If IsDisposed Then Return
        If InvokeRequired Then
            BeginInvoke(New Action(Of String)(AddressOf Finish), summary)
            Return
        End If
        _phase.Text = "Finished"
        If Not String.IsNullOrWhiteSpace(summary) Then
            For Each line In summary.Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                _log.Items.Add(line)
            Next
            _log.TopIndex = _log.Items.Count - 1
        End If
        _close.Enabled = True
    End Sub

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        Dim scr = If(Owner IsNot Nothing, Screen.FromControl(Owner), Screen.PrimaryScreen)
        Dim area = scr.WorkingArea
        Location = New Point(area.Left + 16, area.Top + 16)
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If keyData = Keys.Escape AndAlso _close.Enabled Then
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
    End Sub
End Class
