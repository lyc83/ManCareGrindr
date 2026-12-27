Imports System.Data.SqlClient
Imports ManCareGrindr.AspenChrome
Imports Newtonsoft.Json.Linq
Imports OpenQA.Selenium
Imports OpenQA.Selenium.Chrome

Public Class PwsDrugScrape
    Public Const ClaimUrl As String = "https://gpos.o2ixchange.com/gpos/claim/edit/4600614"
    Private Const PriceUrl As String = "https://www.parkwaydigihealth.com/o2/api/claim-payment/lookup-service-items/prices"
    Private Const ListUrl As String = "https://www.parkwaydigihealth.com/o2/api/partner-setup/5530/service-item-company"
    Private Const DiagnosisUrl As String = "https://www.parkwaydigihealth.com/o2/api/mdm/diagnosis/exclude-in-list"
    Private Const PartnerId As Integer = 5530
    Private ReadOnly _progress As Action(Of String)

    Public Sub New(progress As Action(Of String))
        _progress = progress
    End Sub

    Public Function RunAll(ac As AspenChrome) As String
        If ac Is Nothing Then Return "No browser."
        If Not OpenDraftClaim(ac) Then Return "Did not open the drafted claim."
        Dim done As New List(Of String)
        Dim drugs = PullItems(ac, "drugs", ListUrl & "?size=9999&page={page}&sort=drugName,asc&status=ACT", "D", "mnc.DrugPWS")
        If drugs.ErrorText <> "" Then Return JoinDone(done, drugs.ErrorText)
        done.Add(drugs.Summary)
        Dim drugPrices = PriceCatalogue(ac, "D", "mnc.DrugPWS", "PWSPrice", False)
        If Not drugPrices.StartsWith("Priced ") Then Return JoinDone(done, drugPrices)
        done.Add(drugPrices)
        Dim injections = PullItems(ac, "injections", ListUrl & "?size=9999&page={page}&sort=injectionName,asc&sort=description,asc", "I", "mnc.InjectionPWS")
        If injections.ErrorText <> "" Then Return JoinDone(done, injections.ErrorText)
        done.Add(injections.Summary)
        Dim injectionPrices = PriceCatalogue(ac, "I", "mnc.InjectionPWS", "PWSPriceInj", False)
        If Not injectionPrices.StartsWith("Priced ") Then Return JoinDone(done, injectionPrices)
        done.Add(injectionPrices)
        EnsureProcedureTable()
        EnsureDropdownTable()
        Dim procedures = PullProcedures(ac)
        If procedures.ErrorText <> "" Then Return JoinDone(done, procedures.ErrorText)
        done.Add(procedures.Summary)
        Dim procedurePrices = PriceCatalogue(ac, "P", "mnc.ProcedurePWS", "PWSPriceProc", False)
        If Not procedurePrices.StartsWith("Priced ") Then Return JoinDone(done, procedurePrices)
        done.Add(procedurePrices)
        Dim dropdown = PullDropdownProcedures(ac)
        If dropdown.ErrorText <> "" Then Return JoinDone(done, dropdown.ErrorText)
        done.Add(dropdown.Summary)
        Dim dropdownPrices = PriceCatalogue(ac, "P", "mnc.ProcedureDDPWS", "PWSPriceProcDd", False)
        If Not dropdownPrices.StartsWith("Priced ") Then Return JoinDone(done, dropdownPrices)
        done.Add(dropdownPrices)
        Dim diagnoses = PullDiagnoses(ac)
        If diagnoses.ErrorText <> "" Then Return JoinDone(done, diagnoses.ErrorText)
        done.Add(diagnoses.Summary)
        Return String.Join(" ", done)
    End Function

    Public Function RunProcedures(ac As AspenChrome) As String
        If ac Is Nothing Then Return "No browser."
        EnsureProcedureTable()
        EnsureDropdownTable()
        If Not OpenDraftClaim(ac) Then Return "Did not open the drafted claim."
        Dim done As New List(Of String)
        Dim list = PullProcedures(ac)
        If list.ErrorText <> "" Then Return list.ErrorText
        done.Add(list.Summary)
        Dim dropdown = PullDropdownProcedures(ac)
        If dropdown.ErrorText <> "" Then Return JoinDone(done, dropdown.ErrorText)
        done.Add(dropdown.Summary)
        Dim prices = PriceCatalogue(ac, "P", "mnc.ProcedurePWS", "PWSPriceProc", False)
        If Not prices.StartsWith("Priced ") Then Return JoinDone(done, prices)
        done.Add(prices)
        Dim dropdownPrices = PriceCatalogue(ac, "P", "mnc.ProcedureDDPWS", "PWSPriceProcDd", False)
        If Not dropdownPrices.StartsWith("Priced ") Then Return JoinDone(done, dropdownPrices)
        done.Add(dropdownPrices)
        Return String.Join(" ", done)
    End Function

    Private Function PullDropdownProcedures(ac As AspenChrome) As PullResult
        Dim saved = 0
        Dim skipped = 0
        Dim seen As New HashSet(Of Integer)
        Dim page = 0
        Dim total = 0
        Dim urlPattern = ListUrl & "?page={page}&size=2147483647"
        Do
            Report("dropdown page " & (page + 1).ToString())
            Dim raw = Post(ac, urlPattern.Replace("{page}", page.ToString()), "P", "IHP")
            Dim parsed = ReadPage(raw, "dropdown")
            If parsed.ErrorText <> "" Then Return New PullResult With {.ErrorText = parsed.ErrorText}
            total = parsed.Total
            If parsed.Rows Is Nothing OrElse parsed.Rows.Count = 0 Then Exit Do
            For Each item As JObject In parsed.Rows
                Dim no = item.Value(Of Integer?)("serviceItemNo").GetValueOrDefault()
                If no = 0 OrElse Not seen.Add(no) Then
                    skipped += 1
                    Continue For
                End If
                If UpsertProcedure(item, no, "mnc.ProcedureDDPWS") Then saved += 1 Else skipped += 1
            Next
            page += 1
            If seen.Count >= total OrElse page > 5 Then Exit Do
        Loop
        Return New PullResult With {.Summary = "Saved " & saved.ToString() & " dropdown procedures of " & total.ToString() & "."}
    End Function

    Private Function PullProcedures(ac As AspenChrome) As PullResult
        Dim saved = 0
        Dim skipped = 0
        Dim seen As New HashSet(Of Integer)
        Dim page = 0
        Dim total = 0
        Dim urlPattern = ListUrl & "?size=100&page={page}&sort=procedureName,asc"
        Do
            Report("procedures page " & (page + 1).ToString())
            Dim raw = Post(ac, urlPattern.Replace("{page}", page.ToString()), "P", "OHP")
            Dim parsed = ReadPage(raw, "procedures")
            If parsed.ErrorText <> "" Then Return New PullResult With {.ErrorText = parsed.ErrorText}
            total = parsed.Total
            If parsed.Rows Is Nothing OrElse parsed.Rows.Count = 0 Then Exit Do
            For Each item As JObject In parsed.Rows
                Dim no = item.Value(Of Integer?)("serviceItemNo").GetValueOrDefault()
                If no = 0 OrElse Not seen.Add(no) Then
                    skipped += 1
                    Continue For
                End If
                If UpsertProcedure(item, no, "mnc.ProcedurePWS") Then saved += 1 Else skipped += 1
            Next
            page += 1
            If seen.Count >= total OrElse page > 30 Then Exit Do
        Loop
        Return New PullResult With {.Summary = "Saved " & saved.ToString() & " procedures of " & total.ToString() & "."}
    End Function

    Private Shared Sub EnsureProcedureTable()
        Const sql =
            "IF OBJECT_ID('mnc.ProcedurePWS','U') IS NULL " &
            "CREATE TABLE mnc.ProcedurePWS (" &
            "Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProcedurePWS PRIMARY KEY," &
            "ServiceItemNo int NOT NULL CONSTRAINT UQ_ProcedurePWS_ServiceItemNo UNIQUE," &
            "ServiceItemName nvarchar(300) NOT NULL," &
            "ServiceItemDescription nvarchar(1000) NULL," &
            "ServiceItemTypeNo int NULL," &
            "ServiceItemTypeName nvarchar(120) NULL," &
            "MultipleUomFlag bit NOT NULL CONSTRAINT DF_ProcedurePWS_Multi DEFAULT (0)," &
            "ContractType nvarchar(10) NULL," &
            "ApprovalRequiredFlag bit NULL," &
            "NameLangCs nvarchar(400) NULL," &
            "ExternalId nvarchar(400) NULL," &
            "PartnerId int NULL," &
            "ScrapedAt datetime2(0) NOT NULL CONSTRAINT DF_ProcedurePWS_ScrapedAt DEFAULT (SYSDATETIME())," &
            "ReimbursedPrice decimal(18,4) NULL," &
            "RetailPrice decimal(18,4) NULL," &
            "CurrencyNo int NULL," &
            "PriceType nvarchar(10) NULL," &
            "PriceVisitDate nvarchar(10) NULL," &
            "PriceScrapedAt datetime2(0) NULL)"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Shared Sub EnsureDropdownTable()
        Const sql =
            "IF OBJECT_ID('mnc.ProcedureDDPWS','U') IS NULL " &
            "CREATE TABLE mnc.ProcedureDDPWS (" &
            "Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProcedureDDPWS PRIMARY KEY," &
            "ServiceItemNo int NOT NULL CONSTRAINT UQ_ProcedureDDPWS_ServiceItemNo UNIQUE," &
            "ServiceItemName nvarchar(300) NOT NULL," &
            "ServiceItemDescription nvarchar(1000) NULL," &
            "ServiceItemTypeNo int NULL," &
            "ServiceItemTypeName nvarchar(120) NULL," &
            "MultipleUomFlag bit NOT NULL CONSTRAINT DF_ProcedureDDPWS_Multi DEFAULT (0)," &
            "ContractType nvarchar(10) NULL," &
            "ApprovalRequiredFlag bit NULL," &
            "NameLangCs nvarchar(400) NULL," &
            "ExternalId nvarchar(400) NULL," &
            "PartnerId int NULL," &
            "ScrapedAt datetime2(0) NOT NULL CONSTRAINT DF_ProcedureDDPWS_ScrapedAt DEFAULT (SYSDATETIME())," &
            "ReimbursedPrice decimal(18,4) NULL," &
            "RetailPrice decimal(18,4) NULL," &
            "CurrencyNo int NULL," &
            "PriceType nvarchar(10) NULL," &
            "PriceVisitDate nvarchar(10) NULL," &
            "PriceScrapedAt datetime2(0) NULL)"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Shared Function UpsertProcedure(item As JObject, no As Integer, tableName As String) As Boolean
        If tableName <> "mnc.ProcedurePWS" AndAlso tableName <> "mnc.ProcedureDDPWS" Then Return False
        Dim sql =
            "IF EXISTS (SELECT 1 FROM " & tableName & " WHERE ServiceItemNo=@no) " &
            "UPDATE " & tableName & " SET ServiceItemName=@name, ServiceItemDescription=@descr, ServiceItemTypeNo=@typeNo, ServiceItemTypeName=@typeName, MultipleUomFlag=@multi, ContractType=@contract, ApprovalRequiredFlag=@approval, NameLangCs=@lang, ExternalId=@ext, PartnerId=@partner, ScrapedAt=SYSDATETIME() WHERE ServiceItemNo=@no " &
            "ELSE " &
            "INSERT INTO " & tableName & " (ServiceItemNo, ServiceItemName, ServiceItemDescription, ServiceItemTypeNo, ServiceItemTypeName, MultipleUomFlag, ContractType, ApprovalRequiredFlag, NameLangCs, ExternalId, PartnerId) " &
            "VALUES (@no, @name, @descr, @typeNo, @typeName, @multi, @contract, @approval, @lang, @ext, @partner)"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@no", SqlDbType.Int).Value = no
                cm.Parameters.Add("@name", SqlDbType.NVarChar, 300).Value = Clip(If(item.Value(Of String)("serviceItemName"), ""), 300)
                cm.Parameters.Add("@descr", SqlDbType.NVarChar, 1000).Value = DbStr(Clip(item.Value(Of String)("serviceItemDescription"), 1000))
                cm.Parameters.Add("@typeNo", SqlDbType.Int).Value = DbInt(item.Value(Of Integer?)("serviceItemTypeNo"))
                cm.Parameters.Add("@typeName", SqlDbType.NVarChar, 120).Value = DbStr(Clip(item.Value(Of String)("serviceItemTypeName"), 120))
                cm.Parameters.Add("@multi", SqlDbType.Bit).Value = item.Value(Of Boolean?)("multipleUomFlag").GetValueOrDefault()
                cm.Parameters.Add("@contract", SqlDbType.NVarChar, 10).Value = DbStr(item.Value(Of String)("contractType"))
                Dim approval = item.Value(Of Boolean?)("approvalRequiredFlag")
                cm.Parameters.Add("@approval", SqlDbType.Bit).Value = If(approval.HasValue, CType(approval.Value, Object), DBNull.Value)
                cm.Parameters.Add("@lang", SqlDbType.NVarChar, 400).Value = DbStr(Clip(item.Value(Of String)("nameLangCs"), 400))
                cm.Parameters.Add("@ext", SqlDbType.NVarChar, 400).Value = DbStr(item.Value(Of String)("externalId"))
                cm.Parameters.Add("@partner", SqlDbType.Int).Value = PartnerId
                cn.Open()
                Return cm.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function

    Private Shared Function JoinDone(done As List(Of String), failure As String) As String
        If done.Count = 0 Then Return failure
        Return String.Join(" ", done) & " " & failure
    End Function

    Private Class PullResult
        Public Summary As String
        Public ErrorText As String
    End Class

    Private Function PullItems(ac As AspenChrome, label As String, urlPattern As String, itemType As String, tableName As String) As PullResult
        Dim saved = 0
        Dim skipped = 0
        Dim seen As New HashSet(Of Integer)
        Dim page = 0
        Dim total = 0
        Do
            Report(label & " page " & (page + 1).ToString())
            Dim raw = Post(ac, urlPattern.Replace("{page}", page.ToString()), itemType)
            Dim parsed = ReadPage(raw, label)
            If parsed.ErrorText <> "" Then Return New PullResult With {.ErrorText = parsed.ErrorText}
            total = parsed.Total
            If parsed.Rows Is Nothing OrElse parsed.Rows.Count = 0 Then Exit Do
            For Each item As JObject In parsed.Rows
                Dim no = item.Value(Of Integer?)("serviceItemNo").GetValueOrDefault()
                If no = 0 OrElse Not seen.Add(no) Then
                    skipped += 1
                    Continue For
                End If
                If UpsertItem(item, no, tableName) Then saved += 1 Else skipped += 1
            Next
            page += 1
            If seen.Count >= total OrElse page > 30 Then Exit Do
        Loop
        Return New PullResult With {.Summary = "Saved " & saved.ToString() & " " & label & " of " & total.ToString() & "."}
    End Function

    Private Function PullDiagnoses(ac As AspenChrome) As PullResult
        Dim saved = 0
        Dim skipped = 0
        Dim seen As New HashSet(Of Integer)
        Dim page = 0
        Dim total = 0
        Do
            Report("diagnoses page " & (page + 1).ToString())
            Dim url = DiagnosisUrl & "?size=100&page=" & page.ToString() & "&sort=diagnosisName,asc&sort=icdCode,asc&statusCode=ACT&category=I"
            Dim raw = Post(ac, url, "")
            Dim parsed = ReadPage(raw, "diagnoses")
            If parsed.ErrorText <> "" Then Return New PullResult With {.ErrorText = parsed.ErrorText}
            total = parsed.Total
            If parsed.Rows Is Nothing OrElse parsed.Rows.Count = 0 Then Exit Do
            For Each item As JObject In parsed.Rows
                Dim no = item.Value(Of Integer?)("diagnosisNo").GetValueOrDefault()
                If no = 0 OrElse Not seen.Add(no) Then
                    skipped += 1
                    Continue For
                End If
                If UpsertDiagnosis(item, no) Then saved += 1 Else skipped += 1
            Next
            page += 1
            If seen.Count >= total OrElse page > 200 Then Exit Do
        Loop
        Return New PullResult With {.Summary = "Saved " & saved.ToString() & " diagnoses of " & total.ToString() & "."}
    End Function

    Private Class PageBody
        Public Rows As JArray
        Public Total As Integer
        Public ErrorText As String
    End Class

    Private Shared Function ReadPage(raw As String, label As String) As PageBody
        Dim split = raw.IndexOf(ChrW(10))
        Dim status = If(split > 0, raw.Substring(0, split).Trim(), "")
        Dim body = If(split >= 0, raw.Substring(split + 1), raw)
        If status <> "" AndAlso status <> "200" Then
            Return New PageBody With {.ErrorText = label & " returned HTTP " & status & ". " & Left(body, 180)}
        End If
        Try
            Dim root = JObject.Parse(body)
            Return New PageBody With {
                .Rows = TryCast(root("rows"), JArray),
                .Total = root.Value(Of Integer?)("totalElements").GetValueOrDefault()
            }
        Catch
            Return New PageBody With {.ErrorText = label & " was not JSON. " & Left(body, 180)}
        End Try
    End Function

    Private Sub Report(text As String)
        If _progress IsNot Nothing Then _progress(text)
    End Sub

    Private Shared Sub InstallAuthHook(ac As AspenChrome)
        Dim driver = TryCast(ac.chrome, ChromeDriver)
        If driver Is Nothing Then Return
        Dim source =
            "if(!window.__pwsAuthHook){" &
            "window.__pwsAuth={token:'',provider:'',visitDate:'',companyNo:5530,partnerNo:4,currencyNo:154,benefitCurrencyNo:154,contractType:'M',priceType:'B'};" &
            "function pwsFmt(v){ if(!v) return ''; if(typeof v==='string'&&/^\d{2}\/\d{2}\/\d{4}$/.test(v)) return v; var d=new Date(v); if(isNaN(d.getTime())) return ''; return ('0'+d.getDate()).slice(-2)+'/'+('0'+(d.getMonth()+1)).slice(-2)+'/'+d.getFullYear(); }" &
            "var orig=XMLHttpRequest.prototype.setRequestHeader;" &
            "XMLHttpRequest.prototype.setRequestHeader=function(name,value){" &
            "try{var n=String(name||'').toLowerCase();" &
            "if(n==='authorization'&&value){var tok=String(value).replace(/^Bearer\s+/i,'').trim(); if(tok.indexOf('eyJ')===0){window.__pwsAuth.token=tok; try{this.__pwsTok=tok;}catch(e2){}}}" &
            "if(n==='svc-provider-no'&&value) window.__pwsAuth.provider=String(value);" &
            "}catch(e){}" &
            "return orig.apply(this,arguments);};" &
            "var origSend=XMLHttpRequest.prototype.send;" &
            "XMLHttpRequest.prototype.send=function(body){ var xhr=this; xhr.addEventListener('load',function(){ try{ if(xhr.status>=200&&xhr.status<300&&xhr.__pwsTok) window.__pwsAuth.good=xhr.__pwsTok; var t=xhr.responseText||''; if(t.indexOf('visitDate')<0) return; var j=JSON.parse(t); var h=j.claimHeader||(j.data&&j.data.claimHeader)||null; if(!h||!h.visitDate) return; var f=pwsFmt(h.visitDate); if(f) window.__pwsAuth.visitDate=f; if(h.companyNo) window.__pwsAuth.companyNo=h.companyNo; if(h.svcProviderNo) window.__pwsAuth.provider=String(h.svcProviderNo); if(h.partnerNo) window.__pwsAuth.partnerNo=h.partnerNo; if(h.currencyNo) window.__pwsAuth.currencyNo=h.currencyNo; if(h.benefitCurrencyNo) window.__pwsAuth.benefitCurrencyNo=h.benefitCurrencyNo; if(h.contractType) window.__pwsAuth.contractType=String(h.contractType); var vi=j.claimVisitInfo||(j.data&&j.data.claimVisitInfo)||null; if(vi){ if(!h.contractType&&vi.contractType) window.__pwsAuth.contractType=String(vi.contractType); if(!h.currencyNo&&vi.svcProviderCurrencyNo) window.__pwsAuth.currencyNo=vi.svcProviderCurrencyNo; } }catch(e){} }); return origSend.apply(this,arguments); };" &
            "window.__pwsAuthHook=true;}"
        Try
            driver.ExecuteCdpCommand("Page.addScriptToEvaluateOnNewDocument", New Dictionary(Of String, Object) From {{"source", source}})
        Catch
        End Try
    End Sub

    Private Shared Function CategoryJs(category As String) As String
        If category = "OHP" OrElse category = "IHP" Then Return "'" & category & "'"
        Return "null"
    End Function

    Private Shared Function Post(ac As AspenChrome, url As String, itemType As String, Optional category As String = "") As String
        Dim script =
            "var auth=window.__pwsAuth||{};" &
            "var token=auth.token||auth.good||'';" &
            "if(!token) return '0\nno-token-from-page';" &
            "var portal='G'; try{ var p=localStorage.getItem('PORTAL_CODE')||''; p=String(p).replace(/""/g,'').trim(); if(p && p.length<=4) portal=p; }catch(e){}" &
            "var visitDate=auth.visitDate||'';" &
            "if(!visitDate){var nodes=document.querySelectorAll('input'); for(var i=0;i<nodes.length;i++){var id=((nodes[i].id||'')+(nodes[i].name||'')); var v=nodes[i].value||''; if(/visitdate/i.test(id)&&/^\d{2}\/\d{2}\/\d{4}$/.test(v)){visitDate=v;break;}}}" &
            "if(!visitDate){var d=new Date(); visitDate=('0'+d.getDate()).slice(-2)+'/'+('0'+(d.getMonth()+1)).slice(-2)+'/'+d.getFullYear();}" &
            "var payload='[]';" &
            "if('" & itemType & "'!=='') payload=JSON.stringify({availableForClinic:'G',companyNo:auth.companyNo||5530,serviceItemType:'" & itemType & "',svcNo:parseInt(auth.provider||'6338',10),statusCode:'ACT',visitDate:visitDate,selectedItemNos:[],serviceItemCategory:" & CategoryJs(category) & ",performAtClinicOnly:false});" &
            "var xhr=new XMLHttpRequest();" &
            "xhr.open('POST', '" & url.Replace("'", "") & "', false);" &
            "xhr.withCredentials=true;" &
            "xhr.setRequestHeader('Accept','application/json, text/plain, */*');" &
            "xhr.setRequestHeader('Content-Type','application/json');" &
            "xhr.setRequestHeader('Authorization','Bearer '+token);" &
            "xhr.setRequestHeader('portal', portal);" &
            "xhr.setRequestHeader('svc-provider-no', auth.provider||'6338');" &
            "xhr.setRequestHeader('x-client-time-zone','Asia/Singapore');" &
            "xhr.setRequestHeader('X-Content-Type-Options','nosniff');" &
            "xhr.setRequestHeader('X-Frame-Options','DENY');" &
            "xhr.setRequestHeader('X-XSS-Protection','1; mode=block');" &
            "xhr.send(payload);" &
            "return (xhr.status||0)+'\n'+(xhr.responseText||'');"
        For i = 1 To 30
            Dim state = PageText(ac, "var a=window.__pwsAuth||{}; return a.token?'yes':'no';")
            If state = "yes" Then Exit For
            Sleep(5)
        Next
        Try
            Return Convert.ToString(ac.jsExecute(script))
        Catch ex As Exception
            Return "0" & vbLf & ex.Message
        End Try
    End Function

    Private Shared Function PageText(ac As AspenChrome, script As String) As String
        Try
            Return Convert.ToString(ac.jsExecute(script))
        Catch
            Return ""
        End Try
    End Function

    Private Shared Function UpsertItem(item As JObject, no As Integer, tableName As String) As Boolean
        Dim sql =
            "IF EXISTS (SELECT 1 FROM " & tableName & " WHERE ServiceItemNo=@no) " &
            "UPDATE " & tableName & " SET ServiceItemName=@name, UomNo=@uomNo, UomName=@uom, ServiceItemTypeName=@typeName, ServiceItemDescription=@descr, MultipleUomFlag=@multi, ContractType=@contract, ExternalId=@ext, FullUomNames=@full, DrugUoms=@uoms, PartnerId=@partner, ScrapedAt=SYSDATETIME() WHERE ServiceItemNo=@no " &
            "ELSE " &
            "INSERT INTO " & tableName & " (ServiceItemNo, ServiceItemName, UomNo, UomName, ServiceItemTypeName, ServiceItemDescription, MultipleUomFlag, ContractType, ExternalId, FullUomNames, DrugUoms, PartnerId) " &
            "VALUES (@no, @name, @uomNo, @uom, @typeName, @descr, @multi, @contract, @ext, @full, @uoms, @partner)"
        Dim uoms = item("drugUoms")
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@no", SqlDbType.Int).Value = no
                cm.Parameters.Add("@name", SqlDbType.NVarChar, 300).Value = If(item.Value(Of String)("serviceItemName"), "")
                cm.Parameters.Add("@uomNo", SqlDbType.Int).Value = DbInt(item.Value(Of Integer?)("uomNo"))
                cm.Parameters.Add("@uom", SqlDbType.NVarChar, 40).Value = DbStr(item.Value(Of String)("uomName"))
                cm.Parameters.Add("@typeName", SqlDbType.NVarChar, 120).Value = DbStr(item.Value(Of String)("serviceItemTypeName"))
                cm.Parameters.Add("@descr", SqlDbType.NVarChar, 400).Value = DbStr(Clip(item.Value(Of String)("serviceItemDescription"), 400))
                cm.Parameters.Add("@multi", SqlDbType.Bit).Value = item.Value(Of Boolean?)("multipleUomFlag").GetValueOrDefault()
                cm.Parameters.Add("@contract", SqlDbType.NVarChar, 10).Value = DbStr(item.Value(Of String)("contractType"))
                cm.Parameters.Add("@ext", SqlDbType.NVarChar, 400).Value = DbStr(item.Value(Of String)("externalId"))
                cm.Parameters.Add("@full", SqlDbType.NVarChar, 200).Value = DbStr(item.Value(Of String)("fullUomNames"))
                cm.Parameters.Add("@uoms", SqlDbType.NVarChar, -1).Value = If(uoms Is Nothing OrElse uoms.Type = JTokenType.Null, CType(DBNull.Value, Object), uoms.ToString(Newtonsoft.Json.Formatting.None))
                cm.Parameters.Add("@partner", SqlDbType.Int).Value = PartnerId
                cn.Open()
                Return cm.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function

    Private Shared Function UpsertDiagnosis(item As JObject, no As Integer) As Boolean
        Const sql =
            "IF EXISTS (SELECT 1 FROM mnc.DiagnosisPWS WHERE DiagnosisNo=@no) " &
            "UPDATE mnc.DiagnosisPWS SET DiagnosisName=@name, Description=@descr, SimplifiedName=@simple, IcdCode=@icd, Category=@cat, Version=@ver, StatusCode=@status, StatusReasonCode=@reason, ScrapedAt=SYSDATETIME() WHERE DiagnosisNo=@no " &
            "ELSE " &
            "INSERT INTO mnc.DiagnosisPWS (DiagnosisNo, DiagnosisName, Description, SimplifiedName, IcdCode, Category, Version, StatusCode, StatusReasonCode) " &
            "VALUES (@no, @name, @descr, @simple, @icd, @cat, @ver, @status, @reason)"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@no", SqlDbType.Int).Value = no
                cm.Parameters.Add("@name", SqlDbType.NVarChar, 400).Value = Clip(item.Value(Of String)("diagnosisName"), 400)
                cm.Parameters.Add("@descr", SqlDbType.NVarChar, 400).Value = DbStr(Clip(item.Value(Of String)("description"), 400))
                cm.Parameters.Add("@simple", SqlDbType.NVarChar, 400).Value = DbStr(Clip(item.Value(Of String)("simplifiedName"), 400))
                cm.Parameters.Add("@icd", SqlDbType.NVarChar, 20).Value = DbStr(Clip(item.Value(Of String)("icdCode"), 20))
                cm.Parameters.Add("@cat", SqlDbType.NVarChar, 10).Value = DbStr(Clip(item.Value(Of String)("category"), 10))
                cm.Parameters.Add("@ver", SqlDbType.NVarChar, 20).Value = DbStr(Clip(item.Value(Of String)("version"), 20))
                cm.Parameters.Add("@status", SqlDbType.NVarChar, 10).Value = DbStr(Clip(item.Value(Of String)("statusCode"), 10))
                cm.Parameters.Add("@reason", SqlDbType.NVarChar, 20).Value = DbStr(Clip(item.Value(Of String)("statusReasonCode"), 20))
                cn.Open()
                Return cm.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function

    Private Shared Function Clip(value As String, max As Integer) As String
        If String.IsNullOrEmpty(value) OrElse value.Length <= max Then Return value
        Return value.Substring(0, max)
    End Function

    Public Shared Function OpenDraftClaim(ac As AspenChrome) As Boolean
        If ac Is Nothing Then Return False
        InstallAuthHook(ac)
        ac.Nav(ClaimUrl)
        For i = 1 To 30
            Sleep(5)
            Dim href = PageText(ac, "return location.href || '';")
            If href.IndexOf("/gpos/claim/edit/4600614", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
        Next
        Return False
    End Function

    Public Function RunPrices(ac As AspenChrome) As String
        Return PriceCatalogue(ac, "D", "mnc.DrugPWS", "PWSPrice")
    End Function

    Public Function RunInjectionPrices(ac As AspenChrome) As String
        Return PriceCatalogue(ac, "I", "mnc.InjectionPWS", "PWSPriceInj")
    End Function

    Private Function PriceCatalogue(ac As AspenChrome, itemType As String, tableName As String, label As String, Optional openClaim As Boolean = True) As String
        If tableName <> "mnc.DrugPWS" AndAlso tableName <> "mnc.InjectionPWS" AndAlso tableName <> "mnc.ProcedurePWS" AndAlso tableName <> "mnc.ProcedureDDPWS" Then Return "Unknown price table."
        If ac Is Nothing Then Return "No browser."
        If openClaim AndAlso Not OpenDraftClaim(ac) Then Return "Did not open the drafted claim."
        Dim ctx = ReadPriceContext(ac)
        If ctx.VisitDate = "" Then Return "The draft claim did not yield a visit date."
        Dim ids = LoadServiceItemIds(tableName)
        If ids.Count = 0 Then Return tableName & " has no rows."
        Dim priced = 0
        Dim missing = 0
        Dim batches = 0
        Dim clock As Stopwatch = Stopwatch.StartNew()
        Const batchSize = 20
        For start = 0 To ids.Count - 1 Step batchSize
            batches += 1
            Dim count = Math.Min(batchSize, ids.Count - start)
            Dim nos As New JArray()
            For n = 0 To count - 1
                nos.Add(ids(start + n))
            Next
            Report((start + count).ToString() & "/" & ids.Count.ToString())
            Dim one As Stopwatch = Stopwatch.StartNew()
            Dim payload = New JObject From {
                {"serviceItemNos", nos},
                {"serviceItemUomMap", Nothing},
                {"serviceItemType", itemType},
                {"spNo", ctx.SpNo},
                {"availableForClinic", "G"},
                {"priceType", ctx.PriceType},
                {"visitDate", ctx.VisitDate},
                {"companyNo", ctx.CompanyNo},
                {"partnerNo", ctx.PartnerNo},
                {"currencyNo", ctx.CurrencyNo},
                {"benefitCurrencyNo", ctx.BenefitCurrencyNo},
                {"contractType", ctx.ContractType}
            }.ToString(Newtonsoft.Json.Formatting.None)
            Dim raw = PostJson(ac, PriceUrl, payload)
            Dim split = raw.IndexOf(ChrW(10))
            Dim status = If(split > 0, raw.Substring(0, split).Trim(), "")
            Dim body = If(split >= 0, raw.Substring(split + 1), raw)
            If status <> "200" Then
                one.Stop()
                Debug.WriteLine(label & " batch " & batches.ToString() & " HTTP " & status & " " & Left(body, 160).Replace(vbCr, " ").Replace(vbLf, " "))
                Return "Price lookup returned HTTP " & status & " at item " & ids(start).ToString() & ". Priced " & priced.ToString() & ". " & Left(body, 180)
            End If
            Dim root As JObject
            Try
                root = JObject.Parse(body)
            Catch
                Return "Price lookup was not JSON at item " & ids(start).ToString() & ". " & Left(body, 180)
            End Try
            Dim wrote = 0
            For n = 0 To count - 1
                Dim no = ids(start + n)
                Dim row = TryCast(root(no.ToString()), JObject)
                If row Is Nothing Then
                    missing += 1
                    Continue For
                End If
                SavePrice(tableName, no, row, ctx)
                priced += 1
                wrote += 1
            Next
            one.Stop()
            Debug.WriteLine(label & " batch " & batches.ToString() & " from " & ids(start).ToString() & " rows=" & wrote.ToString() & " ms=" & one.ElapsedMilliseconds.ToString() & " priced=" & priced.ToString() & " elapsed=" & clock.Elapsed.ToString("hh\:mm\:ss"))
            If batches Mod 10 = 0 Then Debug.WriteLine(label & " 10 batches=" & batches.ToString() & " priced=" & priced.ToString() & " missing=" & missing.ToString() & " elapsed=" & clock.Elapsed.ToString("hh\:mm\:ss"))
            If start + count < ids.Count Then Threading.Thread.Sleep(1000)
        Next
        clock.Stop()
        Debug.WriteLine(label & " done priced=" & priced.ToString() & " missing=" & missing.ToString() & " elapsed=" & clock.Elapsed.ToString("hh\:mm\:ss"))
        Return "Priced " & priced.ToString() & " of " & ids.Count.ToString() & ". Missing " & missing.ToString() & ". visit=" & ctx.VisitDate & " contract=" & ctx.ContractType & " priceType=" & ctx.PriceType & ". " & clock.Elapsed.ToString("hh\:mm\:ss")
    End Function

    Private Class PriceContext
        Public VisitDate As String = ""
        Public CompanyNo As Integer = 5530
        Public SpNo As Integer = 6338
        Public PartnerNo As Integer = 4
        Public CurrencyNo As Integer = 154
        Public BenefitCurrencyNo As Integer = 154
        Public ContractType As String = "M"
        Public PriceType As String = "B"
    End Class

    Private Shared Function ReadPriceContext(ac As AspenChrome) As PriceContext
        Dim ctx As New PriceContext()
        For i = 1 To 30
            Dim raw = PageText(ac, "var a=window.__pwsAuth||{}; return [a.visitDate||'',a.companyNo||'',a.provider||'',a.partnerNo||'',a.currencyNo||'',a.benefitCurrencyNo||'',a.contractType||'',a.priceType||''].join('|');")
            Dim parts = If(raw, "").Split("|"c)
            If parts.Length >= 8 AndAlso parts(0) <> "" Then
                ctx.VisitDate = parts(0)
                Dim company, sp, partner, currency, benefit As Integer
                If Integer.TryParse(parts(1), company) Then ctx.CompanyNo = company
                If Integer.TryParse(parts(2), sp) Then ctx.SpNo = sp
                If Integer.TryParse(parts(3), partner) Then ctx.PartnerNo = partner
                If Integer.TryParse(parts(4), currency) Then ctx.CurrencyNo = currency
                If Integer.TryParse(parts(5), benefit) Then ctx.BenefitCurrencyNo = benefit
                If parts(6) <> "" Then ctx.ContractType = parts(6)
                If parts(7) <> "" Then ctx.PriceType = parts(7)
                Return ctx
            End If
            Sleep(5)
        Next
        Return ctx
    End Function

    Private Shared Function LoadServiceItemIds(tableName As String) As List(Of Integer)
        Dim ids As New List(Of Integer)
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand("SELECT ServiceItemNo FROM " & tableName & " ORDER BY ServiceItemNo", cn)
                cn.Open()
                Using rd = cm.ExecuteReader()
                    While rd.Read()
                        ids.Add(rd.GetInt32(0))
                    End While
                End Using
            End Using
        End Using
        Return ids
    End Function

    Private Shared Sub SavePrice(tableName As String, serviceItemNo As Integer, row As JObject, ctx As PriceContext)
        Dim sql =
            "UPDATE " & tableName & " SET ReimbursedPrice=@reimb, RetailPrice=@retail, CurrencyNo=@cur, PriceType=@ptype, PriceVisitDate=@visit, PriceScrapedAt=SYSDATETIME() WHERE ServiceItemNo=@no"
        Using cn As New SqlConnection(connPROD)
            Using cm As New SqlCommand(sql, cn)
                cm.Parameters.Add("@no", SqlDbType.Int).Value = serviceItemNo
                cm.Parameters.Add("@reimb", SqlDbType.Decimal).Value = DbDec(row("reimbursedPriceAmount"))
                cm.Parameters("@reimb").Precision = 18
                cm.Parameters("@reimb").Scale = 4
                cm.Parameters.Add("@retail", SqlDbType.Decimal).Value = DbDec(row("retailPriceAmount"))
                cm.Parameters("@retail").Precision = 18
                cm.Parameters("@retail").Scale = 4
                cm.Parameters.Add("@cur", SqlDbType.Int).Value = DbInt(row.Value(Of Integer?)("currencyNo"))
                cm.Parameters.Add("@ptype", SqlDbType.NVarChar, 10).Value = DbStr(If(row.Value(Of String)("priceType"), ctx.PriceType))
                cm.Parameters.Add("@visit", SqlDbType.NVarChar, 10).Value = ctx.VisitDate
                cn.Open()
                cm.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Shared Function PostJson(ac As AspenChrome, url As String, payload As String) As String
        Dim script =
            "var auth=window.__pwsAuth||{};" &
            "var token=auth.token||auth.good||'';" &
            "if(!token) return '0\nno-token-from-page';" &
            "var portal='G'; try{ var p=localStorage.getItem('PORTAL_CODE')||''; p=String(p).replace(/""/g,'').trim(); if(p && p.length<=4) portal=p; }catch(e){}" &
            "var xhr=new XMLHttpRequest();" &
            "xhr.open('POST', '" & url.Replace("'", "") & "', false);" &
            "xhr.withCredentials=true;" &
            "xhr.setRequestHeader('Accept','application/json, text/plain, */*');" &
            "xhr.setRequestHeader('Content-Type','application/json');" &
            "xhr.setRequestHeader('Authorization','Bearer '+token);" &
            "xhr.setRequestHeader('portal', portal);" &
            "xhr.setRequestHeader('svc-provider-no', auth.provider||'6338');" &
            "xhr.setRequestHeader('x-client-time-zone','Asia/Singapore');" &
            "xhr.setRequestHeader('X-Content-Type-Options','nosniff');" &
            "xhr.setRequestHeader('X-Frame-Options','DENY');" &
            "xhr.setRequestHeader('X-XSS-Protection','1; mode=block');" &
            "xhr.send(arguments[0]);" &
            "return (xhr.status||0)+'\n'+(xhr.responseText||'');"
        For i = 1 To 30
            Dim state = PageText(ac, "var a=window.__pwsAuth||{}; return a.token?'yes':'no';")
            If state = "yes" Then Exit For
            Sleep(5)
        Next
        Try
            Dim exec = TryCast(ac.chrome, IJavaScriptExecutor)
            If exec Is Nothing Then Return "0" & vbLf & "no-driver"
            Return Convert.ToString(exec.ExecuteScript(script, If(payload, "{}")))
        Catch ex As Exception
            Return "0" & vbLf & ex.Message
        End Try
    End Function

    Private Shared Function DbDec(token As JToken) As Object
        If token Is Nothing OrElse token.Type = JTokenType.Null Then Return DBNull.Value
        Dim value As Decimal
        If Decimal.TryParse(token.ToString(), Globalization.NumberStyles.Any, Globalization.CultureInfo.InvariantCulture, value) Then Return value
        Return DBNull.Value
    End Function

    Private Shared Function DbStr(value As String) As Object
        If String.IsNullOrEmpty(value) Then Return DBNull.Value
        Return value
    End Function

    Private Shared Function DbInt(value As Integer?) As Object
        If Not value.HasValue Then Return DBNull.Value
        Return value.Value
    End Function
End Class
