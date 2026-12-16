Imports System.IO
Imports System.Windows.Forms

''' <summary>
''' メイン画面(無料版)。対象フォルダを選び、プレビューを確認してから実行する。
''' 有料版画面(ProMainForm)はこれを継承し、ルールセット・重複検出・
''' 定期レポートのボタンを有効化する。
''' </summary>
Public Class MainForm
    Inherits Form

    Protected ReadOnly _settings As AppSettings
    Protected ReadOnly _executor As New PlanExecutor()
    Protected _plan As CleanupPlan
    Protected _watcher As FolderWatcher
    Protected _executing As Boolean

    Protected _targetBox As TextBox
    Protected _destBox As TextBox
    Protected _groupingCombo As ComboBox
    Protected _archiveCheck As CheckBox
    Protected _archiveDays As NumericUpDown
    Protected _emptyCheck As CheckBox
    Protected _autoExecuteCheck As CheckBox
    Protected _sameNameCombo As ComboBox
    Protected _watchButton As Button
    Protected _grid As DataGridView
    Protected _logBox As TextBox
    Protected _statusLabel As Label
    Protected _editionNotice As Label
    Protected _extraToolbar As FlowLayoutPanel
    Protected _btnRuleSets As Button
    Protected _btnDuplicates As Button
    Protected _btnReport As Button

    Public Sub New()
        _settings = SettingsStore.LoadSettings(SettingsStore.DefaultSettingsPath())
        If String.IsNullOrWhiteSpace(_settings.TargetFolder) Then
            _settings.TargetFolder = SettingsStore.DefaultDownloadFolder()
        End If
        BuildUi()
        ApplySettingsToUi()
        SetStatus("対象フォルダを確認して「プレビュー作成」を押してください。" &
                  "プレビューだけではファイルは変わりません。")
    End Sub

    ' ---------- 画面構築 ----------

    Private Sub BuildUi()
        Text = $"ダウンロード整理工房({EditionGate.DisplayName})"
        Width = 1080
        Height = 720
        MinimumSize = New Drawing.Size(860, 560)
        StartPosition = FormStartPosition.CenterScreen
        Font = New Drawing.Font("Yu Gothic UI", 9.5F)

        Dim root As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 6,
            .Padding = New Padding(10)}
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 130))
        Controls.Add(root)

        _editionNotice = New Label With {
            .AutoSize = True, .Dock = DockStyle.Fill,
            .Text = If(EditionGate.IsPro,
                       "有料版: 複数ルールセット・重複ファイル検出・定期レポートが使えます。",
                       "無料版: 基本ルール(種類+日付)の自動振り分けと空フォルダ削除が使えます。" &
                       "複数ルールセット・重複検出・定期レポートは有料版の機能です。")}
        root.Controls.Add(_editionNotice, 0, 0)

        ' 対象/振り分け先
        Dim folderPanel As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 4, .RowCount = 2}
        folderPanel.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        folderPanel.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        folderPanel.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        folderPanel.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        folderPanel.Controls.Add(MakeLabel("対象フォルダ:"), 0, 0)
        _targetBox = New TextBox With {.Dock = DockStyle.Fill}
        folderPanel.Controls.Add(_targetBox, 1, 0)
        folderPanel.Controls.Add(MakeButton("参照...", AddressOf OnBrowseTarget), 2, 0)
        folderPanel.Controls.Add(MakeButton("ダウンロードフォルダ", AddressOf OnUseDownloads), 3, 0)
        folderPanel.Controls.Add(MakeLabel("振り分け先(空=対象内):"), 0, 1)
        _destBox = New TextBox With {.Dock = DockStyle.Fill}
        folderPanel.Controls.Add(_destBox, 1, 1)
        folderPanel.Controls.Add(MakeButton("参照...", AddressOf OnBrowseDest), 2, 1)
        root.Controls.Add(folderPanel, 0, 1)

        ' オプション+操作ボタン
        Dim toolbar As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True}
        toolbar.Controls.Add(MakeLabel("日付で分ける:"))
        _groupingCombo = New ComboBox With {
            .DropDownStyle = ComboBoxStyle.DropDownList, .Width = 110}
        _groupingCombo.Items.AddRange({"分けない", "年", "年-月"})
        toolbar.Controls.Add(_groupingCombo)
        _archiveCheck = New CheckBox With {.Text = "アーカイブ提案", .AutoSize = True,
                                           .Margin = New Padding(10, 6, 2, 0)}
        toolbar.Controls.Add(_archiveCheck)
        _archiveDays = New NumericUpDown With {
            .Minimum = 1, .Maximum = 3650, .Width = 70, .Margin = New Padding(0, 4, 2, 0)}
        toolbar.Controls.Add(_archiveDays)
        toolbar.Controls.Add(MakeLabel("日以上経過"))
        _emptyCheck = New CheckBox With {.Text = "空フォルダ削除", .AutoSize = True,
                                         .Margin = New Padding(10, 6, 2, 0)}
        toolbar.Controls.Add(_emptyCheck)
        toolbar.Controls.Add(MakeLabel("同名ファイル:"))
        _sameNameCombo = New ComboBox With {
            .DropDownStyle = ComboBoxStyle.DropDownList, .Width = 170}
        _sameNameCombo.Items.AddRange({"名前(2)に回避して移動", "スキップ(上書きしない)"})
        toolbar.Controls.Add(_sameNameCombo)
        toolbar.Controls.Add(MakeButton("振り分けルール", AddressOf OnSimpleRulesClicked))
        toolbar.Controls.Add(MakeButton("プレビュー作成", AddressOf OnPreviewClicked))
        toolbar.Controls.Add(MakeButton("プレビューをコピー", AddressOf OnCopyPreviewClicked))
        toolbar.Controls.Add(MakeButton("選択した項目を実行", AddressOf OnExecuteClicked))
        toolbar.Controls.Add(MakeButton("元に戻す(直近)", AddressOf OnUndoClicked))
        _watchButton = MakeButton("監視開始", AddressOf OnWatchClicked)
        toolbar.Controls.Add(_watchButton)
        _autoExecuteCheck = New CheckBox With {
            .Text = "監視中に自動実行(移動のみ)", .AutoSize = True,
            .Margin = New Padding(6, 6, 2, 0)}
        toolbar.Controls.Add(_autoExecuteCheck)
        root.Controls.Add(toolbar, 0, 2)

        ' 有料版ボタン(無料版では案内表示のみ)
        _extraToolbar = New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True, .WrapContents = True}
        _btnRuleSets = MakeButton("ルールセット", AddressOf OnRuleSetsClicked)
        _btnDuplicates = MakeButton("重複ファイル検出", AddressOf OnDuplicatesClicked)
        _btnReport = MakeButton("定期レポート", AddressOf OnReportClicked)
        _extraToolbar.Controls.Add(_btnRuleSets)
        _extraToolbar.Controls.Add(_btnDuplicates)
        _extraToolbar.Controls.Add(_btnReport)
        root.Controls.Add(_extraToolbar, 0, 3)

        ' プレビュー一覧
        _grid = New DataGridView With {
            .Dock = DockStyle.Fill,
            .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
            .RowHeadersVisible = False, .SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
        _grid.Columns.Add(New DataGridViewCheckBoxColumn With {
            .Name = "selected", .HeaderText = "実行", .FillWeight = 8})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "kind", .HeaderText = "種類", .FillWeight = 16, .ReadOnly = True})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "source", .HeaderText = "対象", .FillWeight = 34, .ReadOnly = True})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "dest", .HeaderText = "移動先", .FillWeight = 40, .ReadOnly = True})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "reason", .HeaderText = "理由", .FillWeight = 34, .ReadOnly = True})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "size", .HeaderText = "サイズ", .FillWeight = 12, .ReadOnly = True})
        AddHandler _grid.CellValueChanged, AddressOf OnGridCellValueChanged
        AddHandler _grid.CurrentCellDirtyStateChanged,
            Sub()
                If _grid.IsCurrentCellDirty Then _grid.CommitEdit(DataGridViewDataErrorContexts.Commit)
            End Sub
        root.Controls.Add(_grid, 0, 4)

        ' ログ+状態
        Dim bottom As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2}
        bottom.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        bottom.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        _logBox = New TextBox With {
            .Dock = DockStyle.Fill, .Multiline = True, .ReadOnly = True,
            .ScrollBars = ScrollBars.Vertical}
        bottom.Controls.Add(_logBox, 0, 0)
        _statusLabel = New Label With {.AutoSize = True, .Dock = DockStyle.Fill}
        bottom.Controls.Add(_statusLabel, 0, 1)
        root.Controls.Add(bottom, 0, 5)
    End Sub

    Protected Function MakeLabel(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True,
                               .Margin = New Padding(4, 8, 4, 0)}
    End Function

    Protected Function MakeButton(text As String, handler As EventHandler) As Button
        Dim button As New Button With {
            .Text = text, .AutoSize = True, .Margin = New Padding(4, 2, 4, 4),
            .Padding = New Padding(8, 3, 8, 3)}
        AddHandler button.Click, handler
        Return button
    End Function

    ' ---------- 設定 ----------

    Private Sub ApplySettingsToUi()
        _targetBox.Text = _settings.TargetFolder
        _destBox.Text = _settings.DestinationRoot
        _groupingCombo.SelectedIndex = Math.Max(0, Math.Min(2, _settings.Grouping))
        _archiveCheck.Checked = _settings.ArchiveEnabled
        _archiveDays.Value = Math.Max(_archiveDays.Minimum,
                                      Math.Min(_archiveDays.Maximum, _settings.ArchiveAfterDays))
        _emptyCheck.Checked = _settings.IncludeEmptyFolders
        _autoExecuteCheck.Checked = _settings.WatchAutoExecute
        _sameNameCombo.SelectedIndex = Math.Max(0, Math.Min(1, _settings.SameNamePolicy))
    End Sub

    Protected Sub SaveSettingsFromUi()
        _settings.TargetFolder = _targetBox.Text.Trim()
        _settings.DestinationRoot = _destBox.Text.Trim()
        _settings.Grouping = Math.Max(0, _groupingCombo.SelectedIndex)
        _settings.ArchiveEnabled = _archiveCheck.Checked
        _settings.ArchiveAfterDays = CInt(_archiveDays.Value)
        _settings.IncludeEmptyFolders = _emptyCheck.Checked
        _settings.WatchAutoExecute = _autoExecuteCheck.Checked
        _settings.SameNamePolicy = Math.Max(0, _sameNameCombo.SelectedIndex)
        Try
            SettingsStore.SaveSettings(SettingsStore.DefaultSettingsPath(), _settings)
        Catch ex As Exception
            LogMessage($"設定を保存できませんでした: {ex.Message}")
        End Try
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        SaveSettingsFromUi()
        _watcher?.Dispose()
        MyBase.OnFormClosing(e)
    End Sub

    ' ---------- プレビュー/実行/undo ----------

    ''' <summary>スキャン条件を作る。有料版はカスタムルール評価を足す。</summary>
    Protected Overridable Function BuildScanOptions() As ScanOptions
        SaveSettingsFromUi()
        Return _settings.ToScanOptions()
    End Function

    Protected Function CurrentTargetFolder() As String
        Return _targetBox.Text.Trim()
    End Function

    Protected Sub RefreshPreview()
        Dim options = BuildScanOptions()
        _plan = Planner.BuildPlan(options)
        ShowPlan(_plan)
        For Each warning In _plan.Warnings
            LogMessage($"警告: {warning}")
        Next
        SetStatus($"プレビュー: 移動 {_plan.CountOf(PlanKind.MoveFile)}件 / " &
                  $"アーカイブ提案 {_plan.CountOf(PlanKind.ArchiveFile)}件(既定は未選択) / " &
                  $"空フォルダ削除 {_plan.CountOf(PlanKind.RemoveEmptyFolder)}件 / " &
                  $"対象外 {_plan.Skipped.Count}件。内容を確認して実行してください。")
    End Sub

    Protected Sub ShowPlan(plan As CleanupPlan)
        _grid.Rows.Clear()
        For Each item In plan.Items
            Dim rowIndex = _grid.Rows.Add(item.Selected, item.DisplayKind(),
                                          item.SourcePath,
                                          If(item.DestinationPath, ""),
                                          item.Reason,
                                          CategoryClassifier.FormatSize(item.SizeBytes))
            _grid.Rows(rowIndex).Tag = item
        Next
        For Each skipped In plan.Skipped
            Dim rowIndex = _grid.Rows.Add(False, "対象外", skipped.Path, "",
                                          skipped.Reason, "")
            _grid.Rows(rowIndex).Cells("selected").ReadOnly = True
            _grid.Rows(rowIndex).DefaultCellStyle.ForeColor = Drawing.Color.Gray
        Next
    End Sub

    Private Sub OnGridCellValueChanged(sender As Object, e As DataGridViewCellEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex <> 0 Then Return
        Dim item = TryCast(_grid.Rows(e.RowIndex).Tag, PlanItem)
        If item IsNot Nothing Then
            item.Selected = CBool(_grid.Rows(e.RowIndex).Cells("selected").Value)
        End If
    End Sub

    Private Sub OnPreviewClicked(sender As Object, e As EventArgs)
        RefreshPreview()
    End Sub

    Private Sub OnSimpleRulesClicked(sender As Object, e As EventArgs)
        Using form As New SimpleRuleForm(_settings)
            If form.ShowDialog(Me) = DialogResult.OK Then
                SaveSettingsFromUi()
                LogMessage($"振り分けルールを保存しました({_settings.SimpleRules.Count}件)。")
                RefreshPreview()
            End If
        End Using
    End Sub

    Private Sub OnCopyPreviewClicked(sender As Object, e As EventArgs)
        If _plan Is Nothing Then
            MessageBox.Show("先に「プレビュー作成」を押してください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Clipboard.SetText(Planner.FormatPlanPreview(_plan))
        SetStatus("プレビューをクリップボードにコピーしました。")
    End Sub

    Private Sub OnExecuteClicked(sender As Object, e As EventArgs)
        If _plan Is Nothing Then
            MessageBox.Show("先に「プレビュー作成」を押してください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim selected = _plan.SelectedItems()
        If selected.Count = 0 Then
            MessageBox.Show("実行する項目が選択されていません。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim moves = selected.Where(Function(i) i.Kind = PlanKind.MoveFile).Count()
        Dim archives = selected.Where(Function(i) i.Kind = PlanKind.ArchiveFile).Count()
        Dim empties = selected.Where(Function(i) i.Kind = PlanKind.RemoveEmptyFolder).Count()
        Dim recycles = selected.Where(Function(i) i.Kind = PlanKind.RecycleFile).Count()
        Dim confirm = MessageBox.Show(
            $"選択した{selected.Count}件を実行しますか?" & vbLf &
            $"移動 {moves}件 / アーカイブ {archives}件 / " &
            $"空フォルダ削除(ゴミ箱へ) {empties}件 / ゴミ箱へ {recycles}件" & vbLf & vbLf &
            If(_settings.SameNamePolicy = CInt(SameNamePolicy.Skip),
               "上書きはしません。同名ファイルがある項目はスキップします。",
               "上書きはしません。同名の場合は「名前(2)」の形で回避します。") &
            "実行後は「元に戻す(直近)」で移動と空フォルダを戻せます。",
            "実行の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
        If confirm <> DialogResult.Yes Then Return
        ExecuteCurrentPlan()
    End Sub

    Protected Sub ExecuteCurrentPlan()
        If _executing OrElse _plan Is Nothing Then Return
        _executing = True
        Try
            Dim result = _executor.Execute(_plan)
            For Each message In result.Messages
                LogMessage(message)
            Next
            If result.LogPath <> "" Then LogMessage($"操作ログ: {result.LogPath}")
            SetStatus($"実行完了: 成功 {result.Succeeded}件 / 失敗 {result.Failed}件")
        Finally
            _executing = False
        End Try
        RefreshPreview()
    End Sub

    Private Sub OnUndoClicked(sender As Object, e As EventArgs)
        Dim summary = _executor.PeekUndoSummary()
        If summary = "" Then
            MessageBox.Show("元に戻せる操作がありません。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim confirm = MessageBox.Show(
            $"{summary}を元に戻しますか?" & vbLf &
            "移動したファイルは元の場所へ戻し、消した空フォルダは作り直します。" &
            "ゴミ箱へ送ったファイルはゴミ箱から手動で復元してください。",
            "元に戻す確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
        If confirm <> DialogResult.Yes Then Return
        Dim result = _executor.UndoLast()
        For Each message In result.Messages
            LogMessage(message)
        Next
        SetStatus(If(result.NothingToUndo, "元に戻せる操作がありません。",
                     $"元に戻しました: 成功 {result.Succeeded}件 / 失敗 {result.Failed}件"))
        If _plan IsNot Nothing Then RefreshPreview()
    End Sub

    ' ---------- 監視 ----------

    Private Sub OnWatchClicked(sender As Object, e As EventArgs)
        If _watcher IsNot Nothing AndAlso _watcher.IsWatching Then
            _watcher.Dispose()
            _watcher = Nothing
            _watchButton.Text = "監視開始"
            LogMessage("監視を停止しました。")
            Return
        End If
        Dim folder = CurrentTargetFolder()
        Dim validation = Planner.ValidateTargetFolder(folder)
        If validation <> "" Then
            MessageBox.Show(validation, "確認", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        SaveSettingsFromUi()
        _watcher = New FolderWatcher()
        AddHandler _watcher.ChangedDetected, AddressOf OnWatcherChanged
        Try
            _watcher.Start(folder)
        Catch ex As Exception
            MessageBox.Show($"監視を開始できませんでした: {ex.Message}", "エラー",
                            MessageBoxButtons.OK, MessageBoxIcon.Error)
            _watcher.Dispose()
            _watcher = Nothing
            Return
        End Try
        _watchButton.Text = "監視停止"
        LogMessage($"監視を開始しました: {folder}" &
                   If(_autoExecuteCheck.Checked,
                      "(自動実行ON: 移動のみ自動で実行します)",
                      "(自動実行OFF: プレビューの更新のみ)"))
        RefreshPreview()
    End Sub

    Private Sub OnWatcherChanged(folder As String)
        If IsDisposed OrElse Not IsHandleCreated Then Return
        BeginInvoke(Sub()
                        If _executing Then Return
                        LogMessage("フォルダの変化を検出しました。プレビューを更新します。")
                        RefreshPreview()
                        If _autoExecuteCheck.Checked AndAlso _plan IsNot Nothing Then
                            ' 自動実行は移動のみ。アーカイブ提案と空フォルダ削除は
                            ' ユーザーの確認なしには実行しない。
                            Dim hasMoves = _plan.Items.Any(
                                Function(i) i.Kind = PlanKind.MoveFile AndAlso i.Selected)
                            If hasMoves Then
                                For Each item In _plan.Items
                                    If item.Kind <> PlanKind.MoveFile Then item.Selected = False
                                Next
                                LogMessage("自動実行: 移動項目だけを実行します。")
                                ExecuteCurrentPlan()
                            End If
                        End If
                    End Sub)
    End Sub

    ' ---------- フォルダ選択 ----------

    Private Sub OnBrowseTarget(sender As Object, e As EventArgs)
        Dim picked = PickFolder(_targetBox.Text)
        If picked <> "" Then _targetBox.Text = picked
    End Sub

    Private Sub OnBrowseDest(sender As Object, e As EventArgs)
        Dim picked = PickFolder(_destBox.Text)
        If picked <> "" Then _destBox.Text = picked
    End Sub

    Private Sub OnUseDownloads(sender As Object, e As EventArgs)
        _targetBox.Text = SettingsStore.DefaultDownloadFolder()
    End Sub

    Private Function PickFolder(initial As String) As String
        Using dialog As New FolderBrowserDialog()
            dialog.Description = "フォルダを選択してください"
            If Directory.Exists(initial) Then dialog.SelectedPath = initial
            If dialog.ShowDialog(Me) = DialogResult.OK Then Return dialog.SelectedPath
        End Using
        Return ""
    End Function

    ' ---------- 有料版機能(無料版は案内のみ) ----------

    Protected Overridable Sub OnRuleSetsClicked(sender As Object, e As EventArgs)
        ShowProOnly("複数ルールセット")
    End Sub

    Protected Overridable Sub OnDuplicatesClicked(sender As Object, e As EventArgs)
        ShowProOnly("重複ファイル検出")
    End Sub

    Protected Overridable Sub OnReportClicked(sender As Object, e As EventArgs)
        ShowProOnly("定期レポート")
    End Sub

    Protected Sub ShowProOnly(featureName As String)
        MessageBox.Show(EditionGate.ProOnlyMessage(featureName), "有料版の機能",
                        MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    ' ---------- 共通 ----------

    Protected Sub LogMessage(message As String)
        _logBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{vbLf}")
    End Sub

    Protected Sub SetStatus(message As String)
        _statusLabel.Text = message
    End Sub

End Class
