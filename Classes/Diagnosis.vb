Public Class Diagnosis
    Public Property ID As Integer
    Public Property StoreID As Integer
    Public Property AppointmentID As Integer
    Public Property DiagnosisType As String
    Public Property DiagnosisID As Integer
    Public Property DiagnosisCode As String
    Public Property DiagnosisDescription As String
    Public Property ComplicationID As Integer
    Public Property ComplicationCode As String
    Public Property ComplicationDescription As String
    Public Function ManagedCareStringDisplay() As String
        Return $"{DiagnosisCode}-{DiagnosisDescription})"
    End Function

    Public Function DiagnosisMHC() As DiagnosisMHC
        Dim map As DiagnosisMHCMap = mhcDiagMap.FirstOrDefault(Function(x) x.DiagCode = DiagnosisCode)
        If map Is Nothing Then Return Nothing
        Return map.DiagnosisMHC
    End Function
    Public Function DiagnosisFHN() As DiagnosisFHN
        Dim map As DiagnosisFHNMap = fhnDiagMap.FirstOrDefault(Function(x) x.DiagCode = DiagnosisCode)
        If map Is Nothing Then Return Nothing
        Return map.DiagnosisFHN
    End Function


End Class



Public Class VisitDiagnosis

    Private _diagInfo As REF_Diagnosis
    Public ReadOnly Property DiagInfo As REF_Diagnosis
        Get
            If _diagInfo Is Nothing Then _diagInfo = GetFirst(Of REF_Diagnosis)(DiagnosisID)
            Return _diagInfo
        End Get
    End Property

    Public ReadOnly Property DiagCode As String
        Get
            Return DiagInfo.Code
        End Get
    End Property

    Public Function DiagnosisMHC() As DiagnosisMHC
        Dim map As DiagnosisMHCMap = mhcDiagMap.FirstOrDefault(Function(x) x.DiagCode = DiagCode)
        If map Is Nothing Then Return Nothing
        Return map.DiagnosisMHC
    End Function
    Public Function DiagnosisFHN() As DiagnosisFHN
        Dim map As DiagnosisFHNMap = fhnDiagMap.FirstOrDefault(Function(x) x.DiagCode = DiagCode)
        If map Is Nothing Then Return Nothing
        Return map.DiagnosisFHN
    End Function


End Class
