Public Class ClaimWatchHalted
    Inherits Exception
End Class

Public Class ClaimWatch
    Private ReadOnly _gate As New Threading.ManualResetEventSlim(False)
    Private _abort As Integer
    Private _runThrough As Integer
    Private _seenTarget As Integer

    Public ReadOnly StopBefore As String
    Public Property Stopped As Boolean
    Public Event Waiting(label As String)

    Public Sub New(stopBefore As String)
        Me.StopBefore = If(stopBefore, "")
    End Sub

    Public ReadOnly Property Aborted As Boolean
        Get
            Return Threading.Volatile.Read(_abort) <> 0
        End Get
    End Property

    Public Sub Abort()
        Threading.Interlocked.Exchange(_abort, 1)
        Stopped = True
        _gate.Set()
    End Sub

    Public Sub Advance()
        _gate.Set()
    End Sub

    Public Sub RunThrough()
        Threading.Interlocked.Exchange(_runThrough, 1)
        _gate.Set()
    End Sub

    Public Sub CheckAbort()
        If Aborted Then Throw New ClaimWatchHalted()
    End Sub

    Public Function Hold(stage As String) As Boolean
        CheckAbort()
        If Not ReadyToPause(stage) Then Return False
        If Threading.Volatile.Read(_runThrough) <> 0 Then Return False
        _gate.Reset()
        CheckAbort()
        If Threading.Volatile.Read(_runThrough) <> 0 Then Return False
        RaiseEvent Waiting(If(stage, ""))
        _gate.Wait()
        CheckAbort()
        Return False
    End Function

    Private Function ReadyToPause(stage As String) As Boolean
        If Threading.Volatile.Read(_seenTarget) <> 0 Then Return True
        If Not String.Equals(stage, StopBefore, StringComparison.OrdinalIgnoreCase) Then Return False
        Threading.Interlocked.Exchange(_seenTarget, 1)
        Return True
    End Function
End Class
