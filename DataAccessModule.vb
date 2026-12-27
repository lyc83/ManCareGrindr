Option Strict Off
Imports System.Linq
Imports System.Data.SqlClient
Imports System.Collections.Generic
Imports System.Dynamic
Imports System.Runtime.CompilerServices
Imports System.IO
Imports System.Reflection


Module DataAccessModule

    Public DBConnectionTM As String = "Data Source=amjw.dyndns.biz;Initial Catalog=Batavia_Medical_AMTEST;Persist Security Info=True;User ID=acm_admin;Password=sw33td34l5;"


    Public dtSQLSP As New DataTable
    Public SQLdrs As DataRow() = dtSQLSP.Select()
    Public Class SQLStoredProcedure
        Private _needReturnValue As Boolean
        Private _needreturnTable As Boolean
        Public Property ProcedureName As String
        Public Property TimeOutDuration As Integer
        Public Property KeyValuePairs As New List(Of KeyValuePair(Of String, Object))
        Public Property AltConnectionString As String = ""
        Public Property NeedReturnValue() As String
            Get
                Return _needReturnValue
            End Get
            Set(ByVal value As String)
                _needReturnValue = value
                If value And _needreturnTable Then _needreturnTable = False
            End Set
        End Property
        Public Property NeedReturnTable() As Boolean
            Get
                Return _needreturnTable
            End Get
            Set(ByVal value As Boolean)
                _needreturnTable = value
                If value And _needReturnValue Then _needReturnValue = False
            End Set
        End Property
        Public Sub New()
            SetPresetStoredProcedure()
        End Sub
        Public Sub New(TrueForTableFalseForValue As Boolean)
            If TrueForTableFalseForValue Then NeedReturnTable = True
            If Not TrueForTableFalseForValue Then NeedReturnValue = True
            SetPresetStoredProcedure()
        End Sub
        Private Sub SetPresetStoredProcedure()
            dtSQLSP = getDataTable("REF_SQL_StoredProcedures")
            Dim sf0 As New StackFrame(0)
            Dim sf1 As New StackFrame(1)
            Dim sf2 As New StackFrame(2)
            Dim sf3 As New StackFrame(3)
            Dim caller0 As String = sf0.GetMethod.DeclaringType.FullName & "." & sf0.GetMethod.Name
            Dim caller1 As String = sf1.GetMethod.DeclaringType.FullName & "." & sf1.GetMethod.Name
            Dim caller2 As String = sf2.GetMethod.DeclaringType.FullName & "." & sf2.GetMethod.Name
            Dim caller3 As String = sf3.GetMethod.DeclaringType.FullName & "." & sf3.GetMethod.Name
            ProcedureName = If(SPFromCaller(caller1), If(SPFromCaller(caller2), SPFromCaller(caller3)))
            Dim dr As DataRow = dtSQLSP.Select($"MethodToCall = '{ProcedureName}'")(0)
            NeedReturnValue = dr("NeedReturnValue")
            NeedReturnTable = dr("NeedReturnTable")
        End Sub
        Private Function SPFromCaller(caller As String) As String
            'Dim drs As EnumerableRowCollection(Of DataRow) = dtSQLSP.AsEnumerable().Where(Function(a) caller.Contains(a("CallerMethod")))
            'If drs.Count > 0 Then Return drs(0)("MethodToCall") Else Return Nothing
            Return Nothing
        End Function
        Public Sub New(spName As String)
            ProcedureName = spName
        End Sub
        Public Sub New(spName As String, TrueForTableFalseForValue As Boolean)
            ProcedureName = spName
            If TrueForTableFalseForValue Then NeedReturnTable = True
            If Not TrueForTableFalseForValue Then NeedReturnValue = True
        End Sub
        Public Sub New(spName As String, kvpl As List(Of KeyValuePair(Of String, Object)))
            ProcedureName = spName
            KeyValuePairs = kvpl
        End Sub
        Public Sub New(spName As String, altConnStr As String)
            ProcedureName = spName
            AltConnectionString = altConnStr
        End Sub
        Public Sub New(spName As String, kvpl As List(Of KeyValuePair(Of String, Object)), altConnStr As String)
            ProcedureName = spName
            KeyValuePairs = kvpl
            AltConnectionString = altConnStr
        End Sub
        Public Function Execute() As Object
            Try
                Using cn As New SqlConnection(If(AltConnectionString = "", DBConnectionTM, AltConnectionString))
                    Using cm As New SqlCommand(ProcedureName, cn)
                        cm.CommandTimeout = TimeOutDuration
                        cm.CommandType = CommandType.StoredProcedure

                        For i As Integer = 0 To KeyValuePairs.Count - 1
                            cm.Parameters.AddWithValue(KeyValuePairs(i).Key, KeyValuePairs(i).Value)
                        Next
                        cm.Connection.Open()

                        If NeedReturnValue Then
                            addReturnParamToSQLCmd(cm)
                            cm.ExecuteNonQuery()
                            Dim result As Integer = cm.Parameters("@return_value").Value
                            Return result
                        ElseIf NeedReturnTable Then
                            Dim dt As New DataTable
                            Using da As New SqlDataAdapter("", cn)
                                da.SelectCommand = cm
                                da.Fill(dt)
                            End Using
                            Return dt
                        Else
                            Return cm.ExecuteNonQuery()
                        End If

                    End Using
                End Using

            Catch ex As Exception
                MsgBox(ex.Message)
                SaveActionLog(ex.Message)
                Return Nothing
            End Try
        End Function

        Public Sub AddKVP(key As String, value As Object)
            If key.Substring(0, 1) <> "@" Then key = "@" & key
            KeyValuePairs.Add(doKVP(key, value))
        End Sub
        Public Sub ClearKVP()
            KeyValuePairs = New List(Of KeyValuePair(Of String, Object))
        End Sub

        Public Sub AddKVP(prop As PropertyInfo, obj As Object)
            Dim propName As String = prop.Name
            Dim propValue As Object

            If prop.PropertyType.Name = "DateTime" AndAlso prop.GetValue(obj, Nothing) = DateTime.MinValue Then
                propValue = Nothing
            Else
                propValue = prop.GetValue(obj, Nothing)
            End If

            KeyValuePairs.Add(doKVP("@" & propName, propValue))
        End Sub
    End Class
    Public Function RoboSP() As SQLStoredProcedure
        Dim sp As New SQLStoredProcedure()
        Return sp
    End Function
    Public Function RoboSP(altConnString As String) As SQLStoredProcedure
        Dim sp As New SQLStoredProcedure()
        sp.AltConnectionString = altConnString
        Return sp
    End Function
    Public Function getScalar(ByVal columnName As String, ByVal tableName As String, ByVal primaryKey As String, ByVal keyValue As String, Optional ByVal nullAsZero As Boolean = False) As String
        Dim result As String = ""
        Using cn As New SqlConnection(DBConnectionTM)
            Using cm As New SqlCommand("", cn)
                Dim cmd As String = "Select @@column FROM @@table WHERE @@key = @value ORDER BY @@column desc"
                cmd = cmd.Replace("@@column", columnName)
                cmd = cmd.Replace("@@table", tableName)
                cmd = cmd.Replace("@@key", primaryKey)
                cm.Parameters.AddWithValue("@value", keyValue)
                cm.CommandText = cmd
                cm.Connection.Open()
                result = cm.ExecuteScalar()
            End Using
        End Using

        If nullAsZero AndAlso (result Is Nothing Or result = "") Then
            Return "0"
        Else
            Return result
        End If
    End Function
    Public Function setScalar(colUpdate As String, valueUpdate As String, tableName As String, colKey As String, keyValue As String, Optional ByVal nullAsZero As Boolean = False) As Integer
        Dim result As String = ""
        Using cn As New SqlConnection(DBConnectionTM)
            Using cm As New SqlCommand("", cn)
                Dim cmd As String = "UPDATE @@table Set @@colUpdate = @valueUpdateTo WHERE @@key = @keyvalue"
                cmd = cmd.Replace("@@table", tableName)
                cmd = cmd.Replace("@@colUpdate", colUpdate)
                cmd = cmd.Replace("@@key", colKey)
                cm.Parameters.AddWithValue("@keyvalue", keyValue)
                cm.Parameters.AddWithValue("@valueUpdateTo", valueUpdate)
                cm.CommandText = cmd
                cm.Connection.Open()
                result = cm.ExecuteNonQuery()
            End Using
        End Using

        Return result

    End Function


    Public Sub addColumnToDataTable(dt As DataTable, colName As String, typeSuffix As String, Optional defValue As Object = Nothing)
        Dim t As Type = Type.GetType("System." & typeSuffix)
        If dt.Columns.Contains(colName) Then
            If colName = "GST" Then
                colName = "GST1"
            End If
        End If
        Dim dc = New DataColumn(colName, t)
        If Not defValue Is Nothing Then
            dc.DefaultValue = defValue
        End If
        dt.Columns.Add(dc)
    End Sub
    Public Function addRowToDataTable(dt As DataTable, row As String, delimiter As String) As Boolean
        Dim dcc As DataColumnCollection = dt.Columns
        Dim values As String() = row.Split(delimiter)
        If values.Length = dcc.Count Then
            Dim dr As DataRow = dt.NewRow
            For i As Integer = 0 To dt.Columns.Count() - 1
                If dcc(i).DataType = Type.GetType("System.DateTime") Then
                    dr(dcc(i).ColumnName) = CDate(values(i))
                ElseIf dcc(i).DataType = Type.GetType("System.Decimal") Then
                    If values(i) = "-" Then dr(dcc(i).ColumnName) = 0 Else dr(dcc(i).ColumnName) = CDec(values(i).Replace("#", ""))
                Else
                    dr(dcc(i).ColumnName) = values(i)
                End If
            Next
            dt.Rows.Add(dr)
            Return True
        End If
        Return False
    End Function
    Public Function getDataTable(table As String, keyColumn As String(), keyValue As Object()) As DataTable
        Dim dt As New DataTable

        If keyColumn.Length <> keyValue.Length Then MsgBox("getDataTable array mismatch") : Return dt

        Using da As New SqlDataAdapter("", connPROD)
            Dim cmd As String = "Select * FROM @@table"
            cmd = cmd.Replace("@@table", table)

            For i As Integer = 0 To keyColumn.Length - 1
                cmd &= IIf(i = 0, " WHERE ", " And ") & keyColumn(i) & " = @value" & i
                da.SelectCommand.Parameters.AddWithValue("@value" & i, keyValue(i))
            Next

            da.SelectCommand.CommandText = cmd
            da.Fill(dt)
        End Using

        Return dt


    End Function


    <Extension()>
    Public Function SingleLookUp(dt As DataTable, returnColumn As String, kvp As KeyValuePair(Of String, Object)) As Object
        Dim keyTypeName As String = kvp.Value.GetType.Name
        Dim selectString As String
        If keyTypeName = "String" Or keyTypeName = "DateTime" Then
            selectString = $"{kvp.Key} = '{kvp.Value}'"
        Else
            selectString = $"{kvp.Key} = {kvp.Value}"
        End If
        Dim results As DataRow() = dt.Select(selectString)
        Return If(results.Length = 0, Nothing, results(0)(returnColumn))
    End Function


    'Public Function getDataTable(tableName As String) As DataTable
    '    Dim dt As New DataTable
    '    Using da As New SqlDataAdapter("", DefaultDBConnection)
    '        Dim cmd As String = "SELECT * FROM [@@table]"
    '        cmd = cmd.Replace("@@table", tableName)
    '        da.SelectCommand.CommandText = cmd
    '        da.Fill(dt)
    '    End Using
    '    Return dt
    'End Function

    Public Function getDataTable(tableName As String, key As String, value As Object) As DataTable
        Return getDataTable(tableName, doKVP(key, value))
    End Function
    Public Function getDataTable(tableName As String, ParamArray kvps As KeyValuePair(Of String, Object)()) As DataTable
        Dim dt As New DataTable
        Using da As New SqlDataAdapter("", connPROD)
            Dim cmd As String = $"SELECT * FROM {tableName} "
            If kvps.Length > 0 Then
                For i As Integer = 0 To kvps.Length - 1
                    Dim kvp As KeyValuePair(Of String, Object) = kvps(i)
                    Dim kvpString As String = $"{kvp.Key} = @{kvp.Key}"
                    Dim whereString As String = $"{If(i = 0, "WHERE", " AND")} {kvpString}"
                    cmd &= whereString
                    da.SelectCommand.Parameters.AddWithValue($"@{kvp.Key}", kvp.Value)
                Next
            End If
            da.SelectCommand.CommandText = cmd
            da.Fill(dt)
        End Using
        Return dt
    End Function
    Public Function setStuff(tableName As String,
                                       updateColumns As String(),
                                       updateValues As Object(),
                                       keyColumns As String(),
                                       keyValues As Object(),
                                       Optional altConnectionString As String = "") As Boolean

        Dim strUpdateTable As String = " UPDATE @@table ".Replace("@@table", tableName)
        Dim strUpdateWhat As String = " SET "
        Dim strUpdateWho As String = " WHERE "
        Dim cmdText As String
        Dim glue As String = ""

        If updateColumns.Length < 1 Or updateColumns.Length <> updateValues.Length Then MsgBox("lazyupdate : SET problem") : Return False
        If keyColumns.Length < 1 Or keyColumns.Length <> keyValues.Length Then MsgBox("lazyupdate : WHERE problem") : Return False

        For i As Integer = 0 To updateColumns.Length - 1
            glue = ", "
            strUpdateWhat &= updateColumns(i) & " = " & "@upval" & i.ToString("00") & glue
        Next
        strUpdateWhat = strUpdateWhat.Substring(0, strUpdateWhat.Length - glue.Length)

        For j As Integer = 0 To keyColumns.Length - 1
            glue = " AND "
            strUpdateWho &= keyColumns(j) & " = " & "@keyval" & j.ToString("00") & glue
        Next
        strUpdateWho = strUpdateWho.Substring(0, strUpdateWho.Length - glue.Length)

        cmdText = strUpdateTable & strUpdateWhat & strUpdateWho

        Try
            Using cn As New SqlConnection(IIf(altConnectionString = "", DBConnectionTM, altConnectionString))
                Using cm As New SqlCommand(cmdText, cn)
                    cm.Connection.Open()

                    For k As Integer = 0 To updateColumns.Length - 1
                        cm.Parameters.AddWithValue("@upval" & k.ToString("00"), updateValues(k))
                    Next

                    For l As Integer = 0 To keyColumns.Length - 1
                        cm.Parameters.AddWithValue("@keyval" & l.ToString("00"), keyValues(l))
                    Next

                    If cm.ExecuteNonQuery() > 0 Then Return True Else Return False
                End Using
            End Using
        Catch ex As Exception
            MsgBox(ex.Message)
            SaveActionLog(JoinStuff(" | ", ex.Message, cmdText))
            Return False
        End Try
    End Function
    Public Function addStuff(tableName As String,
                                      ColumnNames As String(),
                                      ColumnValues As Object(),
                                      Optional altConnectionString As String = "") As Boolean

        Dim strUpdateTable As String = "INSERT INTO @@table (".Replace("@@table", tableName)
        Dim strUpdateWhat As String = ""
        Dim strUpdateWho As String = ") VALUES ("
        Dim cmdText As String
        Dim glue As String = ""

        'If updateColumns.Length < 1 Or updateColumns.Length <> updateValues.Length Then MsgBox("lazyupdate : SET problem") : Return False
        'If keyColumns.Length < 1 Or keyColumns.Length <> keyValues.Length Then MsgBox("lazyupdate : WHERE problem") : Return False

        For i As Integer = 0 To ColumnNames.Length - 1
            glue = ", "
            strUpdateWhat &= ColumnNames(i) & glue
        Next
        strUpdateWhat = strUpdateWhat.Substring(0, strUpdateWhat.Length - glue.Length)

        For j As Integer = 0 To ColumnValues.Length - 1
            glue = ", "
            strUpdateWho &= "@upval" & j.ToString("00") & glue
        Next
        strUpdateWho = strUpdateWho.Substring(0, strUpdateWho.Length - glue.Length) & ");"

        cmdText = strUpdateTable & strUpdateWhat & strUpdateWho

        Try
            Using cn As New SqlConnection(IIf(altConnectionString = "", DBConnectionTM, altConnectionString))
                Using cm As New SqlCommand(cmdText, cn)
                    cm.Connection.Open()

                    For k As Integer = 0 To ColumnValues.Length - 1
                        cm.Parameters.AddWithValue("@upval" & k.ToString("00"), ColumnValues(k))
                    Next

                    If cm.ExecuteNonQuery() > 0 Then Return True Else Return False
                End Using
            End Using
        Catch ex As Exception
            MsgBox(ex.Message)
            SaveActionLog(JoinStuff(" | ", True, ex.Message, cmdText))
            Return False
        End Try
    End Function
    Public Function updateSQLDBFromRow(sp_name As String, drv As DataRowView, Optional altConnectionString As String = "") As Integer
        Try
            Dim cn As New SqlConnection(IIf(altConnectionString = "", DBConnectionTM, altConnectionString))
            Dim cm As New SqlCommand(sp_name, cn)
            cm.CommandType = CommandType.StoredProcedure
            For Each columnName As String In getSQLSPParameterList(sp_name)
                cm.Parameters.AddWithValue("@" & columnName, drv(columnName))
            Next
            cm.Connection.Open()
            Return cm.ExecuteNonQuery
        Catch ex As Exception
            SaveActionLog(ex.Message)
        End Try
        Return 0
    End Function
    Public Function getSQLSPParameterList(spName As String) As List(Of String)
        Dim dt As DataTable = RoboSP().AddParam("spname", spName).Execute()
        Dim paramList As New List(Of String)
        For Each dr As DataRow In dt.Rows
            paramList.Add(dr("param"))
        Next
        Return paramList
    End Function

    Private Sub addReturnParamToSQLCmd(cm As SqlCommand)
        cm.Parameters.Add("@return_value", SqlDbType.BigInt)
        cm.Parameters("@return_value").Direction = ParameterDirection.Output
    End Sub

    Public Function doKVP(key As String, value As Object) As KeyValuePair(Of String, Object)
        Dim kvp = New KeyValuePair(Of String, Object)(key, value)
        Return kvp
    End Function

    Public Function findFirstRowInDatatable(dtHeader As DataTable, strIndexHeader As String) As Integer
        Dim headerRowIndex As Integer = 0
        For i As Integer = 0 To dtHeader.Rows.Count - 1
            If dtHeader.Rows(i)(0).ToString = strIndexHeader Then
                headerRowIndex = i
                Exit For
            End If
        Next
        Return headerRowIndex
    End Function
    Public Function getColType(colHead As String, mcg As ManagedCareGroup) As String
        colHead = colHead.ToUpper
        If colHead.Contains("DATE") Then Return "DateTime"
        If colHead.ContainsAny("CODE", "NUMBER", "TREATMENT", "NO", "NAME", "NRIC", "COMPANY", "STATUS", "ID", "TYPE") Then Return "String"
        If colHead.ContainsAny("AMOUNT", "GST") Then Return "Decimal"

        Select Case mcg
            Case ManagedCareGroup.FHN
                Return "String"
            Case ManagedCareGroup.ALLIANCE, ManagedCareGroup.ADEPT, ManagedCareGroup.IHP
                Return "Decimal"
        End Select

        Return "String"
    End Function
    Public Enum ManagedCareGroup
        MHC = 1
        ALLIANCE = 2
        FHN = 3
        OHM = 4
        IHP = 5
        ADEPT = 6
        AHB = 7
        OTH = 8
    End Enum
    Public Function checkEmptyRowString(rowString As String, delimCol As String) As Boolean
        If rowString.Split(delimCol).Length = 1 Then Return True
        If rowString.Split(delimCol)(0) = "" And
            rowString.Split(delimCol)(1) = "" And
            rowString.Split(delimCol)(2) = "" Then Return True
        Return False
    End Function

    Public Enum ImportManagedCareDocType
        ClaimInfo = 1
        PaymentAdvice = 2
    End Enum


    Public Function PairWithTempFile(actualFile As String) As String()
        If actualFile = "" Then
            Return Nothing
        Else
            Dim tempfilename As String = Path.GetTempFileName
            File.Copy(actualFile, tempfilename, True)
            Return {actualFile, tempfilename}
        End If
    End Function
    <Extension> Public Sub SetPropertiesFromDataRow(thing As Object, dr As DataRow, ParamArray propsNotToDo() As String)
        Try
            For Each prop As PropertyInfo In thing.GetType().GetProperties()
                If propsNotToDo.Contains(prop.Name) Then Continue For
                If Not dr.Table.Columns.Contains(prop.Name) Then Continue For

                Dim value As Object

                If IsDBNull(dr(prop.Name)) Then
                    If prop.PropertyType.Name = "DateTime" Then value = DateTime.MinValue Else value = Nothing
                Else
                    If prop.Name = "UID" Then
                        value = dr(prop.Name).ToString
                    Else
                        value = dr(prop.Name)
                    End If
                End If
                prop.SetValue(thing, value, Nothing)
            Next
        Catch ex As Exception
            MsgBox(ex.Message)
        End Try

    End Sub
    <Extension> Sub SetVariablesFromDataRow(thing As Object, info As DataRow)
        For Each p As PropertyInfo In thing.GetType.GetProperties
            If info.Table.Columns.Contains(p.Name) Then p.SetValue(thing, info(p.Name))
        Next

        For Each f As FieldInfo In thing.GetType.GetFields
            If info.Table.Columns.Contains(f.Name) Then
                If IsDBNull(info(f.Name)) Then
                    If f.FieldType = GetType(System.DateTime) Then
                        f.SetValue(thing, DateTime.MinValue)
                    Else
                        f.SetValue(thing, Nothing)
                    End If
                Else
                    f.SetValue(thing, info(f.Name))

                End If
            End If
        Next
    End Sub

    <Extension> Sub SetDataRowFromVariables(dr As DataRow, thing As Object)
        For Each p As PropertyInfo In thing.GetType.GetProperties
            If dr.Table.Columns.Contains(p.Name) Then dr(p.Name) = p.GetValue(thing)
        Next

        For Each f As FieldInfo In thing.GetType.GetFields
            If dr.Table.Columns.Contains(f.Name) Then dr(f.Name) = f.GetValue(thing)
        Next
    End Sub

    <Extension> Public Function AddPropertiesAsParameters(sp As SQLStoredProcedure, thing As Object, ParamArray propsNotToDo() As String) As SQLStoredProcedure
        AddPropertiesAsParameters(sp, thing, False, propsNotToDo)
        Return sp
    End Function
    <Extension> Public Function AddPropertiesAsParameters(sp As SQLStoredProcedure, thing As Object, includeUID As Boolean, ParamArray propsNotToDo() As String) As SQLStoredProcedure
        Dim isAddSP As Boolean = If(sp.ProcedureName.Left(3) = "add", True, False)

        Try
            For Each prop As PropertyInfo In thing.GetType().GetProperties
                Dim propName As String = prop.Name

                If propName = "ID" And isAddSP Then Continue For
                If propName = "UID" And Not includeUID Then Continue For
                If propsNotToDo.Contains(propName) Then Continue For

                Dim propValue As Object
                If prop.PropertyType.Name = "DateTime" AndAlso prop.GetValue(thing, Nothing) = DateTime.MinValue Then
                    propValue = Nothing
                Else
                    propValue = prop.GetValue(thing, Nothing)
                End If
                sp.AddKVP(propName, propValue)
            Next
            Return sp
        Catch ex As Exception
            Return Nothing
        End Try

    End Function

#Region "ObjectGetter"
    Private exObj As ExpandoObject
    Private dtObject As New DataTable

    Public Enum dbTable
        Configuration
        Customer
        Transaction
        TenderEntry
        SCH_Appointment
        Item
        Employee
        Stores
        MED_MedicalRecord
        MED_MedicalRecordEntry
        MED_MedicalRecordEntry_Procedure
        MED_MedicalRecordEntry_LabTest
    End Enum
    Public Function getObjectByID(dbS As dbTable, indexNo As Integer) As Object
        Dim key As String = "ID"
        Select Case dbS
            Case dbTable.Stores : key = "StoreID"
            Case dbTable.Transaction : key = "TransactionNumber"
            Case Else : key = "ID"
        End Select
        Return getObjectFromDB(dbS.ToString, key, indexNo)
    End Function
    Public Function getObjectsByForeignKey(dbS As dbTable, foreignKVp As KeyValuePair(Of String, Object)) As List(Of Object)
        Return getObjectsFromDB(dbS.ToString, foreignKVp.Key, foreignKVp.Value)
    End Function

    Public Function getObjectFromDB(table As String, primaryKey As String, value As Object) As Object
        dtObject = New DataTable
        dtObject = getDataTable(table, doKVP(primaryKey, value))
        If dtObject Is Nothing Or dtObject.Rows.Count < 1 Then Return Nothing
        Dim dr As DataRow = dtObject.Rows(0)
        exObj = New ExpandoObject
        AppendPropertiesToObjectFromDataRow(exObj, dr)
        Return exObj
    End Function

    Public Function getObjectsFromDB(table As String, foreignKey As String, value As Object) As List(Of Object)
        exObj = New ExpandoObject
        dtObject = New DataTable
        dtObject = getDataTable(table, doKVP(foreignKey, value))
        If dtObject Is Nothing Or dtObject.Rows.Count < 1 Then Return Nothing
        Dim listObj As New List(Of Object)
        For Each dr As DataRow In dtObject.Rows
            exObj = New ExpandoObject
            AppendPropertiesToObjectFromDataRow(exObj, dr)
            listObj.Add(exObj)
        Next
        Return listObj
    End Function

    Private Sub AppendPropertiesToObjectFromDataRow(exobj As ExpandoObject, dr As DataRow)
        For Each dc As DataColumn In dr.Table.Columns
            AppendPropertyToObject(exobj, dc.ColumnName, dr(dc.ColumnName))
        Next
    End Sub
    Private Sub AppendPropertyToObject(exobj As ExpandoObject, propertyName As String, propertyValue As Object)
        CType(exobj, IDictionary(Of String, Object))(propertyName) = propertyValue
    End Sub
    Public Function DataTableToObjectArray(dt As DataTable, theType As Type) As IList
        Dim theThing As Object
        Dim listType As Type = GetType(List(Of)).MakeGenericType({theType})
        Dim thinglist As IList = CType(Activator.CreateInstance(listType), IList)
        For Each row As DataRow In dt.Rows
            theThing = Activator.CreateInstance(theType)
            SetPropertiesFromDataRow(theThing, row)
            thinglist.Add(theThing)
        Next
        Return thinglist
    End Function
#End Region

End Module

Module DataExtensions
    <Extension> Function AddParam(sp As SQLStoredProcedure, key As String, value As Object) As SQLStoredProcedure
        If key.Substring(0, 1) <> "@" Then key = "@" & key
        sp.AddKVP(key, value)
        Return sp
    End Function
    <Extension> Function GetValue(row As DataRow, column As String) As Object
        If row.Table.Columns.Contains(column) Then
            Dim colType As String = row.Table.Columns(column).DataType.Name
            Select Case colType
                Case "String" : Return If(row(column).Trim.Replace("(", "-").Replace(")", "") = "-", 0, row(column).Trim.Replace("(", "-").Replace(")", ""))
                Case "Int32", "Int64" : Return CInt(row(column).ToString.Replace("(", "-").Replace(")", ""))
                Case "Decimal" : Return CDec(row(column).ToString.Replace("(", "-").Replace(")", ""))
                Case "DateTime" : Return CDate(row(column))
            End Select
            Return Nothing
        Else
            Return Nothing
        End If
    End Function

    <Extension> Function Sort(table As DataTable, sortString As String) As DataTable
        table.DefaultView.Sort = sortString
        Return table.DefaultView.ToTable
    End Function
    <Extension> Sub AddDateRankColumn(table As DataTable, nameDateCol As String)
        table.Sort(nameDateCol)
        table.Columns.Add("DateRank", System.Type.GetType("System.Int32"))

        Dim rank As Integer = 0
        Dim thisDate As Date
        Dim prevDate As Date = DateTime.MinValue

        For Each row As DataRow In table.Rows
            thisDate = row(nameDateCol)
            If thisDate <> prevDate Then
                rank += 1
            End If
            row("DateRank") = rank
            prevDate = thisDate
        Next
    End Sub

    <Extension> Function ColumnSum(table As DataTable, colName As String) As Decimal
        Dim sum As Decimal = 0
        If Not table.Columns(colName).DataType.Name.IsOneOf("Int32", "Decimal") Then Return sum

        For Each row As DataRow In table.Rows
            sum += row(colName)
        Next

        Return sum
    End Function


    <Extension> Function Contains(strs As String(), toMatch As String) As Boolean
        Dim result As Boolean = False
        For Each str As String In strs
            If str = toMatch Then result = True
        Next
        Return result
    End Function

    <Extension> Public Sub MapPropertiesTo(ObjectFrom As Object, ObjectTo As Object, ParamArray propertiesOfObjectFromToIgnore As String())
        For Each frProp As PropertyInfo In ObjectFrom.GetType().GetProperties
            If propertiesOfObjectFromToIgnore.Contains(frProp.Name) Then Continue For
            For Each toProp As PropertyInfo In ObjectTo.GetType().GetProperties
                If frProp.Name = toProp.Name Then toProp.SetValue(ObjectTo, frProp.GetValue(ObjectFrom, Nothing), Nothing)
            Next
        Next
    End Sub

    Public Function ConvertDataTable(Of T)(ByVal dt As DataTable) As List(Of T)
        Dim data As List(Of T) = New List(Of T)()
        For Each row As DataRow In dt.Rows
            Dim item As T = Activator.CreateInstance(Of T)()
            item.SetVariablesFromDataRow(row)
            data.Add(item)
        Next
        Return data
    End Function

    Public Function getPublicHolidays() As List(Of Date)
        Dim listPH As New List(Of Date)
        Dim dt As New DataTable
        Using da As New SqlDataAdapter("SELECT DISTINCT SpecialDate FROM SCH_CustomRate WHERE SpecialDate IS NOT NULL ORDER BY SpecialDate", connPROD)
            da.Fill(dt)
        End Using
        For Each ph In dt.Rows
            listPH.Add(ph("SpecialDate"))
        Next
        Return listPH
    End Function

End Module