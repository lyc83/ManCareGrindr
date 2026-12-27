Imports System.Drawing
Imports System.Windows.Forms

Friend Module AdminUi
    Friend Function MakeFont(style As FontStyle) As Font
        Dim dpiY As Single = 96.0F
        Using g = Graphics.FromHwnd(IntPtr.Zero)
            dpiY = g.DpiY
        End Using
        If dpiY <= 0 Then dpiY = 96.0F
        Return New Font("Source Sans Pro", 9.0F + (2.0F * 72.0F / dpiY), style, GraphicsUnit.Point)
    End Function
End Module

Public Class AdminForm
    Inherits Form

    Private ReadOnly _uiFont As Font
    Private ReadOnly _uiFontBold As Font
    Private ReadOnly _startMhc As Action(Of Action(Of String), Action(Of String))
    Private ReadOnly _startPws As Action(Of Action(Of String), Action(Of String))
    Private ReadOnly _startRhi As Action(Of Action(Of String), Action(Of String))

    Public Sub New(startMhc As Action(Of Action(Of String), Action(Of String)), startPws As Action(Of Action(Of String), Action(Of String)), startRhi As Action(Of Action(Of String), Action(Of String)))
        _startMhc = startMhc
        _startPws = startPws
        _startRhi = startRhi
        _uiFont = MakeFont(FontStyle.Regular)
        _uiFontBold = MakeFont(FontStyle.Bold)
        Font = _uiFont
        Text = "Admin"
        FormBorderStyle = FormBorderStyle.None
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Padding = New Padding(1)
        BackColor = Color.FromArgb(0, 51, 102)
        KeyPreview = True
        ClientSize = New Size(420, 340)

        Dim caption As New Panel With {.Dock = DockStyle.Top, .Height = 36, .BackColor = Color.FromArgb(0, 51, 102)}
        Dim title As New Label With {
            .Text = "Admin",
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

        Dim body As New Panel With {.Dock = DockStyle.Fill, .BackColor = Color.FromArgb(245, 245, 245)}
        Dim drugs As New Button With {
            .Text = "DRUG MAPPING",
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(0, 51, 102),
            .ForeColor = Color.White
        }
        drugs.FlatAppearance.BorderSize = 0
        drugs.SetBounds(24, 28, 220, 40)
        AddHandler drugs.Click, AddressOf OpenDrugMap
        Dim diagnoses As New Button With {
            .Text = "DIAGNOSIS MAPPING",
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(0, 51, 102),
            .ForeColor = Color.White
        }
        diagnoses.FlatAppearance.BorderSize = 0
        diagnoses.SetBounds(24, 80, 220, 40)
        AddHandler diagnoses.Click, AddressOf OpenDiagMap
        Dim scraping As New Button With {
            .Text = "SCRAPING",
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(0, 51, 102),
            .ForeColor = Color.White
        }
        scraping.FlatAppearance.BorderSize = 0
        scraping.SetBounds(24, 132, 220, 40)
        AddHandler scraping.Click, AddressOf OpenScraping
        body.Controls.Add(drugs)
        body.Controls.Add(diagnoses)
        body.Controls.Add(scraping)

        Controls.Add(body)
        Controls.Add(caption)
        ApplyFont(Me)
        title.Font = _uiFontBold
        btnClose.Font = _uiFontBold
        drugs.Font = _uiFontBold
        diagnoses.Font = _uiFontBold
        scraping.Font = _uiFontBold
    End Sub

    Private Sub OpenDrugMap(sender As Object, e As EventArgs)
        Using dlg As New DrugMapForm()
            dlg.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenDiagMap(sender As Object, e As EventArgs)
        Using dlg As New DiagMapForm()
            dlg.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenScraping(sender As Object, e As EventArgs)
        Using dlg As New ScrapingForm(_startMhc, _startPws, _startRhi)
            dlg.ShowDialog(Me)
        End Using
    End Sub

    Private Sub ApplyFont(root As Control)
        root.Font = _uiFont
        For Each child As Control In root.Controls
            ApplyFont(child)
        Next
    End Sub
End Class

Friend Class MappingForm
    Inherits Form

    Public Sub New()
        Dim uiFont = MakeFont(FontStyle.Regular)
        Dim uiFontBold = MakeFont(FontStyle.Bold)
        Font = uiFont
        Text = "Mapping"
        FormBorderStyle = FormBorderStyle.None
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Padding = New Padding(1)
        BackColor = Color.FromArgb(0, 51, 102)
        KeyPreview = True
        ClientSize = New Size(420, 280)

        Dim caption As New Panel With {.Dock = DockStyle.Top, .Height = 36, .BackColor = Color.FromArgb(0, 51, 102)}
        Dim title As New Label With {
            .Text = "Mapping",
            .Dock = DockStyle.Fill,
            .ForeColor = Color.White,
            .Font = uiFontBold,
            .TextAlign = ContentAlignment.MiddleLeft,
            .Padding = New Padding(12, 0, 0, 0)
        }
        Dim btnClose As New Button With {
            .Text = "✕",
            .Dock = DockStyle.Right,
            .Width = 46,
            .FlatStyle = FlatStyle.Flat,
            .ForeColor = Color.White,
            .Font = uiFontBold,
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

        Dim body As New Panel With {.Dock = DockStyle.Fill, .BackColor = Color.FromArgb(245, 245, 245)}
        body.Controls.Add(MapButton("DRUG", 28, uiFontBold, Sub()
                                                                Using dlg As New DrugMapForm()
                                                                    dlg.ShowDialog(Me)
                                                                End Using
                                                            End Sub))
        body.Controls.Add(MapButton("PROCEDURE", 80, uiFontBold, Sub()
                                                                     Using dlg As New ProcMapForm()
                                                                         dlg.ShowDialog(Me)
                                                                     End Using
                                                                 End Sub))
        body.Controls.Add(MapButton("DIAGNOSIS", 132, uiFontBold, Sub()
                                                                      Using dlg As New DiagMapForm()
                                                                          dlg.ShowDialog(Me)
                                                                      End Using
                                                                  End Sub))
        Controls.Add(body)
        Controls.Add(caption)
    End Sub

    Private Shared Function MapButton(caption As String, y As Integer, font As Font, click As EventHandler) As Button
        Dim button As New Button With {
            .Text = caption,
            .Font = font,
            .FlatStyle = FlatStyle.Flat,
            .BackColor = Color.FromArgb(0, 51, 102),
            .ForeColor = Color.White
        }
        button.FlatAppearance.BorderSize = 0
        button.SetBounds(24, y, 220, 40)
        AddHandler button.Click, click
        Return button
    End Function
End Class

Friend Class ScrapingForm
    Inherits Form

    Private ReadOnly _startMhc As Action(Of Action(Of String), Action(Of String))
    Private ReadOnly _startPws As Action(Of Action(Of String), Action(Of String))
    Private ReadOnly _startRhi As Action(Of Action(Of String), Action(Of String))
    Private ReadOnly _mhc As Button
    Private ReadOnly _pws As Button
    Private ReadOnly _rhi As Button
    Private ReadOnly _status As Label

    Public Sub New(startMhc As Action(Of Action(Of String), Action(Of String)), startPws As Action(Of Action(Of String), Action(Of String)), startRhi As Action(Of Action(Of String), Action(Of String)))
        _startMhc = startMhc
        _startPws = startPws
        _startRhi = startRhi
        Dim uiFont = MakeFont(FontStyle.Regular)
        Dim uiFontBold = MakeFont(FontStyle.Bold)
        Font = uiFont
        Text = "Scraping"
        FormBorderStyle = FormBorderStyle.None
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Padding = New Padding(1)
        BackColor = Color.FromArgb(0, 51, 102)
        KeyPreview = True
        ClientSize = New Size(460, 340)

        Dim caption As New Panel With {.Dock = DockStyle.Top, .Height = 36, .BackColor = Color.FromArgb(0, 51, 102)}
        Dim title As New Label With {
            .Text = "Scraping",
            .Dock = DockStyle.Fill,
            .ForeColor = Color.White,
            .Font = uiFontBold,
            .TextAlign = ContentAlignment.MiddleLeft,
            .Padding = New Padding(12, 0, 0, 0)
        }
        Dim btnClose As New Button With {
            .Text = "✕",
            .Dock = DockStyle.Right,
            .Width = 46,
            .FlatStyle = FlatStyle.Flat,
            .ForeColor = Color.White,
            .Font = uiFontBold,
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

        Dim body As New Panel With {.Dock = DockStyle.Fill, .BackColor = Color.FromArgb(245, 245, 245)}
        _mhc = New Button With {
            .Text = "MHC",
            .FlatStyle = FlatStyle.Flat,
            .Font = uiFontBold,
            .BackColor = Color.FromArgb(0, 77, 64),
            .ForeColor = Color.White
        }
        _mhc.FlatAppearance.BorderSize = 0
        _mhc.SetBounds(24, 28, 280, 40)
        AddHandler _mhc.Click, AddressOf RunMhc
        _pws = New Button With {
            .Text = "PWS",
            .FlatStyle = FlatStyle.Flat,
            .Font = uiFontBold,
            .BackColor = Color.FromArgb(230, 81, 0),
            .ForeColor = Color.White
        }
        _pws.FlatAppearance.BorderSize = 0
        _pws.SetBounds(24, 80, 280, 40)
        AddHandler _pws.Click, AddressOf RunPws
        _rhi = New Button With {
            .Text = "RHI",
            .FlatStyle = FlatStyle.Flat,
            .Font = uiFontBold,
            .BackColor = Color.FromArgb(183, 28, 28),
            .ForeColor = Color.White
        }
        _rhi.FlatAppearance.BorderSize = 0
        _rhi.SetBounds(24, 132, 280, 40)
        AddHandler _rhi.Click, AddressOf RunRhi
        _status = New Label With {
            .AutoSize = False,
            .Font = uiFont,
            .ForeColor = Color.FromArgb(40, 40, 40),
            .Text = "MHC catalogues. PWS: drugs, prices, injections, injection prices, procedures, procedure prices, dropdown procedures, dropdown prices, diagnoses. RHI: drugs, then diagnoses."
        }
        _status.SetBounds(24, 184, 410, 56)
        body.Controls.Add(_mhc)
        body.Controls.Add(_pws)
        body.Controls.Add(_rhi)
        body.Controls.Add(_status)
        Controls.Add(body)
        Controls.Add(caption)
    End Sub

    Private Sub SetIdle()
        _mhc.Text = "MHC"
        _pws.Text = "PWS"
        _rhi.Text = "RHI"
        _mhc.Enabled = True
        _pws.Enabled = True
        _rhi.Enabled = True
    End Sub

    Private Sub RunMhc(sender As Object, e As EventArgs)
        _mhc.Enabled = False
        _pws.Enabled = False
        _rhi.Enabled = False
        _startMhc(Sub(text)
                      If IsDisposed Then Return
                      _mhc.Text = text
                  End Sub,
                  Sub(summary)
                      If IsDisposed Then Return
                      SetIdle()
                      MessageBox.Show(Me, summary)
                  End Sub)
    End Sub

    Private Sub RunPws(sender As Object, e As EventArgs)
        _mhc.Enabled = False
        _pws.Enabled = False
        _rhi.Enabled = False
        _startPws(Sub(text)
                      If IsDisposed Then Return
                      _pws.Text = text
                  End Sub,
                  Sub(summary)
                      If IsDisposed Then Return
                      SetIdle()
                      MessageBox.Show(Me, summary)
                  End Sub)
    End Sub

    Private Sub RunRhi(sender As Object, e As EventArgs)
        _mhc.Enabled = False
        _pws.Enabled = False
        _rhi.Enabled = False
        _startRhi(Sub(text)
                      If IsDisposed Then Return
                      _rhi.Text = text
                  End Sub,
                  Sub(summary)
                      If IsDisposed Then Return
                      SetIdle()
                      MessageBox.Show(Me, summary)
                  End Sub)
    End Sub
End Class
