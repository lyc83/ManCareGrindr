Imports System.Drawing
Imports System.Windows.Forms

''' <summary>
''' Owns the programmatic store / scheme / month button UI.
''' Form1 only wires the events and runs claim logic.
''' </summary>
Public Class ClaimSelectionPanel
    Private ReadOnly _host As Control
    Private ReadOnly _origin As Point
    Private ReadOnly _btnFont As Font
    Private Const BtnMargin As Integer = 1
    Private Const BtnW As Integer = 40
    Private Const BtnH As Integer = 30

    Public ReadOnly Property StoreButtons As List(Of Button)
    Public ReadOnly Property SchemeButtons As List(Of Button)
    Public ReadOnly Property MonthButtons As List(Of Button)

    Public Event StoreToggled(storeId As Integer, isSelected As Boolean)
    Public Event SchemeSelected(schemeNumber As String)
    Public Event MonthSelected(month As Integer, year As Integer)

    Public Sub New(host As Control, Optional origin As Point = Nothing)
        _host = host
        _origin = If(origin = Point.Empty, New Point(5, 5), origin)
        _btnFont = New Font("Source Sans Pro", 12, FontStyle.Bold)
        StoreButtons = New List(Of Button)
        SchemeButtons = New List(Of Button)
        MonthButtons = New List(Of Button)
    End Sub

    Public Sub Build(stores As IEnumerable(Of Store),
                     logins As IEnumerable(Of ManagedCareLogin),
                     monthsBack As Integer)

        BuildMonthButtons(monthsBack)
    End Sub

    Private Sub BuildStoreButtons(stores As IEnumerable(Of Store))
        For Each store In stores
            Dim btn = _host.NewButton(store.Code, store.StoreID.ToString(),
                                      _origin, StoreButtons.Count, 0,
                                      BtnW, BtnH, BtnMargin, _btnFont)
            btn.Tag = store.StoreID
            StoreButtons.Add(btn)
            AddHandler btn.Click, AddressOf OnStoreClick
        Next
    End Sub

    Private Sub BuildMonthButtons(monthsBack As Integer)
        Dim current = DateTime.Now
        For i = 0 To monthsBack - 1
            Dim target = current.AddMonths(-i)
            Dim text = target.ToString("yyyy-MM")
            Dim btn = _host.NewButton(text, text,
                                      _origin, i, 0,
                                      108, 40, BtnMargin, _btnFont)
            btn.Tag = target
            MonthButtons.Add(btn)
            AddHandler btn.Click, AddressOf OnMonthClick
        Next
    End Sub

    Private Sub BuildSchemeButtons(logins As IEnumerable(Of ManagedCareLogin))
        Dim seen As New HashSet(Of String)
        Dim y = _origin.Y + BtnH * 3

        For Each login In logins.OrderBy(Function(l) l.ManagedCareNumber)
            Dim mcn = login.ManagedCareNumber
            If Not seen.Add(mcn) Then Continue For

            Dim col = SchemeButtons.Where(Function(b) b.Tag.ToString().Left(2) = mcn.Left(2)).Count()
            Dim btn = _host.NewButton(mcn, mcn,
                                      New Point(5, y), col, CInt(mcn.Left(2)),
                                      BtnW, BtnH, BtnMargin, _btnFont)
            btn.Tag = mcn
            SchemeButtons.Add(btn)
            AddHandler btn.Click, AddressOf OnSchemeClick
        Next
    End Sub

    Private Sub OnStoreClick(sender As Object, e As EventArgs)
        Dim btn = DirectCast(sender, Button)
        Dim storeId = CInt(btn.Tag)
        Dim nowSelected = Not (btn.BackColor = Color.Lime)
        RaiseEvent StoreToggled(storeId, nowSelected)
    End Sub

    Private Sub OnSchemeClick(sender As Object, e As EventArgs)
        Dim btn = DirectCast(sender, Button)
        RaiseEvent SchemeSelected(btn.Tag.ToString())
    End Sub

    Private Sub OnMonthClick(sender As Object, e As EventArgs)
        Dim btn = DirectCast(sender, Button)
        Dim dt = DirectCast(btn.Tag, DateTime)
        RaiseEvent MonthSelected(dt.Month, dt.Year)
    End Sub

    Public Sub HighlightStores(selectedIds As IEnumerable(Of Integer))
        Dim setIds = New HashSet(Of Integer)(selectedIds)
        For Each btn In StoreButtons
            btn.BackColor = If(setIds.Contains(CInt(btn.Tag)), Color.Lime, SystemColors.Control)
            btn.Enabled = True
        Next
    End Sub

    Public Sub HighlightScheme(schemeNumber As String)
        For Each btn In SchemeButtons
            btn.BackColor = If(btn.Tag.ToString() = schemeNumber, Color.Yellow, SystemColors.Control)
        Next
    End Sub

    Public Sub HighlightMonth(month As Integer, year As Integer)
        For Each btn In MonthButtons
            Dim dt = DirectCast(btn.Tag, DateTime)
            btn.BackColor = If(dt.Month = month AndAlso dt.Year = year, Color.Yellow, SystemColors.Control)
        Next
    End Sub

    Public Sub SetSchemeEnabled(predicate As Func(Of String, Boolean))
        For Each btn In SchemeButtons
            btn.Enabled = predicate(btn.Tag.ToString())
        Next
    End Sub

    Public Sub SetAllEnabled(enabled As Boolean)
        For Each list In {StoreButtons, SchemeButtons, MonthButtons}
            For Each btn In list
                btn.Enabled = enabled
            Next
        Next
    End Sub
End Class
