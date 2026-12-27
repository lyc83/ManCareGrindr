Public Enum SearchType
    NRIC = 0
    MemberID = 1
    Name = 2
End Enum

Public Enum SelectPatientResult
    Success = 1
    Fail = 0
    ChangeScheme = 2
    FailHard = 9
    Unsupported = -1
End Enum

Public Enum ClaimResult
    Success = 1
    PartialSuccess = 2
    Failed = 0
    Stopped = 3
    Skipped = -1
    UnsupportedScheme = -2
    NeedsManualReview = 9
End Enum
