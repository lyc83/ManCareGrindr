Imports System.Data.SqlClient
Imports System.Runtime.CompilerServices
Imports System.Data.OleDb
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports System.Security
Imports System.Reflection
Imports System.Management
Imports System.Runtime.InteropServices

Module Module21


    Public Function parseJsonString(jsonStr As String) As DataTable
        Dim dt As DataTable = CType(JsonConvert.DeserializeObject(jsonStr, (GetType(DataTable))), DataTable)
        Application.DoEvents()
        Return dt
    End Function

    Public Sub SaveActionLog(Message As String)
        Try
            Dim st As StackTrace = New StackTrace()
            Dim sf1 As StackFrame = st.GetFrame(1)
            Dim sf2 As StackFrame = st.GetFrame(2)
            Dim sf3 As StackFrame = st.GetFrame(3)
            Dim sf4 As StackFrame = st.GetFrame(4)


            Dim function1 As String = sf1.GetMethod().Name
            Dim function2 As String = sf2.GetMethod().Name
            Dim function3 As String = sf3.GetMethod().Name
            Dim function4 As String = sf4.GetMethod().Name

            Dim pagename As String = sf1.GetMethod().DeclaringType.Name

            Dim strStack As String = function1 & " < " & function2 & " < " & function3 & " < " & function4

            Dim strSQL As String = String.Empty
            Dim strDebug As String = String.Empty

            strSQL &= "INSERT INTO BIZ_ActionLog (EmployeeID, EmployeeName, LogDate, PageName, FunctionName, MessageEntry) "
            strSQL &= " VALUES (@EmpID, @EmpName, getdate(), @PageName, @FunctionName, @Message)"

            Using cnSQL As New SqlConnection(DBConnectionTM)
                Using cmSQL As New SqlCommand(strSQL, cnSQL)
                    cmSQL.Parameters.AddWithValue("@PageName", Environment.MachineName & " v" & " - " & pagename)
                    cmSQL.Parameters.AddWithValue("@FunctionName", strStack)
                    cmSQL.Parameters.AddWithValue("@Message", strDebug & Message)
                    cmSQL.Connection.Open()
                    cmSQL.ExecuteNonQuery()
                End Using
            End Using

        Catch ex As Exception
        Finally
        End Try

    End Sub

#Region "String Functions"

    Public Function secondIndexOf(str As String, searchfor As String) As Integer
        Dim idx As Integer = str.IndexOf(searchfor)
        Dim idx2 As Integer = str.IndexOf(searchfor, idx + 1)
        Return idx2
    End Function
    Public Function removeFirstWord(str As String) As String
        Dim idx As Integer = str.IndexOf(" ")
        Return str.Substring(idx + 1)
    End Function

    <Extension()>
    Public Function removeWord(str As String, wordCount As Integer, Optional fromBehind As Boolean = False) As String
        Dim words As String() = str.Split(" ")
        Dim output As String = ""
        If words.Length < wordCount Then Return ""

        Dim idxStart As Integer = If(fromBehind, 0, wordCount)
        Dim idxEnd As Integer = If(fromBehind, words.Length - 1 - wordCount, words.Length - 1)

        For i As Integer = idxStart To idxEnd
            output &= words(i) & " "
        Next

        Return output.Trim
    End Function
    <Extension()>
    Public Function getWord(str As String, wordIndex As Integer) As String
        Dim words As String() = str.Trim.Split(" ")
        If wordIndex + 1 > words.Length Then Return ""
        Return words(wordIndex)
    End Function
    <Extension()>
    Public Function getNthToLastWord(str As String, NthIndex As Integer) As String
        Dim words As String() = str.Trim.Split(" ")
        Dim count As Integer = words.Length
        If NthIndex > words.Length Then Return ""
        Return words(count - NthIndex)
    End Function
    Public Function getWordAfterPattern(str As String, pattern As String) As String
        Dim workingString As String = str.RemoveWhiteSpace
        Dim workingPattern As String = pattern.RemoveWhiteSpace
        Dim indexAfterPattern As Integer = workingString.IndexOf(workingPattern) + workingPattern.Length
        Dim stringChoppedAfterPattern As String = workingString.Substring(indexAfterPattern + 1)
        Return getWord(stringChoppedAfterPattern, 0)
    End Function
    Public Function getStringBetweenPatterns(str As String, pattern1 As String, pattern2 As String) As String
        Dim workingString As String = str.RemoveWhiteSpace
        Dim workingPattern1 As String = pattern1.RemoveWhiteSpace
        Dim workingPattern2 As String = pattern2.RemoveWhiteSpace
        Dim indexAfterPattern1 As Integer = workingString.IndexOf(workingPattern1) + workingPattern1.Length
        Dim stringChoppedAfterPattern1 As String = workingString.Substring(indexAfterPattern1 + 1)
        Dim indexBeforePattern2AfterPattern1 As Integer = stringChoppedAfterPattern1.IndexOf(workingPattern2) - 1
        Dim stringBetweenPatterns As String = stringChoppedAfterPattern1.Substring(0, indexBeforePattern2AfterPattern1)
        Return stringBetweenPatterns
    End Function

    <Extension()> Public Function RemoveWhiteSpace(str As String) As String
        Dim workingString As String
        workingString = str.Replace(vbTab, " ").Replace(vbCrLf, " ").Replace(vbCr, " ").Replace(vbLf, " ").Replace("<br>", " ").Trim
        For i As Integer = 0 To 4
            workingString = workingString.Replace("  ", " ")
        Next
        Return workingString.Trim
    End Function

    <Extension()> Public Sub Dump(str As String)
        Console.WriteLine(str)
    End Sub


    Public Function digestStringsToDictionary(keystring As String, valuestring As String, gluechar As String) As Dictionary(Of String, String)

        If keystring = "" Or valuestring = "" Then Return Nothing

        Dim keys As String() = keystring.Split(gluechar)
        Dim values As String() = valuestring.Split(gluechar)
        If keys.Length <> values.Length Then MsgBox("key <-> value count mismatch") : Return Nothing

        Dim dict As New Dictionary(Of String, String)
        For i As Integer = 0 To keys.Length - 1
            dict.Add(keys(i), values(i))
        Next

        Return dict

    End Function
    Public Function JoinStuff(glue As String, ParamArray elements() As String) As String
        Return JoinStuff(glue, True, elements)
    End Function

    Public Function JoinStuff(glue As String, noGlueIfBlank As Boolean, ParamArray elements() As String) As String
        Dim msgStr As String = ""
        If elements.Length = 0 Then Return ""
        For i As Integer = 0 To elements.Length - 1
            If noGlueIfBlank Then
                If elements(i) Is Nothing Then Continue For
                If elements(i).Trim = "" Then Continue For
            End If
            msgStr &= elements(i) & glue
        Next
        msgStr = msgStr.Substring(0, msgStr.Length - glue.Length)

        Return msgStr
    End Function

    Public Function StringsToBulletPoints(elements As String(), bulletpointpattern As String, Optional spacing As Integer = 0) As String
        Dim output As String = ""
        Dim counter As Integer = 0
        If elements.Length = 0 Then Return output

        For Each element As String In elements
            output &= bulletpointpattern & element & vbCrLf & StrDup(spacing, vbCrLf)
            counter += 1
        Next

        Return output
    End Function

    Public Function getRegexNric(nricString As String, nricMask As String) As String

        Dim patientID As String = nricString.Replace("*", " ")
        Dim nricSelMask As String = ""

        For i As Integer = 0 To MinOf({nricMask.Length, patientID.Length}) - 1
            nricSelMask &= If(nricMask(i) = "1", patientID(i), "_")
        Next

        If nricSelMask.Length < patientID.Length Then
            nricSelMask &= patientID.Substring(nricSelMask.Length)
        End If

        If nricSelMask.Contains("_") Then
            Dim maskStart As Integer = nricSelMask.IndexOf("_")
            Dim maskEnd As Integer = nricSelMask.LastIndexOf("_")
            Dim maskCount As Integer = maskEnd - maskStart + 1
            If maskStart > 1 Then
                Return nricSelMask.Substring(0, maskStart) & "\d{" & maskCount & "}" & nricSelMask.Substring(maskEnd + 1)
            Else
                maskCount -= 1
                Return "\w" & "\d{" & maskCount & "}" & nricSelMask.Substring(maskEnd + 1)
            End If
        Else
            Return nricSelMask
        End If

    End Function

    <Extension> Public Function ContainsAny(source As String, ParamArray values As String()) As Boolean
        For Each value As String In values
            If source.Contains(value) Then
                Return True
            End If
        Next
        Return False
    End Function


    <Extension()> Public Function ReplaceLineBreaks(strToParse As String, Optional replaceWith As String = " ") As String
        Dim result As String
        result = strToParse.Replace(vbCrLf, replaceWith).Replace(vbCr, replaceWith).Replace(vbLf, replaceWith)
        Return result
    End Function
    <Extension> Public Function RegexMatch(matchString As String, regexString As String) As Boolean
        Dim regex As Regex = New Regex(regexString)
        Dim match As Match = regex.Match(matchString)
        Return match.Success
    End Function
    <Extension> Public Function RegexFirstCapGrp(str As String, regexp As String) As String
        Dim result As String
        If regexp = "\\" Then Return Nothing
        result = Regex.Match(str, regexp).Groups(1).Value
        If result = "" Then
            Return Nothing
        Else
            Return result.Trim
        End If
    End Function

    <Extension> Public Function RegexReplace(inputString As String, regexp As String, replaceWith As String) As String
        Dim result As String
        If regexp = "" Then Return Nothing
        result = Regex.Replace(inputString, regexp, replaceWith)
        Return result
    End Function

    <Extension> Public Function TrimAll(str As String) As String
        '  This function removes all leading and trailing Whitespace, double (or more spacing) and punctuation from a string.
        Dim result As String = String.Empty
        For Each c As Char In str
            If Char.IsPunctuation(c) Or Char.IsSymbol(c) Then Continue For
            result &= c
        Next
        Return result.RemoveWhiteSpace
    End Function

    <Extension()> Public Function LikeNRICFIN(str As String) As Boolean
        '  Use this over ValidateNRIC when you want to allow some fuzziness when it comes to digit errors in NRIC
        '  but still want to return a True for all strings which "resemble" NRIC / FIN

        '  Test Length
        Dim l As Integer = str.Length
        If l <> 9 Then Return False

        '  Test NumMap
        Dim IDnumbermap As String = "011111110"
        For i As Integer = 0 To l - 1
            If Val(IDnumbermap(i)) = 1 AndAlso Not IsNumeric(str(i)) Then Return False
        Next

        '  Test First Character
        Dim cFirst As Char = str(0)
        Dim validIDprefix As String = "STGF"
        If Not validIDprefix.Contains(cFirst) Then Return False

        '  Test Last Character
        Dim cLast As Char = str(l - 1)
        Dim validIDsuffixST As String = "JZIHGFEDCBA"
        Dim validIDsuffixFG As String = "XWUIRQPNMLK"
        Select Case str(0)
            Case "S", "T"
                If Not validIDsuffixST.Contains(cLast) Then Return False
            Case "G", "F"
                If Not validIDsuffixFG.Contains(cLast) Then Return False
        End Select

        Return True

    End Function

    <Extension()> Public Function IndexOf(DictOfStuff As Dictionary(Of String, Integer), ThingYouWantIndexOf As Object) As Integer
        If Not DictOfStuff.Contains(ThingYouWantIndexOf) Then Return Nothing
        For index As Integer = 0 To DictOfStuff.ToList.Count - 1
            If DictOfStuff.ToList(index).Equals(ThingYouWantIndexOf) Then Return index
        Next
        Return Nothing
    End Function

    <Extension()> Public Function TitleCase(ByVal strText As String) As String
        Dim result As String = Nothing
        Dim objCulture As New System.Globalization.CultureInfo("en-US")
        Try
            result = objCulture.TextInfo.ToTitleCase(strText.ToLower)
        Catch ex As Exception
        End Try
        Return result
    End Function
    Public Function IsValidEmail(ByVal s As String) As Boolean
        Return Regex.IsMatch(s, "^([0-9a-zA-Z]([-\.\w]*[0-9a-zA-Z])*@([0-9a-zA-Z][-\w]*[0-9a-zA-Z]\.)+[a-zA-Z]{2,9})$")
    End Function

    <Extension()> Public Function Left(str As String, Optional length As Integer = 1) As String
        Return str.Substring(0, length)
    End Function

    <Extension()> Public Function Right(str As String, Optional length As Integer = 1) As String
        Return str.Substring(str.Length - length)
    End Function
    <Extension> Public Function IsValidSingaporeNRIC(str As String) As Boolean
        If str.Length > 0 AndAlso (str.Left = "S" Or str.Left = "T") And ValidateNRIC(str) Then
            Return True
        Else
            Return False
        End If
    End Function


    Public Function ValidateNRIC(NRIC As String) As Boolean
        Dim mapNRIC As String = "JZIHGFEDCBA"
        Dim mapFIN As String = "XWUTRQPNMLK"
        If Not NRIC.RegexMatch("^[STFGM]\d{7}[ABCDEFGHIJKLMNPQRTUWXZ]$") Then Return False

        Try
            Dim Total As Integer = 0
            Dim Letter As String = ""
            Total += Integer.Parse(NRIC(1)) * 2
            Total += Integer.Parse(NRIC(2)) * 7
            Total += Integer.Parse(NRIC(3)) * 6
            Total += Integer.Parse(NRIC(4)) * 5
            Total += Integer.Parse(NRIC(5)) * 4
            Total += Integer.Parse(NRIC(6)) * 3
            Total += Integer.Parse(NRIC(7)) * 2

            Select Case NRIC(0)
                Case "T", "G" : Total += 4
                Case "M" : Total += 3
            End Select

            If NRIC(0) = "S" Or NRIC(0) = "T" Then Letter = mapNRIC(Total Mod 11)
            If NRIC(0) = "F" Or NRIC(0) = "G" Or NRIC(0) = "M" Then Letter = mapFIN(Total Mod 11)
            Return (NRIC(8) = Letter)

        Catch ex As Exception
            Return False
        End Try
    End Function

    <Extension> Public Function IsOneOf(strToCheck As String, ParamArray strsCheck As String()) As Boolean
        For Each strCheck As String In strsCheck
            If strToCheck.ToUpper = strCheck.ToUpper Then Return True
        Next
        Return False
    End Function

    <Extension> Public Function IsOneOf(ObjectToCheck As Object, ParamArray ObjsToCheck As Object()) As Boolean
        For Each Obj As String In ObjsToCheck
            If ObjectToCheck = Obj Then Return True
        Next
        Return False
    End Function




    <Extension> Public Sub CRAppend(strStart As String, strToAppend As String)
        strStart &= vbCrLf
        strStart &= strToAppend
    End Sub

    <Extension> Public Function ToSQLStr(str As String) As String
        Return "'" & str.ToString.Replace("'", "''") & "'"
    End Function

    <Extension> Public Function ToSQLDate(DT As DateTime) As String
        Return "'" & Format(DT, "yyyy-MM-dd HH:mm:ss") & "'"
    End Function

#End Region

#Region "DateTime Functions"
    Public Function earliestDate(datetimes As DateTime()) As DateTime
        Dim result As DateTime = DateTime.MaxValue
        For Each dt As DateTime In datetimes
            If dt < result Then result = dt
        Next
        Return result
    End Function
    Public Function latestDate(datetimes As DateTime()) As DateTime
        Dim result As DateTime = DateTime.MinValue
        For Each dt As DateTime In datetimes
            If dt > result Then result = dt
        Next
        Return result
    End Function

    Public Function BirthDateToAgeString(birthdate As DateTime) As String
        If birthdate = DateTime.MinValue Then Return ""
        If DateTime.Now <= birthdate Then Return "Invalid DOB"

        Dim Span As TimeSpan = DateTime.Now - birthdate
        Dim Age As DateTime = DateTime.MinValue + Span
        Dim Yrs As Integer = Age.Year - 1
        Dim Mth As Integer = Age.Month - 1
        Dim Day As Integer = Age.Day - 1
        Dim strD As String = " day" & If(Day > 1, "s", "")
        Dim strM As String = " mth" & If(Mth > 1, "s", "")

        Select Case Yrs
            Case Is < 1 : Return strM & " " & strD
            Case Is < 2 : Return Yrs & " year " & strM
            Case Is < 18 : Return Yrs & " years " & strM
            Case Is > 150 : Return "Invalid Age"
            Case Else : Return Yrs & " years"
        End Select
    End Function

#End Region

#Region "Math Functions"
    <Extension()> Public Function RoundUpCent(amountMoney As Decimal) As Decimal
        Return Math.Ceiling(amountMoney * 100) / 100
    End Function
    <Extension()> Public Function RoundDownCent(amountMoney As Decimal) As Decimal
        Return Math.Floor(amountMoney * 100) / 100
    End Function
    <Extension()> Public Function RoundOffCent(amountMoney As Decimal) As Decimal
        Return Math.Round(amountMoney, 2)
    End Function
    <Extension> Public Function Max(enumIn As System.Enum) As Integer
        Dim enumInts As Integer() = CType([Enum].GetValues(enumIn.GetType), Integer())
        Return enumInts.Max
    End Function
    Public Enum NumberRoundingMethod
        DoNotRound = -1
        RoundDown = 0
        RoundUp = 1
        RoundOff = 2
    End Enum

    Public Function MaxOf(ParamArray values() As Decimal) As Decimal
        Dim result As Decimal = values(0)
        Dim elem As Integer = values.Length
        If elem = 1 Then Return result
        For i As Integer = 1 To values.Length - 1
            If result < values(i) Then result = values(i)
        Next
        Return result
    End Function


    Public Function MinOf(ParamArray values() As Decimal) As Decimal
        Dim result As Decimal = values(0)
        Dim elem As Integer = values.Length
        If elem = 1 Then Return result
        For i As Integer = 1 To values.Length - 1
            If result > values(i) Then result = values(i)
        Next
        Return result
    End Function


    Public Function WeightedAverageAmount(Weight As Decimal, totalWeightToDistributeOver As Decimal, totalAmountToDistribute As Decimal, Optional nrs As NumberRoundingMethod = NumberRoundingMethod.DoNotRound) As Decimal
        Dim unitAmountPerWeighting As Decimal = totalAmountToDistribute / totalWeightToDistributeOver
        Dim actualAmount As Decimal = Weight * unitAmountPerWeighting
        Select Case nrs
            Case NumberRoundingMethod.DoNotRound
                Return actualAmount
            Case NumberRoundingMethod.RoundOff
                Return actualAmount.RoundOffCent
            Case NumberRoundingMethod.RoundUp
                Return actualAmount.RoundUpCent
            Case NumberRoundingMethod.RoundDown
                Return actualAmount.RoundDownCent
        End Select
        Return actualAmount
    End Function

#End Region

#Region "FormControl Functions"
    <Extension()> Public Function VisHeight(ctl As Control) As Integer
        If ctl.Visible Then Return ctl.Height Else Return 0
    End Function
    <Extension()> Public Function VisWidth(ctl As Control) As Integer
        If ctl.Visible Then Return ctl.Width Else Return 0
    End Function
#End Region

#Region "SendKeys"
    Public Sub skPause()
        Dim delay As Integer = 20
        Threading.Thread.Sleep(delay)
    End Sub
    Public Sub skSelectAll()
        skPause()
        My.Computer.Keyboard.SendKeys("^(a)")
    End Sub
    Public Sub skCopy()
        skPause()
        My.Computer.Keyboard.SendKeys("^(c)")
    End Sub
    Public Sub skUnselectAll()
        skPause()
        My.Computer.Keyboard.SendKeys("^+{Home}")
    End Sub
    Public Sub skTab(Optional count As Integer = 1, Optional shift As Boolean = False)
        skPause()
        Dim strSend As String = ""
        strSend &= IIf(shift, "+{", "{")
        strSend &= "TAB"
        strSend &= IIf(count > 1, " " & count, "")
        strSend &= "}"
        My.Computer.Keyboard.SendKeys(strSend, True)
    End Sub
    Public Sub skEnter(Optional count As Integer = 1, Optional shift As Boolean = False)
        skPause()
        Dim strSend As String = ""
        strSend &= IIf(shift, "+{", "{")
        strSend &= "ENTER"
        strSend &= IIf(count > 1, " " & count, "")
        strSend &= "}"
        My.Computer.Keyboard.SendKeys(strSend, True)
    End Sub
    Public Sub skRight(Optional count As Integer = 1, Optional shift As Boolean = False)
        skPause()
        Dim strSend As String = ""
        strSend &= IIf(shift, "+{", "{")
        strSend &= "RIGHT"
        strSend &= IIf(count > 1, " " & count, "")
        strSend &= "}"
        My.Computer.Keyboard.SendKeys(strSend, True)
    End Sub
    Public Sub skLeft(Optional count As Integer = 1, Optional shift As Boolean = False)
        skPause()
        Dim strSend As String = ""
        strSend &= IIf(shift, "+{", "{")
        strSend &= "LEFT"
        strSend &= IIf(count > 1, " " & count, "")
        strSend &= "}"
        My.Computer.Keyboard.SendKeys(strSend, True)
    End Sub
    Public Sub skSpace(Optional count As Integer = 1, Optional shift As Boolean = False)
        skPause()
        Dim strSend As String = " "
        My.Computer.Keyboard.SendKeys(strSend, True)
    End Sub
    Public Sub enterAsPaste(str As String)
        Clipboard.Clear()
        Clipboard.SetText(str)
        skPause()
        My.Computer.Keyboard.SendKeys("^(v)", True)
    End Sub
#End Region

#Region "XLS & PDF Functions"



    Public Function XlsxSingleSheetToDataTable(ByVal filepath As String, Optional IMEX As Integer = 0) As DataTable
        Dim conn As New OleDbConnection("Provider=Microsoft.ACE.OLEDB.12.0;Data Source='" & filepath &
                                            "';Extended Properties='Excel 12.0;HDR=NO;IMEX=" & IMEX.ToString & "'")
        Dim dt As New DataTable
        Dim schema As DataTable
        Dim sheetName As String

        Try
            conn.Open()
            schema = conn.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, Nothing)
            sheetName = "[" & schema.Rows(0)("TABLE_NAME") & "]"

            Dim da As New OleDbDataAdapter("SELECT * FROM " & sheetName, conn)
            da.Fill(dt)
            conn.Close()
        Catch ex As Exception
            Return Nothing
        End Try

        Return dt

    End Function

    Private _needReturnValue As Boolean
    Private _needreturnTable As Boolean
    Public Property ProcedureName As String
    Public Property TimeOutDuration As Integer
    Public Property KeyValuePairs As New List(Of KeyValuePair(Of String, Object))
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

    Private Sub addReturnParamToSQLCmd(cm As SqlCommand)
        cm.Parameters.Add("@return_value", SqlDbType.BigInt)
        cm.Parameters("@return_value").Direction = ParameterDirection.Output
    End Sub
    Public Function Execute() As Object
        Try
            Dim cn As New SqlConnection(DBConnectionTM)
            Dim cm As New SqlCommand(ProcedureName, cn)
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
        Catch ex As Exception
            MsgBox(ex.Message)
            SaveActionLog(ex.Message)
            Return Nothing
        End Try
    End Function

#End Region


#Region "ClickDrag"
    Private Const WM_NCLBUTTONDOWN As Integer = &HA1
    Private Const HT_CAPTION As Integer = &H2
    Private Declare Function ReleaseCapture Lib "user32" () As Integer
    Private Declare Function SendMessage Lib "user32" Alias "SendMessageW" (ByVal hWnd As IntPtr, ByVal Msg As Integer, ByVal wParam As Integer, ByVal lParam As Integer) As IntPtr
    Public Sub ClickDragHandler(ByVal sender As Object, ByVal e As System.Windows.Forms.MouseEventArgs)
        Dim f As Form = CType(sender, Control).FindForm
        Dim handle As IntPtr = f.Handle
        If e.Button = Windows.Forms.MouseButtons.Left Then
            ReleaseCapture()
            SendMessage(handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0)
        End If
    End Sub
    Public Sub AddClickDragHandler(ParamArray cons As Control())
        For Each con As Control In cons
            AddHandler con.MouseDown, AddressOf ClickDragHandler
        Next
    End Sub
#End Region


#Region "FormBorders"
    Public formBorders As New List(Of Panel)

    <Extension>
    Public Sub DrawBorders(ByRef form As System.Windows.Forms.Form)
        form.DrawBorders(2, Color.Black)
    End Sub
    <Extension>
    Public Sub DrawBorders(ByRef form As System.Windows.Forms.Form, lineweight As Integer, linecolor As Color)

        For Each line As Panel In formBorders
            form.Controls.Remove(line)
        Next

        formBorders = New List(Of Panel)

        Dim lw As Integer = lineweight
        Dim fH As Integer = form.Height
        Dim fW As Integer = form.Width

        formBorders.Add(New Panel With {.Size = New Size(lw, fH), .Location = New Point(0, 0), .BackColor = linecolor})
        formBorders.Add(New Panel With {.Size = New Size(lw, fH), .Location = New Point(fW - lw, 0), .BackColor = linecolor})
        formBorders.Add(New Panel With {.Size = New Size(fW, lw), .Location = New Point(0, 0), .BackColor = linecolor})
        formBorders.Add(New Panel With {.Size = New Size(fW, lw), .Location = New Point(0, fH - lw), .BackColor = linecolor})

        For Each line As Panel In formBorders
            form.Controls.Add(line)
            line.BringToFront()
        Next
    End Sub
#End Region


    Public Sub KillAllChromeDriver()
        Dim chromeDriverProcesses As Process() = Process.GetProcessesByName("chromedriver")
        Parallel.ForEach(chromeDriverProcesses, Sub(cdp)
                                                    Try
                                                        cdp.Kill()
                                                    Catch ex As Exception
                                                    End Try
                                                End Sub)
    End Sub

    Public Sub KillAllChromeWithAutomation()
        Dim chromeProcesses As Process() = Process.GetProcessesByName("chrome")
        Parallel.ForEach(chromeProcesses, Sub(cp)
                                              Try
                                                  Dim commandLine As String = GetCommandLine(cp.Id)
                                                  If commandLine Is Nothing Then Return
                                                  If commandLine.Contains("automation") Then cp.Kill()
                                              Catch ex As Exception
                                              End Try
                                          End Sub)
    End Sub

    Function GetCommandLine(processId As Integer) As String
        ' Get the command line of a process using WMI
        Dim searcher As New ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {processId}")
        Dim results As ManagementObjectCollection = searcher.Get()

        For Each result As ManagementObject In results
            Try
                If result Is Nothing Then Continue For
                Dim cmdLine As String = result("CommandLine")
                If cmdLine IsNot Nothing Then Return cmdLine
            Catch ex As Exception
            End Try
        Next

        Return String.Empty
    End Function

    Public colBtnHighlight As Color = Color.Yellow
    Public colBtnNormal As Color = Color.Transparent

    Public Function ObjectToJSON(obj As Object) As String
        Return JsonConvert.SerializeObject(obj, Formatting.Indented)
    End Function
    <Extension>
    Public Function NewButton(cont As Control, txt As String, tag As String, origin As Point, xloc As Integer, yloc As Integer, width As Integer, height As Integer, margin As Integer, font As Font) As Button
        Dim btn As New Button With {
            .Size = New Drawing.Size(width, height),
            .Location = origin + New Point((width + margin) * xloc, (height + margin) * yloc),
            .Font = font,
            .FlatStyle = FlatStyle.Popup,
            .Text = txt,
            .Tag = tag
        }
        cont.Controls.Add(btn)
        Return btn
    End Function
    <Extension>
    Public Sub MapTo(ByVal row As DataRow, ByRef obj As Object)
        Dim objType As Type = obj.GetType()
        For Each prop As PropertyInfo In objType.GetProperties()
            If prop.CanWrite Then ' Check if the property is writeable
                Try
                    If row.Table.Columns(prop.Name) Is Nothing Then Continue For
                    Dim value = row(prop.Name)
                    If Not IsDBNull(value) Then prop.SetValue(obj, value)
                Catch ex As Exception
                End Try
            End If
        Next
    End Sub

End Module
