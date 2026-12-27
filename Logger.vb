Imports System.Data.SqlClient
Imports System.IO

Public Module Logger
    Private Const LogDirectory As String = "C:\GrinderLogs"
    Private ReadOnly _gate As New Object()
    Private _runSerial As String = ""
    Private _runDir As String = ""
    ' 0 means this thread has no worker. Worker numbers are 1-based, matching W1.
    <ThreadStatic> Private _worker As Integer

    Public ReadOnly Property RunSerial As String
        Get
            SyncLock _gate
                Return _runSerial
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property RunDirectory As String
        Get
            Return EnsureRun()
        End Get
    End Property

    ' One folder per start. The name is UTC yyyyMMdd-HHmmss.
    Public Function BeginRun() As String
        Dim serial = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")
        SyncLock _gate
            If serial = _runSerial Then serial &= "-" & DateTime.UtcNow.ToString("fff")
            _runSerial = serial
            _runDir = Path.Combine(LogDirectory, serial)
            Directory.CreateDirectory(_runDir)
        End SyncLock
        Return serial
    End Function

    Public Sub UseWorker(workerNumber As Integer)
        _worker = Math.Max(0, workerNumber)
    End Sub

    Public ReadOnly Property CurrentWorker As Integer
        Get
            Return _worker
        End Get
    End Property

    Public Sub Log(scheme As String, storeID As Integer, msg As String)
        Write(_worker, scheme, storeID, msg)
    End Sub

    Public Sub LogToWorker(workerNumber As Integer, scheme As String, storeID As Integer, msg As String)
        Write(workerNumber, scheme, storeID, msg)
    End Sub

    Public Sub LogError(source As String, storeId As Integer, scheme As String, claimId As Integer?, ex As Exception)
        Dim message As String = If(ex Is Nothing, "", ex.Message)
        Log(If(String.IsNullOrEmpty(scheme), "ERR", scheme), storeId, source & " " & message)
        Try
            Using cn As New SqlConnection(connPROD)
                Using cm As New SqlCommand("
                    INSERT INTO mnc.AppError (StoreId, Scheme, ClaimId, Source, Message, Detail)
                    VALUES (@StoreId, @Scheme, @ClaimId, @Source, @Message, @Detail)", cn)
                    cm.Parameters.AddWithValue("@StoreId", If(storeId = 0, CType(DBNull.Value, Object), storeId))
                    cm.Parameters.AddWithValue("@Scheme", If(String.IsNullOrEmpty(scheme), CType(DBNull.Value, Object), scheme))
                    cm.Parameters.AddWithValue("@ClaimId", If(claimId.HasValue, CType(claimId.Value, Object), DBNull.Value))
                    cm.Parameters.AddWithValue("@Source", If(String.IsNullOrEmpty(source), CType(DBNull.Value, Object), source))
                    cm.Parameters.AddWithValue("@Message", If(String.IsNullOrEmpty(message), CType(DBNull.Value, Object), Left(message, 400)))
                    cm.Parameters.AddWithValue("@Detail", If(ex Is Nothing, CType(DBNull.Value, Object), ex.ToString()))
                    cn.Open()
                    cm.ExecuteNonQuery()
                End Using
            End Using
        Catch
        End Try
    End Sub

    Private Sub Write(workerNumber As Integer, scheme As String, storeID As Integer, msg As String)
        Try
            Dim dir = EnsureRun()
            Dim fileName = If(workerNumber > 0, "W" & workerNumber.ToString() & ".txt", "run.txt")
            Dim path = IO.Path.Combine(dir, fileName)
            Dim schemeText = If(String.IsNullOrEmpty(scheme), "-", scheme)
            Dim where = If(storeID > 0, schemeText & " s" & storeID.ToString("00") & " ", schemeText & " ")
            Dim line = DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss.fff]") & " " & where & msg
            SyncLock _gate
                Dim header = Not IO.File.Exists(path)
                Using stream As New StreamWriter(path, True)
                    If header Then
                        stream.WriteLine("run " & _runSerial & "Z" & If(workerNumber > 0, " worker " & workerNumber.ToString(), ""))
                    End If
                    stream.WriteLine(line)
                End Using
            End SyncLock
        Catch
        End Try
    End Sub

    Private Function EnsureRun() As String
        SyncLock _gate
            If _runDir <> "" Then Return _runDir
            _runSerial = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")
            _runDir = IO.Path.Combine(LogDirectory, _runSerial)
            Directory.CreateDirectory(_runDir)
            Return _runDir
        End SyncLock
    End Function
End Module
