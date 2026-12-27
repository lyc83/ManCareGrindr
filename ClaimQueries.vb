Imports System.Data.Entity
Imports System.Data.SqlClient

Public Class ClaimQueries

    Public Shared Function OnWorkerQueue(storeId As Integer, scheme As String, amountMissing As Boolean, notDone As Boolean, insurerPrefix As String, queueStores As IEnumerable(Of Integer)) As Boolean
        If Not amountMissing OrElse Not notDone Then Return False
        If queueStores Is Nothing OrElse Not queueStores.Contains(storeId) Then Return False
        If String.IsNullOrWhiteSpace(scheme) Then Return False
        If insurerPrefix = "03" Then Return scheme.StartsWith("03", StringComparison.OrdinalIgnoreCase)
        Return schemesMHC.Contains(scheme, StringComparer.OrdinalIgnoreCase)
    End Function

    Public Shared Function GetUnclaimedClaims(store As Store, login As ManagedCareLogin, month As Integer, year As Integer) As List(Of ManagedCareClaim)
        Dim dateFrom As Date = New Date(year, month, 1)
        Dim dateTo As Date = dateFrom.AddMonths(1)
        Using db As New ProdDB
            Return db.ManagedCareClaims.
                Include("Customer").
                Include("BatchVisitInvoice").
                Where(Function(x) x.Amount Is Nothing AndAlso
                    x.Scheme = login.ManagedCareNumber AndAlso
                    x.StoreID = store.ID AndAlso
                    x.VisitDate >= dateFrom AndAlso
                    x.VisitDate < dateTo).
                OrderBy(Function(x) x.VisitDate).ToList
        End Using
    End Function

    Public Shared Function GetClaims(sID As Integer, number As String, month As Integer, year As Integer, Optional unattemptedOnly As Boolean = True) As List(Of ManagedCareClaim)
        Dim dateFrom As Date = New Date(year, month, 1)
        Dim dateTo As Date = dateFrom.AddMonths(1)
        Using db As New ProdDB
            If unattemptedOnly Then
                Return db.ManagedCareClaims.
                    Include("Customer").
                    Include("BatchVisitInvoice").
                    Where(Function(x) x.Amount Is Nothing AndAlso
                        x.DoneBy Is Nothing AndAlso
                        x.Scheme = number AndAlso
                        x.StoreID = sID AndAlso
                        x.VisitDate >= dateFrom AndAlso
                        x.VisitDate < dateTo AndAlso
                        x.Inactive = False).
                    OrderBy(Function(x) x.VisitDate).ToList
            End If
            Return db.ManagedCareClaims.
                Include("Customer").
                Include("BatchVisitInvoice").
                Where(Function(x) x.Scheme = number AndAlso
                    x.StoreID = sID AndAlso
                    x.VisitDate >= dateFrom AndAlso
                    x.VisitDate < dateTo AndAlso
                    x.Inactive = False).
                OrderBy(Function(x) x.VisitDate).ToList
        End Using
    End Function

    Public Shared Function GetClaimsMissingTpaId(sID As Integer, number As String, month As Integer, year As Integer) As List(Of ManagedCareClaim)
        Dim dateFrom As Date = New Date(year, month, 1)
        Dim dateTo As Date = dateFrom.AddMonths(1)
        Using db As New ProdDB
            Return db.ManagedCareClaims.
                Include("Customer").
                Include("BatchVisitInvoice").
                Where(Function(x) x.Amount IsNot Nothing AndAlso
                    x.Scheme = number AndAlso
                    x.StoreID = sID AndAlso
                    x.VisitDate >= dateFrom AndAlso
                    x.VisitDate < dateTo AndAlso
                    x.Inactive = False AndAlso
                    x.DoneBy IsNot Nothing AndAlso
                    (x.TPAID = Nothing Or x.TPAID = "")).
                OrderBy(Function(x) x.VisitDate).ToList
        End Using
    End Function

    Public Shared Function GetClaimsAmountNoTpaId(sID As Integer, number As String, month As Integer, year As Integer) As List(Of ManagedCareClaim)
        Dim dateFrom As Date = New Date(year, month, 1)
        Dim dateTo As Date = dateFrom.AddMonths(1)
        Using db As New ProdDB
            Return db.ManagedCareClaims.
                Include("Customer").
                Include("BatchVisitInvoice").
                Where(Function(x) x.Amount IsNot Nothing AndAlso
                    x.Scheme = number AndAlso
                    x.StoreID = sID AndAlso
                    x.VisitDate >= dateFrom AndAlso
                    x.VisitDate < dateTo AndAlso
                    x.Inactive = False AndAlso
                    (x.TPAID = Nothing Or x.TPAID = "")).
                OrderBy(Function(x) x.VisitDate).ToList
        End Using
    End Function

    Public Shared Function GetOpenRhiClaims(storeId As Integer) As List(Of ManagedCareClaim)
        Dim fromDate As Date = New Date(2026, 11, 1)
        Using db As New ProdDB
            Return db.ManagedCareClaims.AsNoTracking().
                Where(Function(x) x.StoreID = storeId AndAlso
                    x.Scheme = "08B" AndAlso
                    x.Inactive = False AndAlso
                    x.DoneBy Is Nothing AndAlso
                    x.VisitDate >= fromDate AndAlso
                    (x.TPAID = Nothing OrElse x.TPAID = "")).
                OrderBy(Function(x) x.VisitDate).
                ToList()
        End Using
    End Function

    Public Shared Function GetQueueClaims(storeIds As IEnumerable(Of Integer), schemeNumbers As IEnumerable(Of String), month As Integer, year As Integer, ingestOnly As Boolean, selective As Boolean) As List(Of ManagedCareClaim)
        Dim ids = If(storeIds, Enumerable.Empty(Of Integer)()).Distinct().ToList()
        Dim schemes = If(schemeNumbers, Enumerable.Empty(Of String)()).Where(Function(s) Not String.IsNullOrWhiteSpace(s)).Distinct().ToList()
        If ids.Count = 0 OrElse schemes.Count = 0 Then Return New List(Of ManagedCareClaim)
        Dim dateFrom As Date = New Date(year, month, 1)
        Dim dateTo As Date = dateFrom.AddMonths(1)
        Using db As New ProdDB
            Dim q As IQueryable(Of ManagedCareClaim) = db.ManagedCareClaims.AsNoTracking().
                Where(Function(x) ids.Contains(x.StoreID) AndAlso
                    schemes.Contains(x.Scheme) AndAlso
                    x.VisitDate >= dateFrom AndAlso
                    x.VisitDate < dateTo AndAlso
                    x.Inactive = False)
            If selective Then
                q = q.Where(Function(x) x.Amount IsNot Nothing AndAlso (x.TPAID = Nothing OrElse x.TPAID = ""))
            ElseIf ingestOnly Then
                q = q.Where(Function(x) x.Amount IsNot Nothing AndAlso
                    x.DoneBy IsNot Nothing AndAlso
                    (x.TPAID = Nothing OrElse x.TPAID = ""))
            Else
                q = q.Where(Function(x) x.Amount Is Nothing AndAlso x.DoneBy Is Nothing)
            End If
            Return q.OrderBy(Function(x) x.VisitDate).ToList()
        End Using
    End Function

    Public Shared Function GetClaims(store As Store, login As ManagedCareLogin, month As Integer, year As Integer) As List(Of ManagedCareClaim)
        Return GetClaims(store.ID, login.ManagedCareNumber, month, year)
    End Function


    Public Shared Function GetUningestedClaims(store As Store, login As ManagedCareLogin, month As Integer, year As Integer) As List(Of ManagedCareClaim)
        Dim dateFrom As Date = New Date(year, month, 1)
        Dim dateTo As Date = dateFrom.AddMonths(1)
        Using db As New ProdDB
            Return db.ManagedCareClaims.
                Include("Customer").
                Include("BatchVisitInvoice").
                Include("BatchVisitInvoice.InvoiceItemEntries").
                Where(Function(x) x.Amount IsNot Nothing AndAlso x.Amount > 0 AndAlso
                    x.Scheme = login.ManagedCareNumber AndAlso
                    x.StoreID = store.ID AndAlso
                    x.VisitDate >= dateFrom AndAlso
                    x.VisitDate < dateTo).
                OrderBy(Function(x) x.VisitDate).ToList
        End Using
    End Function

End Class
