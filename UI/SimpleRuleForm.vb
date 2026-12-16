Imports System.Windows.Forms

''' <summary>
''' 共通の簡単振り分けルール編集(拡張子・ファイル名キーワード)。
''' 無料版・有料版どちらでも使える。サイズ・経過日数や複数セットは
''' 有料版のルールセットで扱う。「保存」を押すまで設定には反映しない。
''' </summary>
Public Class SimpleRuleForm
    Inherits Form

    Private ReadOnly _settings As AppSettings
    Private ReadOnly _rules As List(Of SimpleSortRule)
    Private _grid As DataGridView
    Private _nameBox As TextBox
    Private _extBox As TextBox
    Private _keywordBox As TextBox
    Private _destBox As TextBox
    Private _enabledCheck As CheckBox
    Private _statusLabel As Label

    Public Sub New(settings As AppSettings)
        _settings = settings
        _rules = If(settings.SimpleRules, New List(Of SimpleSortRule)).
            Where(Function(r) r IsNot Nothing).
            Select(Function(r) r.Clone()).ToList()
        BuildUi()
        RefreshGrid()
        SetStatus("拡張子とキーワードの両方を指定すると、両方に一致したファイルだけが対象です。" &
                  "有料版ルールセットに一致する場合はそちらが優先されます。")
    End Sub

    Private Sub BuildUi()
        Text = "振り分けルール(拡張子・キーワード)"
        Width = 860
        Height = 560
        MinimumSize = New Drawing.Size(700, 440)
        StartPosition = FormStartPosition.CenterParent
        Font = New Drawing.Font("Yu Gothic UI", 9.5F)

        Dim root As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4,
            .Padding = New Padding(10)}
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Controls.Add(root)

        _grid = New DataGridView With {
            .Dock = DockStyle.Fill, .AllowUserToAddRows = False,
            .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
            .ReadOnly = True, .SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "name", .HeaderText = "ルール名", .FillWeight = 20})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "cond", .HeaderText = "条件", .FillWeight = 40})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "dest", .HeaderText = "振り分け先(相対フォルダ)", .FillWeight = 30})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "enabled", .HeaderText = "有効", .FillWeight = 10})
        AddHandler _grid.SelectionChanged, AddressOf OnGridSelectionChanged
        root.Controls.Add(_grid, 0, 0)

        Dim edit As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 4, .RowCount = 2}
        edit.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        edit.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
        edit.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        edit.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
        _nameBox = AddField(edit, 0, 0, "ルール名:")
        _extBox = AddField(edit, 2, 0, "拡張子(カンマ区切り):")
        _keywordBox = AddField(edit, 0, 1, "名前に含む文字:")
        _destBox = AddField(edit, 2, 1, "振り分け先(相対パス):")
        root.Controls.Add(edit, 0, 1)

        Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True}
        _enabledCheck = New CheckBox With {
            .Text = "有効", .Checked = True, .AutoSize = True,
            .Margin = New Padding(4, 6, 8, 0)}
        buttons.Controls.Add(_enabledCheck)
        buttons.Controls.Add(MakeButton("ルール追加", AddressOf OnAddRule))
        buttons.Controls.Add(MakeButton("選択ルールを更新", AddressOf OnUpdateRule))
        buttons.Controls.Add(MakeButton("選択ルールを削除", AddressOf OnDeleteRule))
        buttons.Controls.Add(MakeButton("保存", AddressOf OnSave))
        buttons.Controls.Add(MakeButton("閉じる", Sub() Close()))
        root.Controls.Add(buttons, 0, 2)

        _statusLabel = New Label With {.AutoSize = True, .Dock = DockStyle.Fill}
        root.Controls.Add(_statusLabel, 0, 3)
    End Sub

    Private Function MakeLabel(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True,
                               .Margin = New Padding(4, 8, 4, 0)}
    End Function

    Private Function MakeButton(text As String, handler As EventHandler) As Button
        Dim button As New Button With {
            .Text = text, .AutoSize = True, .Margin = New Padding(4, 2, 4, 4),
            .Padding = New Padding(8, 3, 8, 3)}
        AddHandler button.Click, handler
        Return button
    End Function

    Private Function AddField(panel As TableLayoutPanel, column As Integer,
                              row As Integer, label As String) As TextBox
        panel.Controls.Add(MakeLabel(label), column, row)
        Dim box As New TextBox With {.Dock = DockStyle.Fill, .Margin = New Padding(4)}
        panel.Controls.Add(box, column + 1, row)
        Return box
    End Function

    Private Sub RefreshGrid()
        _grid.Rows.Clear()
        For Each rule In _rules
            Dim conditions As New List(Of String)
            If If(rule.Extensions, "").Trim() <> "" Then conditions.Add($"拡張子={rule.Extensions.Trim()}")
            If If(rule.Keyword, "").Trim() <> "" Then conditions.Add($"名前~{rule.Keyword.Trim()}")
            Dim rowIndex = _grid.Rows.Add(
                If(If(rule.Name, "").Trim() = "", "(名前なし)", rule.Name),
                String.Join(" / ", conditions),
                rule.DestinationSubfolder,
                If(rule.Enabled, "有効", "無効"))
            _grid.Rows(rowIndex).Tag = rule
        Next
    End Sub

    Private Function SelectedRule() As SimpleSortRule
        If _grid.CurrentRow Is Nothing Then Return Nothing
        Return TryCast(_grid.CurrentRow.Tag, SimpleSortRule)
    End Function

    Private Sub OnGridSelectionChanged(sender As Object, e As EventArgs)
        Dim rule = SelectedRule()
        If rule Is Nothing Then Return
        _nameBox.Text = rule.Name
        _extBox.Text = rule.Extensions
        _keywordBox.Text = rule.Keyword
        _destBox.Text = rule.DestinationSubfolder
        _enabledCheck.Checked = rule.Enabled
    End Sub

    Private Function ReadRuleFromFields() As SimpleSortRule
        Return New SimpleSortRule With {
            .Name = _nameBox.Text.Trim(),
            .Extensions = _extBox.Text.Trim(),
            .Keyword = _keywordBox.Text.Trim(),
            .DestinationSubfolder = _destBox.Text.Trim(),
            .Enabled = _enabledCheck.Checked}
    End Function

    Private Function ValidatedRule() As SimpleSortRule
        Dim rule = ReadRuleFromFields()
        Dim problem = rule.Validate()
        If problem <> "" Then
            MessageBox.Show(problem, "確認", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return Nothing
        End If
        Return rule
    End Function

    Private Sub OnAddRule(sender As Object, e As EventArgs)
        Dim rule = ValidatedRule()
        If rule Is Nothing Then Return
        _rules.Add(rule)
        RefreshGrid()
        SetStatus("ルールを追加しました。「保存」を押すと設定に反映されます。")
    End Sub

    Private Sub OnUpdateRule(sender As Object, e As EventArgs)
        Dim selected = SelectedRule()
        If selected Is Nothing Then Return
        Dim rule = ValidatedRule()
        If rule Is Nothing Then Return
        _rules(_rules.IndexOf(selected)) = rule
        RefreshGrid()
        SetStatus("ルールを更新しました。「保存」を押すと設定に反映されます。")
    End Sub

    Private Sub OnDeleteRule(sender As Object, e As EventArgs)
        Dim selected = SelectedRule()
        If selected Is Nothing Then Return
        If MessageBox.Show("選択したルールを削除しますか?", "確認",
                           MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            Return
        End If
        _rules.Remove(selected)
        RefreshGrid()
    End Sub

    Private Sub OnSave(sender As Object, e As EventArgs)
        _settings.SimpleRules = _rules.Select(Function(r) r.Clone()).ToList()
        DialogResult = DialogResult.OK
        Close()
    End Sub

    Private Sub SetStatus(message As String)
        _statusLabel.Text = message
    End Sub

End Class
