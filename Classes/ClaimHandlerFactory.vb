Public Module ClaimHandlerFactory
    Private ReadOnly _handlers As New List(Of IClaimHandler) From {
        New MHCClaimHandler(),
        New FHNClaimHandler(),
        New RHIClaimHandler(),
        New PWSClaimHandler()
    }
    ' New AllianceClaimHandler(),
    ' New ParkwayShentonClaimHandler(),
    ' New IhpClaimHandler(),
    ' New AdeptClaimHandler()

    Public Function GetHandler(schemeNumber As String) As IClaimHandler
        If String.IsNullOrWhiteSpace(schemeNumber) Then Return Nothing
        Return _handlers.FirstOrDefault(Function(h) h.CanHandle(schemeNumber))
    End Function

    Public Function GetAllHandlers() As IEnumerable(Of IClaimHandler)
        Return _handlers
    End Function

    Public Function GetSchemePrefixes() As IEnumerable(Of String)
        Return _handlers.Select(Function(h) h.SchemePrefix).Distinct()
    End Function
End Module