<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class Form1
    Inherits System.Windows.Forms.Form

    'Form overrides dispose to clean up the component list.
    <System.Diagnostics.DebuggerNonUserCode()>
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.  
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Me.btnClaimMHCAll = New System.Windows.Forms.Button()
        Me.btnClaimFHNAll = New System.Windows.Forms.Button()
        Me.SuspendLayout()
        '
        'btnClaimMHCAll
        '
        Me.btnClaimMHCAll.FlatStyle = System.Windows.Forms.FlatStyle.Popup
        Me.btnClaimMHCAll.Font = New System.Drawing.Font("Source Sans Pro", 9.75!, System.Drawing.FontStyle.Bold)
        Me.btnClaimMHCAll.Location = New System.Drawing.Point(1113, 12)
        Me.btnClaimMHCAll.Name = "btnClaimMHCAll"
        Me.btnClaimMHCAll.Size = New System.Drawing.Size(75, 60)
        Me.btnClaimMHCAll.TabIndex = 63
        Me.btnClaimMHCAll.Text = "Claim" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "MHC" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "All"
        Me.btnClaimMHCAll.UseVisualStyleBackColor = True
        '
        'btnClaimFHNAll
        '
        Me.btnClaimFHNAll.FlatStyle = System.Windows.Forms.FlatStyle.Popup
        Me.btnClaimFHNAll.Font = New System.Drawing.Font("Source Sans Pro", 9.75!, System.Drawing.FontStyle.Bold)
        Me.btnClaimFHNAll.Location = New System.Drawing.Point(1113, 78)
        Me.btnClaimFHNAll.Name = "btnClaimFHNAll"
        Me.btnClaimFHNAll.Size = New System.Drawing.Size(75, 60)
        Me.btnClaimFHNAll.TabIndex = 66
        Me.btnClaimFHNAll.Text = "Claim" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "FHN" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "All"
        Me.btnClaimFHNAll.UseVisualStyleBackColor = True
        '
        'Form1
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(6.0!, 13.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(1200, 1000)
        Me.Controls.Add(Me.btnClaimMHCAll)
        Me.Controls.Add(Me.btnClaimFHNAll)
        Me.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None
        Me.KeyPreview = True
        Me.Name = "Form1"
        Me.Text = "Grindr At Your Service"
        Me.ResumeLayout(False)

    End Sub
    Friend WithEvents btnClaimMHCAll As Button
    Friend WithEvents btnClaimFHNAll As Button
End Class
