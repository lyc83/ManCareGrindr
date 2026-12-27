Public Class InvoiceItemEntry

    Public ReadOnly Property Item As Item
        Get
            Return items.FirstOrDefault(Function(x) x.ID = ItemID)
        End Get
    End Property
    Public ReadOnly Property ItemType As ItemType
        Get
            Return Item.ItemType
        End Get
    End Property

    Public ReadOnly Property DrugMHCMap As DrugMHCMap
        Get
            Return mhcDrugMap.FirstOrDefault(Function(x) x.ItemID = ItemID)
        End Get
    End Property

    Public ReadOnly Property ProcMHCMap As ProcedureMHCMap
        Get
            Return mhcProcMap.FirstOrDefault(Function(x) x.ItemID = ItemID)
        End Get
    End Property
    Public ReadOnly Property ConversionMHC As Decimal
        Get
            Select Case ItemType
                Case ItemType.Medication
                    If DrugMHCMap Is Nothing Then Return 1
                    Return DrugMHCMap.Conversion
                Case ItemType.Procedure
                    If ProcMHCMap Is Nothing Then Return 1
                    Return ProcMHCMap.Conversion
            End Select
            Return 1
        End Get
    End Property
    Public Function DrugMHC() As DrugMHC
        If DrugMHCMap Is Nothing Then Return Nothing
        Return DrugMHCMap.DrugMHC
    End Function
    Public Function ProcMHC() As ProcedureMHC
        If ProcMHCMap Is Nothing Then Return Nothing
        Return ProcMHCMap.ProcedureMHC
    End Function


    Public ReadOnly Property DrugFHNMap As DrugFHNMap
        Get
            Return fhnDrugMap.FirstOrDefault(Function(x) x.ItemID = ItemID)
        End Get
    End Property

    Public ReadOnly Property ProcFHNMap As ProcedureFHNMap
        Get
            Return fhnProcMap.FirstOrDefault(Function(x) x.ItemID = ItemID)
        End Get
    End Property

    Public ReadOnly Property ConversionFHN As Decimal
        Get
            Select Case ItemType
                Case ItemType.Medication
                    If DrugFHNMap Is Nothing Then Return 1
                    Return DrugFHNMap.Conversion
                Case ItemType.Procedure
                    If ProcFHNMap Is Nothing Then Return 1
                    Return ProcFHNMap.Conversion
            End Select
            Return 1
        End Get
    End Property
    Public Function DrugFHN() As DrugFHN
        If DrugFHNMap Is Nothing Then Return Nothing
        Return DrugFHNMap.DrugFHN
    End Function
    Public Function ProcFHN() As ProcedureFHN
        If ProcFHNMap Is Nothing Then Return Nothing
        Return ProcFHNMap.ProcedureFHN
    End Function


    Public Function CorpClaimable() As Boolean
        Dim vULID As Guid = BatchVisitInvoice.VisitULID
        Dim iieItemID As Integer = ItemID

        Using db As New ProdDB
            Dim vie As VisitItemEntry = db.VisitItemEntries.Where(Function(x) x.VisitULID = vULID And x.ItemID = iieItemID).FirstOrDefault
            If vie Is Nothing Then Return False
            Return vie.Corp
        End Using
    End Function

End Class
