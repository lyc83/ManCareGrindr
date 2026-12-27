Imports System.Data.SqlClient
Module LocalDBAccessModule
    Public Function FindOneByVisitID(Of T As New)(aID As Integer, tableName As String, sIDToQuery As Integer) As T
        Dim query As String = $"SELECT * FROM {tableName} WHERE AppointmentID = @aID AND StoreID = dbo.get_localStoreID()"
        Dim dt As New DataTable
        Using da As New SqlDataAdapter(query, ConnStringByStoreID(sIDToQuery))
            da.SelectCommand.Parameters.AddWithValue("@aID", aID)
            da.Fill(dt)
        End Using
        If dt.Rows.Count = 0 Then Return Nothing
        Dim entity As New T
        dt.Rows(0).MapTo(entity)
        Return entity
    End Function
    Public Function FindListByVisitID(Of T As New)(aID As Integer, tableName As String, sIDToQuery As Integer) As List(Of T)
        Dim results As New List(Of T)
        Dim query As String = $"SELECT * FROM {tableName} WHERE AppointmentID = @aID AND StoreID = dbo.get_localStoreID()"
        Dim dt As New DataTable
        Using da As New SqlDataAdapter(query, ConnStringByStoreID(sIDToQuery))
            da.SelectCommand.Parameters.AddWithValue("@aID", aID)
            da.Fill(dt)
        End Using
        If dt.Rows.Count = 0 Then Return Nothing
        For Each dr As DataRow In dt.Rows
            Dim entity As New T
            dr.MapTo(entity)
            results.Add(entity)
        Next
        Return results
    End Function

    Public Function FindByAppointmentID(Of T As New)(aIDs As Integer(), tableName As String, sIDToQuery As Integer) As List(Of T)
        Dim results As New List(Of T)

        If aIDs Is Nothing OrElse aIDs.Length = 0 Then Return results

        Dim parameters As String = String.Join(", ", aIDs.Select(Function(id, index) "@VisitID" & index.ToString()))
        Dim query As String = $"SELECT * FROM {tableName} WHERE AppointmentID IN ({parameters}) AND StoreID = dbo.get_localStoreID()"

        Dim dt As New DataTable
        Using da As New SqlDataAdapter(query, ConnStringByStoreID(sIDToQuery))
            For i As Integer = 0 To aIDs.Length - 1
                da.SelectCommand.Parameters.AddWithValue("@VisitID" & i.ToString(), aIDs(i))
            Next
            da.Fill(dt)
        End Using

        For Each dr As DataRow In dt.Rows
            Dim entity As New T
            dr.MapTo(entity)
            results.Add(entity)
        Next

        Return results
    End Function
    Public Function ConnStringByStoreID(sID As Integer) As String
        Dim connDB As String = "Data Source=aspendb.dyndns.biz;Database=@@DB;uid=ACM_Admin;pwd=sw33td34l5@a5p3n;Connection Timeout=60"
        Dim s As Store = stores.FirstOrDefault(Function(x) x.ID = sID)
        Return connDB.Replace("@@DB", $"Aspen{s.Code}")
    End Function
End Module
