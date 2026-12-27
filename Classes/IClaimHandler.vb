



Public Class ClaimResultDetail
    Public Property Result As ClaimResult
    Public Property Message As String
    Public Property VisitId As String
    Public Property Problems As List(Of String)
End Class



Public Interface IClaimHandler
    ReadOnly Property SchemePrefix As String
    Function CanHandle(schemeNumber As String) As Boolean

    Function Login(ac As AspenChrome, loginInfo As ManagedCareLogin) As Boolean
    Function SelectPatient(ac As AspenChrome, claim As ManagedCareClaim) As SelectPatientResult
    Function FillClaim(ac As AspenChrome, claim As ManagedCareClaim) As ClaimResult
    Function IngestVisitId(ac As AspenChrome, claim As ManagedCareClaim) As Boolean
End Interface
