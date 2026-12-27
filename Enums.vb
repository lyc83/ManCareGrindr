Namespace PRODEnums

    Public Enum TestType
        ART = 1
    End Enum

    Public Enum checkNRICResult
        NoDuplicates = 0
        DuplicateNRIC = 1
        EntryError = 9
    End Enum
    Public Enum PCLType
        PatientCareList = 1
        DRPDFS = 2
        HSGEnrolment = 3
    End Enum
    Public Enum SCHTaskIdentifier
        PWLeOrder = 1
        PWLeDespatch = 2
        RemotePrintPrescription = 60
        RemotePrintMC = 61
        RemotePrintVaccCert = 69
    End Enum
    Public Enum Alignment
        Left = 0
        Center = 5
        Right = 9
    End Enum
    Public Enum ItemSource
        Self = 0
        MOHSPA = 1
        ALPS = 2
    End Enum
    Public Enum PrinterType
        OPOS = 1
        A4 = 2
        A5 = 3
        SATO = 4
    End Enum

    Public Enum FilterCondition
        ' map similarities to System.Linq.Expressions.ExpressionType using the same enum int
        ' map dissimilar ones to integers >= 100
        Equal = 13
        Less = 20
        Greater = 15
        LessOrEqual = 21
        GreaterOrEqual = 16
        NotEqual = 35
        Contains = 100
        NotContains = 101
    End Enum

    Public Enum LogLevel
        Trace = 0
        Debug = 1
        Information = 2
        Warning = 3
        [Error] = 4
        Critical = 5
    End Enum
    Public Enum Copay
        None = 0
        Dollar = 1
        Percent = 2
    End Enum


    Public Enum MHCSelectPatientResult
        Fail = 0
        Success = 1
        ChangeScheme = 2
        FailHard = 9
    End Enum

    Public Enum ItemType
        Medication = 0
        Procedure = 5
        Investigation = 9
    End Enum


End Namespace
