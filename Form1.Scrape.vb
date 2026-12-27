Imports System.Collections.Concurrent
Imports System.Data.SqlClient
Imports ManCareGrindr.AspenChrome
Imports OpenQA.Selenium

Partial Public Class Form1
Private Function BeginCatalogueScrape(finished As Action(Of String)) As Boolean
        If Threading.Interlocked.Exchange(_scraping, 1) = 1 Then
            finished("A scrape is already running.")
            Return False
        End If
        Return True
    End Function

    Private Sub EndCatalogueScrape(finished As Action(Of String), summary As String)
        BeginInvoke(New Action(Sub()
                                  Threading.Interlocked.Exchange(_scraping, 0)
                                  RefreshStage()
                                  finished(summary)
                              End Sub))
    End Sub

    Private Sub StartMhcFullScrape(progress As Action(Of String), finished As Action(Of String))
        If Not BeginCatalogueScrape(finished) Then Return
        Dim login = StoreOneLogin("01A")
        If login Is Nothing Then login = If(logins Is Nothing, Nothing, logins.FirstOrDefault(Function(l) l.ManagedCareNumber = "01A" AndAlso Not l.Inactive))
        If login Is Nothing Then
            Threading.Interlocked.Exchange(_scraping, 0)
            finished("No 01A login.")
            Return
        End If
        Dim dlg As New ScrapeProgressForm()
        dlg.Show(Me)
        dlg.Report(New MhcScrapeProgress With {.Catalogue = "Login", .Detail = "01A", .LogLine = "Logging in to 01A"})
        progress("login")
        Task.Run(Sub()
                     Dim ac As AspenChrome = Nothing
                     Dim summary = ""
                     Try
                         ac = New AspenChrome()
                         If Not login.LoginChrome(ac, True) Then
                             summary = "01A login failed."
                         Else
                             summary = New MhcCatalogueScrape(AddressOf dlg.Report).Run(ac)
                         End If
                     Catch ex As Exception
                         summary = ex.Message
                         Logger.LogError("ScrapeMHC", login.StoreID, "01A", Nothing, ex)
                     Finally
                         Try
                             If ac IsNot Nothing Then ac.Quit()
                         Catch
                         End Try
                         dlg.Finish(summary)
                         EndCatalogueScrape(finished, summary)
                     End Try
                 End Sub)
    End Sub

    Private Sub StartPwsFullScrape(progress As Action(Of String), finished As Action(Of String))
        If Not BeginCatalogueScrape(finished) Then Return
        Dim login = StoreOneLogin("04B")
        If login Is Nothing Then
            Threading.Interlocked.Exchange(_scraping, 0)
            finished("No 04B login for store 1.")
            Return
        End If
        Task.Run(Sub()
                     Dim ac As AspenChrome = Nothing
                     Dim summary = ""
                     Try
                         Dim report = Sub(text As String)
                                          BeginInvoke(New Action(Sub() progress(text)))
                                      End Sub
                         report("login")
                         ac = New AspenChrome()
                         If Not login.LoginChrome(ac, True) Then
                             summary = "04B login failed."
                         Else
                             summary = New PwsDrugScrape(Sub(text) report(text)).RunAll(ac)
                         End If
                     Catch ex As Exception
                         summary = ex.Message
                         Logger.LogError("PwsFull", 1, "04B", Nothing, ex)
                     Finally
                         Try
                             If ac IsNot Nothing Then ac.Quit()
                         Catch
                         End Try
                         EndCatalogueScrape(finished, summary)
                     End Try
                 End Sub)
    End Sub

    Private Sub StartRhiFullScrape(progress As Action(Of String), finished As Action(Of String))
        If Not BeginCatalogueScrape(finished) Then Return
        Dim login = StoreOneLogin("08B")
        If login Is Nothing Then
            Threading.Interlocked.Exchange(_scraping, 0)
            finished("No 08B login for store 1.")
            Return
        End If
        Task.Run(Sub()
                     Dim ac As AspenChrome = Nothing
                     Dim summary = ""
                     Try
                         Dim report = Sub(text As String)
                                          BeginInvoke(New Action(Sub() progress(text)))
                                      End Sub
                         report("login")
                         ac = New AspenChrome()
                         If Not login.LoginChrome(ac, True) Then
                             summary = "08B login failed."
                         Else
                             report("patient")
                             Dim opened = SelectPatientResult.Fail
                             Dim handler = ClaimHandlerFactory.GetHandler("08B")
                             If handler IsNot Nothing Then
                                 Dim probe As New ManagedCareClaim With {.NRIC = "S6815503G", .Scheme = "08B", .StoreID = 1}
                                 opened = handler.SelectPatient(ac, probe)
                             End If
                             If opened <> SelectPatientResult.Success Then
                                 summary = "RHI patient was not opened."
                             Else
                                 Dim drugs = New RhiDrugScrape(Sub(text) report("drugs " & text)).Run(ac)
                                 If drugs.IndexOf("error page", StringComparison.OrdinalIgnoreCase) >= 0 Then
                                     summary = drugs
                                 Else
                                     Dim diagnoses = New RhiDiagnosisScrape(Sub(text) report("dx " & text)).Run(ac)
                                     summary = drugs & " " & diagnoses
                                 End If
                             End If
                         End If
                     Catch ex As Exception
                         summary = ex.Message
                         Logger.LogError("RhiFull", 1, "08B", Nothing, ex)
                     Finally
                         Try
                             If ac IsNot Nothing Then ac.Quit()
                         Catch
                         End Try
                         EndCatalogueScrape(finished, summary)
                     End Try
                 End Sub)
    End Sub

End Class
