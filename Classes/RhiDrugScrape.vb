Imports System.Data.SqlClient
Imports System.Globalization
Imports System.Net
Imports System.Text.RegularExpressions
Imports ManCareGrindr.AspenChrome

Public Class RhiDrugScrape
    Private ReadOnly _progress As Action(Of String)

    Public Sub New(progress As Action(Of String))
        _progress = progress
    End Sub

    Public Function Run(ac As AspenChrome) As String
        If ac Is Nothing Then Return "No browser."
        ac.jsExecute(
            "var s=document.getElementById('BillingGroupCode');" &
            "if(s){s.value='PHARM';" &
            "if(window.jQuery){try{jQuery(s).selectpicker('val','PHARM');}catch(e){} jQuery(s).trigger('change');}" &
            "s.dispatchEvent(new Event('change',{bubbles:true}));}")
        Dim ctx = ReadContext(ac)
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim saved = 0
        Dim skipped = 0
        Dim found = 0
        For Each letter In "abcdefghijklmnopqrstuvwxyz"
            Report(letter.ToString().ToUpper() & "  " & saved.ToString())
            Dim body = "billingGroup=PHARM" &
                       "&description=" & letter &
                       "&clinicCode=" & Uri.EscapeDataString(ctx.Clinic) &
                       "&IsUserRCMS=true&IsShowOther=false&IsEquivalent=true" &
                       "&CurrencyCode=SGD&showUnitPrice=true" &
                       "&contractCode=" & Uri.EscapeDataString(ctx.Contract) &
                       "&healthPlanCode=" & Uri.EscapeDataString(ctx.Plan) &
                       "&serviceType=" & Uri.EscapeDataString(ctx.Service) &
                       "&visitType=" & Uri.EscapeDataString(ctx.VisitType) &
                       "&visitDate=" & Uri.EscapeDataString(ctx.VisitDate)
            Dim html = ac.FetchPost("https://rafflesone.rafflesmedical.com/ACBilling/TPA/OutpatientClaim/SearchClaimDetailItem", body)
            If html.IndexOf("An error has occurred", StringComparison.OrdinalIgnoreCase) >= 0 Then
                Return "SearchClaimDetailItem returned the site error page on letter " & letter.ToString().ToUpper() &
                       ". clinic=" & ctx.Clinic & " contract=" & ctx.Contract & " plan=" & ctx.Plan &
                       " service=" & ctx.Service & " visit=" & ctx.VisitDate
            End If
            For Each row In ReadRows(html)
                found += 1
                If Not seen.Add(row.ItemCode) Then
                    skipped += 1
                    Continue For
                End If
                If InsertNew(row, ctx) Then saved += 1 Else skipped += 1
            Next
        Next
        Return "Saved " & saved.ToString() & " new drugs. Skipped " & skipped.ToString() & " duplicates. Saw " & found.ToString() & " rows."
    End Function

    Private Sub Report(text As String)
        If _progress IsNot Nothing Then _progress(text)
    End Sub

    Private Class Context
        Public Clinic As String = "B260"
        Public Contract As String = "VEA#"
        Public Plan As String = "11F"
        Public Service As String = "GP"
        Public VisitType As String = "GP"
        Public VisitDate As String = Date.Today.ToString("dd/MM/yyyy")
    End Class

    Private Class DrugRow
        Public ItemCode As String
        Public Description As String
        Public Equivalent As String
        Public UnitPrice As Decimal?
        Public UOM As String
        Public BillingGroupCode As String
        Public BillingGroupDesc As String
        Public IsDescriptionEditable As Boolean
        Public IsPriceOverrideAllowed As Boolean
        Public IsDisabledUOM As Boolean
        Public IsGSTAbsorb As Boolean
    End Class

    Private Shared Function ReadContext(ac As AspenChrome) As Context
        Dim ctx As New Context()
        Dim raw = ""
        Try
            raw = Convert.ToString(ac.jsExecute(
                "function q(n){var m=location.search.match(new RegExp('[?&]'+n+'=([^&]*)')); return m?decodeURIComponent(m[1].replace(/\+/g,' ')):'';}" &
                "function v(id){var e=document.getElementById(id); return e&&e.value?e.value:'';}" &
                "var visit=q('SearchVisitDate');" &
                "if(/^\d{4}-\d{2}-\d{2}$/.test(visit)){var p=visit.split('-'); visit=p[2]+'/'+p[1]+'/'+p[0];}" &
                "return [q('selectedClinic'), v('ContractCode')||v('contractCode'), v('HealthPlanCode')||v('healthPlanCode'), q('serviceType')||v('ServiceType'), v('VisitType')||q('serviceType'), visit].join('|');"))
        Catch
        End Try
        Dim parts = If(raw, "").Split("|"c)
        If parts.Length >= 6 Then
            If parts(0) <> "" Then ctx.Clinic = parts(0)
            If parts(1) <> "" Then ctx.Contract = parts(1)
            If parts(2) <> "" Then ctx.Plan = parts(2)
            If parts(3) <> "" Then ctx.Service = parts(3)
            If parts(4) <> "" Then ctx.VisitType = parts(4)
            If parts(5) <> "" Then ctx.VisitDate = parts(5)
        End If
        Return ctx
    End Function

    Private Shared Function ReadRows(html As String) As List(Of DrugRow)
        Dim rows As New List(Of DrugRow)
        If String.IsNullOrEmpty(html) Then Return rows
        For Each tr As Match In Regex.Matches(html, "(?is)<tr\b.*?</tr>")
            Dim block = tr.Value
            Dim code = InputValue(block, "ItemCode")
            If code = "" Then Continue For
            Dim price As Decimal
            Dim priceText = InputValue(block, "ItemUnitPrice")
            Dim row As New DrugRow With {
                .ItemCode = code,
                .Description = InputValue(block, "Description"),
                .Equivalent = InputValue(block, "Equivalent"),
                .UOM = InputValue(block, "UOM"),
                .BillingGroupCode = If(InputValue(block, "BillingGroupCode"), "PHARM"),
                .BillingGroupDesc = InputValue(block, "BillingGroupDesc"),
                .IsDescriptionEditable = InputValue(block, "IsDescriptionEditable").Equals("True", StringComparison.OrdinalIgnoreCase),
                .IsPriceOverrideAllowed = InputValue(block, "IsPriceOverrideAllowed").Equals("True", StringComparison.OrdinalIgnoreCase),
                .IsDisabledUOM = InputValue(block, "IsDisabledUOM").Equals("True", StringComparison.OrdinalIgnoreCase),
                .IsGSTAbsorb = InputValue(block, "IsGSTAbsorb").Equals("True", StringComparison.OrdinalIgnoreCase)
            }
            If Decimal.TryParse(priceText, NumberStyles.Any, CultureInfo.InvariantCulture, price) Then row.UnitPrice = price
            rows.Add(row)
        Next
        Return rows
    End Function

    Private Shared Function InputValue(html As String, className As String) As String
        For Each m As Match In Regex.Matches(html, "(?is)<input\b[^>]*>")
            Dim tag = m.Value
            Dim hasClass = Regex.IsMatch(tag, "(?i)class\s*=\s*""[^""]*\b" & Regex.Escape(className) & "\b")
            If Not hasClass Then Continue For
            Dim value = Regex.Match(tag, "(?i)value\s*=\s*""([^""]*)""")
            If value.Success Then Return WebUtility.HtmlDecode(value.Groups(1).Value)
            Return ""
        Next
        Return ""
    End Function

    Private Shared Function InsertNew(row As DrugRow, ctx As Context) As Boolean
        Const sql =
            "IF NOT EXISTS (SELECT 1 FROM mnc.DrugRHI WHERE ItemCode=@code) " &
            "INSERT INTO mnc.DrugRHI (ItemCode, Description, Equivalent, UnitPrice, UOM, BillingGroupCode, BillingGroupDesc, IsDescriptionEditable, IsPriceOverrideAllowed, IsDisabledUOM, IsGSTAbsorb, ClinicCode, ContractCode, HealthPlanCode, ServiceType, CurrencyCode) " &
            "VALUES (@code, @descr, @equiv, @price, @uom, @group, @groupDesc, @edit, @over, @uomLock, @gst, @clinic, @contract, @plan, @service, @currency)"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@code", SqlDbType.NVarChar, 40).Value = row.ItemCode
                cm.Parameters.Add("@descr", SqlDbType.NVarChar, 200).Value = If(row.Description, "")
                cm.Parameters.Add("@equiv", SqlDbType.NVarChar, 200).Value = If(String.IsNullOrEmpty(row.Equivalent), CType(DBNull.Value, Object), row.Equivalent)
                Dim price = cm.Parameters.Add("@price", SqlDbType.Decimal)
                price.Precision = 18
                price.Scale = 4
                price.Value = If(row.UnitPrice.HasValue, CType(row.UnitPrice.Value, Object), DBNull.Value)
                cm.Parameters.Add("@uom", SqlDbType.NVarChar, 20).Value = If(String.IsNullOrEmpty(row.UOM), CType(DBNull.Value, Object), row.UOM)
                cm.Parameters.Add("@group", SqlDbType.NVarChar, 20).Value = If(row.BillingGroupCode, "PHARM")
                cm.Parameters.Add("@groupDesc", SqlDbType.NVarChar, 80).Value = If(String.IsNullOrEmpty(row.BillingGroupDesc), CType(DBNull.Value, Object), row.BillingGroupDesc)
                cm.Parameters.Add("@edit", SqlDbType.Bit).Value = row.IsDescriptionEditable
                cm.Parameters.Add("@over", SqlDbType.Bit).Value = row.IsPriceOverrideAllowed
                cm.Parameters.Add("@uomLock", SqlDbType.Bit).Value = row.IsDisabledUOM
                cm.Parameters.Add("@gst", SqlDbType.Bit).Value = row.IsGSTAbsorb
                cm.Parameters.Add("@clinic", SqlDbType.NVarChar, 20).Value = ctx.Clinic
                cm.Parameters.Add("@contract", SqlDbType.NVarChar, 40).Value = ctx.Contract
                cm.Parameters.Add("@plan", SqlDbType.NVarChar, 20).Value = ctx.Plan
                cm.Parameters.Add("@service", SqlDbType.NVarChar, 20).Value = ctx.Service
                cm.Parameters.Add("@currency", SqlDbType.NVarChar, 10).Value = "SGD"
                cn.Open()
                Return cm.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function
End Class
