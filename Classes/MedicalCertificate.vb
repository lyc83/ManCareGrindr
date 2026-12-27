Public Class MedicalCertificate
    Public Property ID As Integer
    Public Property UID As Guid
    Public Property HQID As Integer
    Public Property StoreID As Integer
    Public Property LastUpdated As DateTime
    Public Property LastHQSync As DateTime?
    Public Property IsUpdating As Boolean
    Public Property Inactive As Boolean
    Public Property CustomerID As Integer
    Public Property EmployeeID As Integer
    Public Property CertificateDate As DateTime
    Public Property Period As String
    Public Property DateStart As DateTime
    Public Property Type As String
    Public Property DateEnd As DateTime?
    Public Property Remarks As String
    Public Property SignatureID As Integer
    Public Property AppointmentID As Integer
    Public Property IsA1 As Boolean
    Public Property IsCourt As Boolean
    Public Property AIDCustomer As Guid
    Public Property ActiveFrom As DateTime
    Public Property ActiveTill As DateTime?
    Public Property IsRekeyed As Boolean
    Public Property CustomerULID As Guid?

    Public Function ManagedCareStringDisplay() As String
        Return $"{Period}d{NL}[{DateStart.ToString("ddMMM")}]"
    End Function

End Class
