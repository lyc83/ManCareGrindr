Imports System.Data.Entity
Imports System.Linq
Imports System.Linq.Expressions
Imports System.Reflection
Imports System.Data.Entity.Infrastructure
Imports System.Data.Entity.Core.Metadata.Edm
Imports System.Data.Entity.Core.Objects
Imports System.Collections.Generic
Imports System.Runtime.CompilerServices
Imports System.Text
Imports System.Globalization
Public Class Connection
    Public Const CONN_ENTITY_METADATA As String = "metadata=res://*/EntityModels.@@DBEntity.csdl|res://*/EntityModels.@@DBEntity.ssdl|res://*/EntityModels.@@DBEntity.msl;provider=System.Data.SqlClient;provider connection string='data source=aspendb.dyndns.biz;App=EntityFramework'"
End Class

Public Class ProdDB
    Inherits PRODEntities

    Public Shared Function GetPRODScalar(Of T As Class)(wantedColumn As String, keyname As String, value As Object) As Object
        Try
            Using db As New ProdDB()
                Dim parameter As ParameterExpression = Expression.Parameter(GetType(T))
                Dim keyProperty As MemberExpression = Expression.Property(parameter, keyname)
                Dim valueExpression As ConstantExpression = Expression.Constant(value)
                Dim equalityExpression As BinaryExpression = Expression.Equal(keyProperty, valueExpression)
                Dim lambda As LambdaExpression = Expression.Lambda(Of Func(Of T, Boolean))(equalityExpression, parameter)
                Dim resultObject As T = db.Set(Of T)().Where(CType(lambda, Expression(Of Func(Of T, Boolean)))).FirstOrDefault()
                If resultObject IsNot Nothing Then
                    Dim propertyInfo As PropertyInfo = resultObject.GetType().GetProperty(wantedColumn)
                    Dim result As Object = propertyInfo.GetValue(resultObject)

                    If result IsNot Nothing AndAlso Not DBNull.Value.Equals(result) Then
                        Return result
                    Else
                        Return Nothing
                    End If
                End If
            End Using
        Catch ex As Exception
            SaveLog(ex)
        End Try
        Return Nothing
    End Function
    Public Shared Function GetFirst(Of T As Class)(keyValue As Object) As T
        Using db As New ProdDB()
            Dim entityType As Type = GetType(T)
            Dim entitySet As DbSet = db.Set(entityType)
            Dim entity As Object = entitySet.Find(keyValue)
            Return entity
        End Using
    End Function

    Public Shared Function GetFirst(Of T As Class)(keyName As String, keyValue As Object) As T
        Return GetAll(Of T)(keyName, keyValue).FirstOrDefault()
    End Function

    Public Shared Function GetFirst(Of T As Class)(ParamArray filters As Filter()) As T
        Return GetAll(Of T)(filters).FirstOrDefault()
    End Function

    Public Shared Function GetAll(Of T As Class)() As List(Of T)
        Using db As New ProdDB()
            Dim entityType As Type = GetType(T)
            Dim entitySet As DbSet(Of T) = db.Set(Of T)()
            Dim entities As List(Of T) = entitySet.ToList()
            Return entities
        End Using
    End Function
    Public Shared Function GetAll(Of T As Class)(ParamArray includes() As Expression(Of Func(Of T, Object))) As List(Of T)
        Using db As New ProdDB()
            Dim query As IQueryable(Of T) = db.Set(Of T)()
            ' Apply includes if any
            For Each include As Expression(Of Func(Of T, Object)) In includes
                query = query.Include(include)
            Next
            Return query.ToList()
        End Using
    End Function


    Public Shared Function GetAllActive(Of T As Class)() As List(Of T)
        Using db As New ProdDB()
            Dim entityType As Type = GetType(T)
            Dim entitySet As DbSet(Of T) = db.Set(Of T)()
            Dim entities As List(Of T)
            Dim inactiveProperty As PropertyInfo = entityType.GetProperty("Inactive")
            If inactiveProperty IsNot Nothing AndAlso inactiveProperty.PropertyType Is GetType(Boolean) Then
                Dim parameter As ParameterExpression = Expression.Parameter(entityType)
                Dim propertyAccess As MemberExpression = Expression.Property(parameter, inactiveProperty)
                Dim equalityExpression As BinaryExpression = Expression.Equal(propertyAccess, Expression.Constant(False))
                Dim lambda As Expression(Of Func(Of T, Boolean)) = Expression.Lambda(Of Func(Of T, Boolean))(equalityExpression, parameter)
                entities = entitySet.Where(lambda).ToList()
            Else
                entities = entitySet.ToList()
            End If
            Return entities
        End Using
    End Function

    Public Shared Function GetAll(Of T As Class)(keyName As String, keyValue As Object) As List(Of T)
        Return GetAll(Of T)(New Filter(keyName, FilterCondition.Equal, keyValue))
    End Function
    Public Shared Function GetAll(Of T As Class)(ParamArray filters As Filter()) As List(Of T)
        Using db As New ProdDB()
            Dim entityType As Type = GetType(T)
            Dim entitySet As IQueryable(Of T) = CType(db.Set(entityType), IQueryable(Of T))
            Dim parameter As ParameterExpression = Expression.Parameter(entityType)
            Dim filterExps As New List(Of Expression)()

            For Each f As Filter In filters
                filterExps.Add(f.LINQExp(parameter))
            Next

            Dim combExp As Expression = Nothing
            For Each exp As Expression In filterExps
                If combExp Is Nothing Then combExp = exp Else combExp = Expression.And(combExp, exp)
            Next

            Dim lambda As LambdaExpression = Expression.Lambda(combExp, parameter)

            Dim whereMethod As MethodInfo = GetType(Queryable).GetMethods().First(Function(method) method.Name = "Where" AndAlso method.GetParameters().Length = 2)
            Dim genericWhereMethod As MethodInfo = whereMethod.MakeGenericMethod(entityType)
            Dim filteredEntities As IQueryable(Of T) = genericWhereMethod.Invoke(Nothing, New Object() {entitySet, lambda})

            If filteredEntities Is Nothing Then Return Nothing
            Dim toListMethod As MethodInfo = GetType(Enumerable).GetMethods().First(Function(method) method.Name = "ToList" AndAlso method.GetParameters().Length = 1)
            Dim specificToListMethod As MethodInfo = toListMethod.MakeGenericMethod(entityType)
            Dim entities As List(Of T) = CType(specificToListMethod.Invoke(Nothing, New Object() {filteredEntities}), List(Of T))

            Return entities
        End Using
    End Function
    Public Shared Function GetAllWithInclude(Of T As Class)(ParamArray includes() As String) As List(Of T)
        Using db As New ProdDB()
            Dim query As IQueryable(Of T) = db.Set(Of T)()
            ' Apply each include in the includes array
            For Each include As String In includes
                query = query.Include(include)
            Next
            Return query.ToList()
        End Using
    End Function
    Public Shared Function GetAllWithFiltersAndIncludes(Of T As Class)(Optional filters As Filter() = Nothing, Optional includes As String() = Nothing) As List(Of T)
        Using db As New ProdDB()
            Dim query As IQueryable(Of T) = db.Set(Of T)()

            ' Apply filters if any
            If filters IsNot Nothing AndAlso filters.Any() Then
                Dim entityType As Type = GetType(T)
                Dim parameter As ParameterExpression = Expression.Parameter(entityType)
                Dim filterExps As New List(Of Expression)()

                For Each f As Filter In filters
                    filterExps.Add(f.LINQExp(parameter))
                Next

                Dim combExp As Expression = Nothing
                For Each exp As Expression In filterExps
                    If combExp Is Nothing Then
                        combExp = exp
                    Else
                        combExp = Expression.And(combExp, exp)
                    End If
                Next

                Dim lambda As LambdaExpression = Expression.Lambda(combExp, parameter)

                Dim whereMethod As MethodInfo = GetType(Queryable).GetMethods().First(Function(method) method.Name = "Where" AndAlso method.GetParameters().Length = 2)
                Dim genericWhereMethod As MethodInfo = whereMethod.MakeGenericMethod(entityType)
                query = CType(genericWhereMethod.Invoke(Nothing, New Object() {query, lambda}), IQueryable(Of T))
            End If

            ' Apply includes if any
            If includes IsNot Nothing Then
                For Each include As String In includes
                    query = query.Include(include)
                Next
            End If

            ' Execute the query
            Return query.ToList()
        End Using
    End Function

    Public Class Filter
        Public Property Key As String
        Public Property Value As Object
        Public Property Values As IList
        Public Property Condition As FilterCondition

        Public Sub New(_key As String, _condition As FilterCondition, _value As Object)
            Key = _key
            Value = _value
            Condition = _condition
        End Sub

        Public Sub New(_key As String, _condition As FilterCondition, _values As IList)
            Key = _key
            Values = _values
            Condition = _condition
        End Sub

        Public Function LINQExp(parameter As ParameterExpression) As System.Linq.Expressions.Expression
            Dim propertyAccess As Expression = Expression.Property(parameter, Key)
            Dim propertyType As Type = CType(propertyAccess.Type, Type)

            If Condition = FilterCondition.Contains OrElse Condition = FilterCondition.NotContains Then
                Dim containsMethod As MethodInfo = GetType(Enumerable).GetMethods().Where(Function(m) m.Name = "Contains" AndAlso m.GetParameters().Length = 2).First()
                containsMethod = containsMethod.MakeGenericMethod(propertyType)
                ' Convert Values to a list of the property's type
                Dim valueList As IList = CType(Activator.CreateInstance(GetType(List(Of )).MakeGenericType(propertyType)), IList)
                For Each value As Object In Values
                    valueList.Add(Convert.ChangeType(value, propertyType))
                Next
                Dim valueListExpression As Expression = Expression.Constant(valueList, valueList.GetType())
                Dim containsExpression As Expression = Expression.Call(Nothing, containsMethod, valueListExpression, propertyAccess)
                If Condition = FilterCondition.NotContains Then containsExpression = Expression.Not(containsExpression)
                Return containsExpression
            End If

            Dim valueExpression As ConstantExpression = Expression.Constant(Value, propertyType)
            Dim comparisonExpression As BinaryExpression = Expression.MakeBinary(Condition, propertyAccess, valueExpression)
            Return comparisonExpression
        End Function
    End Class

    Public Shared Sub SaveLog(ex As Exception)
        Try
            SaveLog(ex, "", LogLevel.Error)
        Catch e As Exception
            SaveLog(e)
        End Try
    End Sub
    Public Shared Sub SaveLog(ex As Exception, level As LogLevel)
        Try
            SaveLog(ex, "", level)
        Catch e As Exception
            SaveLog(e)
        End Try
    End Sub
    Public Shared Sub SaveLog(ex As Exception, ParamArray things As Object())
        Try
            SaveLog(ex, LogLevel.Error, things)
        Catch e As Exception
            SaveLog(e)
        End Try
    End Sub
    Public Shared Sub SaveLog(ex As Exception, level As LogLevel, ParamArray things As Object())
        Try
            Dim thingMsg As String = ""
            For Each thing As Object In things
                thingMsg &= $"[obj{Array.IndexOf(things, thing)}] {ObjectToJSON(thing)},{NL}"
            Next
            thingMsg = thingMsg.Substring(0, thingMsg.Length - 3)
            SaveLog(ex, thingMsg, level)
        Catch e As Exception
            SaveLog(e)
        End Try
    End Sub
    Public Shared Sub SaveLog(ex As Exception, msg As String)
        SaveLog(ex, msg, LogLevel.Error)
    End Sub
    Public Shared Function ConcatInnerException(ByRef msg As String, ex As Exception, index As Integer) As Exception
        Dim innerEx As Exception = ex.InnerException
        If innerEx Is Nothing Then Return Nothing
        msg &= $" InnerEx{index}:{innerEx.Message}"
        Return innerEx
    End Function
    Public Shared Function ConcatEntityValidationErrors(dbEx As System.Data.Entity.Validation.DbEntityValidationException) As String
        Dim errors As New StringBuilder()
        For Each validationResult As Validation.DbEntityValidationResult In dbEx.EntityValidationErrors
            For Each err As Validation.DbValidationError In validationResult.ValidationErrors
                errors.AppendLine($" Entity: {validationResult.Entry.Entity.GetType().Name}, Property: {err.PropertyName}, Error: {err.ErrorMessage}")
            Next
        Next
        Return errors.ToString()
    End Function

    Public Shared Sub SaveLog(ex As Exception, additionalMsg As String, level As LogLevel)
        Try
#If DEBUG Then
            MessageBox.Show(ex.Message)
#End If
            Dim assemblyName As String = Assembly.GetExecutingAssembly().GetName().Name
            Dim messageStackTrace As String = ex.StackTrace
            Dim lineNumberString As String = messageStackTrace.RegexFirstCapGrp(":line (\d+)")

            Dim match As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(messageStackTrace, "at (.*?) in (.*?):line")
            Dim stackmethod As String = match.Groups(1).Value
            Dim codePathString As String = match.Groups(2).Value

            Dim filename As String = System.IO.Path.GetFileNameWithoutExtension(codePathString)
            Dim methodname As String = stackmethod.RegexFirstCapGrp("\.([^.]+)\(")

            Dim lineNumber As Integer = 0
            If IsNumeric(lineNumberString) Then lineNumber = CInt(lineNumberString)

            Dim msg As String = ex.Message

            ' Handling InnerExceptions
            Dim exc As Exception = ex
            For i As Integer = 0 To 5
                exc = ConcatInnerException(msg, exc, i)
                If exc Is Nothing Then Exit For
            Next

            ' Handling DbEntityValidationException
            If TypeOf ex Is System.Data.Entity.Validation.DbEntityValidationException Then
                Dim dbEx As System.Data.Entity.Validation.DbEntityValidationException = DirectCast(ex, System.Data.Entity.Validation.DbEntityValidationException)
                msg &= ConcatEntityValidationErrors(dbEx)
            End If

            Dim userID As Integer = 0

            Dim log As EventLog = New EventLog With {
                .LogDate = DateTime.Now,
                .LogLevel = level,
                .MachineName = Environment.MachineName,
                .AppName = assemblyName,
                .AppVersion = "",
                .ViewName = filename,
                .LineNumber = lineNumber,
                .MethodName = If(methodname, ""),
                .AdditionalInfo = If(additionalMsg, ""),
                .StackTrace = messageStackTrace,
                .Message = msg,
                .StoreID = 99,
                .EmployeeID = userID
            }
            log.Save()
        Catch e As Exception
            SaveLog(e)
        End Try
    End Sub


    Public Shared Sub SaveLog(msg As String, Optional level As LogLevel = LogLevel.Information)
        SaveLog(msg, "", level)
    End Sub


    Public Shared Sub SaveLog(msg As String, additionalMsg As String, Optional level As LogLevel = LogLevel.Information)
        Try
            Dim assemblyName As String = Assembly.GetExecutingAssembly().GetName().Name
            Dim stackTrace As StackTrace = New StackTrace()
            Dim stackFrame As StackFrame = stackTrace.GetFrame(1)
            Dim pagename As String = stackFrame.GetMethod().DeclaringType.Name
            Dim methodName As String = stackFrame.GetMethod.Name

            Dim userID As Integer = 0

            Dim log As EventLog = New EventLog With {
                        .LogDate = DateTime.Now,
                        .LogLevel = level,
                        .MachineName = Environment.MachineName,
                        .AppName = assemblyName,
                        .AppVersion = "",
                        .ViewName = pagename,
                        .LineNumber = 0,
                        .MethodName = methodName,
                        .AdditionalInfo = additionalMsg,
                        .StackTrace = stackTrace.ToString,
                        .Message = msg,
                        .StoreID = 99,
                        .EmployeeID = userID
                    }
            log.Save()
        Catch e As Exception
            SaveLog(e)
        End Try
    End Sub

End Class


Public Class BasePRODEntity
    Public Shared Event BeforeSave(ByRef entity As Object)
    Public Function Save(Optional empID As Integer = 0) As Object
        If empID = 0 Then
            RaiseEvent BeforeSave(Me)
        Else
            Dim updatedByProp As PropertyInfo = Me.GetType().GetProperty("UpdatedBy")
            If updatedByProp IsNot Nothing Then
                ' Set the "UpdatedBy" field based on your project-specific logic
                Dim currentUserID As Integer = empID
                updatedByProp.SetValue(Me, currentUserID)
            End If
        End If

        Try
            Using db As New ProdDB()

                Dim pkName As String = GetPrimaryKeyName()
                Dim pk As PropertyInfo = Me.GetType.GetProperty(pkName)
                Dim pkValue As Object = pk.GetValue(Me)

                Dim entityType As Type = Me.GetType()
                Dim entitySet As DbSet = db.Set(entityType)
                Dim existingRecord As Object = entitySet.Find(pkValue)

                If existingRecord IsNot Nothing Then
                    db.Entry(existingRecord).CurrentValues.SetValues(Me)
                Else
                    entitySet.Add(Me)
                End If

                'Dim msp As MSPayer = DirectCast(Me, VisitMSEntry).MSEntryPayments(0).MSPayer
                ''db.MSPayers.Attach(msp)
                'Dim state As EntityState = db.Entry(msp).State
                'db.Entry(msp).State = EntityState.Unchanged
                'state = db.Entry(msp).State
                db.SaveChanges()

                ' After SaveChanges, primary key value should be updated.
                pkValue = pk.GetValue(Me)

                ' Cast to Integer and return.
                ' Add appropriate error checking if casting might fail.
                Return pkValue

            End Using
        Catch ex As Exception
            SaveLog(ex, Me)
            Return Nothing
        End Try


    End Function
    Public Function Save(ParamArray childEntitiesToSetUnchanged As Object()) As Object
        Using db As New ProdDB()

            Dim pkName As String = GetPrimaryKeyName()
            Dim pk As PropertyInfo = Me.GetType.GetProperty(pkName)
            Dim pkValue As Object = pk.GetValue(Me)

            Dim entityType As Type = Me.GetType()
            Dim entitySet As DbSet = db.Set(entityType)
            Dim existingRecord As Object = entitySet.Find(pkValue)

            ' Attach and set the state of any child entities that are passed in with the method call
            For Each childEntity As Object In childEntitiesToSetUnchanged
                db.Entry(childEntity).State = EntityState.Unchanged
            Next

            If existingRecord IsNot Nothing Then
                db.Entry(existingRecord).CurrentValues.SetValues(Me)
            Else
                entitySet.Add(Me)
            End If

            db.SaveChanges()

            ' After SaveChanges, primary key value should be updated.
            pkValue = pk.GetValue(Me)

            ' Cast to Integer and return.
            ' Add appropriate error checking if casting might fail.
            Return pkValue

        End Using
    End Function


    Public Function Delete(Optional hardDelete As Boolean = False) As Boolean
        Using db As New ProdDB()
            Dim pkName As String = GetPrimaryKeyName()
            Dim pk As PropertyInfo = Me.GetType.GetProperty(pkName)
            Dim pkValue As Object = pk.GetValue(Me)
            Dim entityType As Type = Me.GetType
            Dim entitySet As DbSet = db.Set(entityType)
            Dim existingrecord As Object = entitySet.Find(pkValue)
            If existingrecord Is Nothing Then Return False

            If hardDelete Then
                entitySet.Remove(existingrecord)
                db.SaveChanges()
                Return True
            Else
                Dim inactiveProperty As PropertyInfo = entityType.GetProperty("Inactive")
                If inactiveProperty Is Nothing OrElse inactiveProperty.PropertyType IsNot GetType(Boolean) Then Return False
                inactiveProperty.SetValue(existingrecord, True)
                db.SaveChanges()
                Return True
            End If
            Return False
        End Using
    End Function

    Private Function GetPrimaryKeyName() As String
        Using db As New ProdDB()
            Dim objectContext As ObjectContext = DirectCast((CType(db, IObjectContextAdapter)).ObjectContext, ObjectContext)
            Dim entityname As String = ObjectContext.GetObjectType(Me.GetType).Name
            Dim entitySet As EntitySetBase = objectContext.MetadataWorkspace.GetEntityContainer(objectContext.DefaultContainerName, DataSpace.CSpace).EntitySets.First(Function(es) es.ElementType.Name = entityname)
            Dim primaryKeyMember As EdmMember = entitySet.ElementType.KeyMembers.FirstOrDefault()
            If primaryKeyMember Is Nothing Then Return ""
            Return primaryKeyMember.Name
        End Using
    End Function
End Class
