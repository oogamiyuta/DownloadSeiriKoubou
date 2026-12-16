Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>
''' ゴミ箱への送付。削除は必ずここ経由で、完全削除は行わない。
''' selftestでは一時フォルダへ退避する偽実装に差し替える。
''' </summary>
Public Interface IRecycleBin
    Sub SendFile(path As String)
    Sub SendDirectory(path As String)
End Interface

''' <summary>Windowsのゴミ箱へ送る実装(復元はエクスプローラーのゴミ箱から可能)。</summary>
Public Class WindowsRecycleBin
    Implements IRecycleBin

    Public Sub SendFile(path As String) Implements IRecycleBin.SendFile
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
    End Sub

    Public Sub SendDirectory(path As String) Implements IRecycleBin.SendDirectory
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
    End Sub
End Class

''' <summary>
''' プレビューで選ばれた項目だけを実行し、操作ログを保存する。
''' 「元に戻す」は直近の操作ログを逆順にたどって移動を戻し、
''' 消した空フォルダを作り直す。ゴミ箱へ送ったファイルは
''' ゴミ箱からの手動復元になる(ログに明記する)。
''' </summary>
Public Class PlanExecutor

    Private ReadOnly _recycleBin As IRecycleBin
    Private ReadOnly _logDirectory As String

    Public Sub New(Optional recycleBin As IRecycleBin = Nothing,
                   Optional logDirectory As String = Nothing)
        _recycleBin = If(recycleBin, New WindowsRecycleBin())
        _logDirectory = If(String.IsNullOrEmpty(logDirectory),
                           SettingsStore.LogDirectory(), logDirectory)
    End Sub

    Public ReadOnly Property LogDirectory As String
        Get
            Return _logDirectory
        End Get
    End Property

    ''' <summary>選択済み項目を実行する。1件失敗しても残りは続ける。</summary>
    Public Function Execute(plan As CleanupPlan) As ExecutionResult
        Dim result As New ExecutionResult()
        Dim validation = Planner.ValidateTargetFolder(plan.TargetFolder)
        If validation <> "" Then
            result.Failed += 1
            result.Messages.Add(validation)
            Return result
        End If

        Dim log As New OperationLog With {
            .Id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"),
            .CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            .TargetFolder = plan.TargetFolder}

        For Each item In plan.SelectedItems()
            Dim entry As New OperationEntry With {
                .Kind = KindName(item.Kind),
                .SourcePath = item.SourcePath,
                .DestinationPath = item.DestinationPath,
                .Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")}
            Try
                ExecuteItem(plan, item, entry)
                entry.Status = "done"
                result.Succeeded += 1
                result.Messages.Add($"完了: {item.DisplayKind()} {Path.GetFileName(item.SourcePath)}")
            Catch ex As Exception
                entry.Status = "failed"
                entry.Message = ex.Message
                result.Failed += 1
                result.Messages.Add($"失敗: {item.DisplayKind()} {item.SourcePath} ({ex.Message})")
            End Try
            log.Entries.Add(entry)
        Next

        If log.Entries.Count > 0 Then
            result.LogPath = SaveLog(log)
        End If
        Return result
    End Function

    Private Sub ExecuteItem(plan As CleanupPlan, item As PlanItem, entry As OperationEntry)
        ' 対象フォルダの外にあるものは触らない(改ざんされた計画への防御)
        If Not Planner.IsUnder(item.SourcePath, plan.TargetFolder) OrElse
           String.Equals(Planner.TrimEndSeparator(Path.GetFullPath(item.SourcePath)),
                         Planner.TrimEndSeparator(Path.GetFullPath(plan.TargetFolder)),
                         StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidOperationException("対象フォルダ外の項目のため実行しません。")
        End If

        Select Case item.Kind
            Case PlanKind.MoveFile, PlanKind.ArchiveFile
                If Not File.Exists(item.SourcePath) Then
                    Throw New FileNotFoundException("移動元が見つかりません(既に移動済み?)", item.SourcePath)
                End If
                If String.IsNullOrWhiteSpace(item.DestinationPath) Then
                    Throw New InvalidOperationException("移動先が指定されていません。")
                End If
                EnsureUnchangedSincePreview(item)
                EnsureNotInUse(item.SourcePath)
                If CategoryClassifier.HasIncompleteCompanion(item.SourcePath) Then
                    Throw New InvalidOperationException(
                        "同名のダウンロード途中ファイルがあるためスキップしました。完了後に再度プレビューしてください。")
                End If
                Dim destDir = Path.GetDirectoryName(Path.GetFullPath(item.DestinationPath))
                Directory.CreateDirectory(destDir)
                ' プレビュー後に同名ファイルができていたら上書きしない。
                ' スキップ設定なら回避移動もせず、この項目だけ中止する。
                If (File.Exists(item.DestinationPath) OrElse
                    Directory.Exists(item.DestinationPath)) AndAlso
                   plan.SameNamePolicy = SameNamePolicy.Skip Then
                    Throw New InvalidOperationException(
                        "移動先に同名ファイルがあるためスキップしました(上書きしません)。")
                End If
                Dim actualDest = Planner.UniquifyDestination(item.DestinationPath)
                File.Move(item.SourcePath, actualDest)
                entry.DestinationPath = actualDest
                If Not String.Equals(actualDest, item.DestinationPath,
                                     StringComparison.OrdinalIgnoreCase) Then
                    entry.Message = $"同名回避のため {Path.GetFileName(actualDest)} として移動"
                End If

            Case PlanKind.RemoveEmptyFolder
                If Not Directory.Exists(item.SourcePath) Then
                    Throw New DirectoryNotFoundException("空フォルダが見つかりません(既に削除済み?)")
                End If
                If (File.GetAttributes(item.SourcePath) And
                    FileAttributes.ReparsePoint) <> 0 Then
                    Throw New InvalidOperationException("リンク先のフォルダは削除しません。")
                End If
                ' 実行直前に再確認: 中身が増えていたら消さない
                If Directory.EnumerateFileSystemEntries(item.SourcePath).Any() Then
                    Throw New InvalidOperationException("中身が増えたため削除を中止しました。再度プレビューしてください。")
                End If
                _recycleBin.SendDirectory(item.SourcePath)
                entry.DestinationPath = ""
                entry.Message = "ゴミ箱へ送りました(undoでは空フォルダを作り直します)"

            Case PlanKind.RecycleFile
                If Not File.Exists(item.SourcePath) Then
                    Throw New FileNotFoundException("ファイルが見つかりません(既に削除済み?)", item.SourcePath)
                End If
                EnsureUnchangedSincePreview(item)
                EnsureNotInUse(item.SourcePath)
                _recycleBin.SendFile(item.SourcePath)
                entry.DestinationPath = ""
                entry.Message = "ゴミ箱へ送りました(復元はゴミ箱から手動で行ってください)"

            Case Else
                Throw New InvalidOperationException($"未知の項目種類です: {item.Kind}")
        End Select
    End Sub

    ''' <summary>プレビュー後に内容が変わったファイルは実行しない。</summary>
    Private Shared Sub EnsureUnchangedSincePreview(item As PlanItem)
        If item.ModifiedAt = DateTime.MinValue Then Return
        Dim info As New FileInfo(item.SourcePath)
        If info.Length <> item.SizeBytes OrElse info.LastWriteTime <> item.ModifiedAt Then
            Throw New InvalidOperationException(
                "プレビュー後にファイルが変更されたためスキップしました。再度プレビューしてください。")
        End If
    End Sub

    Private Shared Sub EnsureNotInUse(path As String)
        Dim reason As String = ""
        If FileSafety.IsInUse(path, reason) Then
            Throw New InvalidOperationException(
                "使用中のためスキップしました。閉じてから再度プレビューしてください。")
        End If
    End Sub

    ''' <summary>直近1回分undoの対象件数の説明(確認ダイアログ用)。</summary>
    Public Function PeekUndoSummary() As String
        Dim logPath = FindLatestUndoableLogPath()
        If logPath = "" Then Return ""
        Dim log = LoadLog(logPath)
        If log Is Nothing Then Return ""
        Dim count = log.Entries.Where(
            Function(e) e.Status = "done" OrElse e.Status = "undo-failed").Count()
        Return $"直近の実行({log.CreatedAt})の{count}件"
    End Function

    ''' <summary>直近の未undo操作ログを元に戻す。</summary>
    Public Function UndoLast() As UndoResult
        Dim result As New UndoResult()
        Dim logPath = FindLatestUndoableLogPath()
        If logPath = "" Then
            result.NothingToUndo = True
            result.Messages.Add("元に戻せる操作ログがありません。")
            Return result
        End If
        result.LogPath = logPath
        Dim log = LoadLog(logPath)
        If log Is Nothing Then
            result.Failed += 1
            result.Messages.Add($"操作ログを読めませんでした: {logPath}")
            Return result
        End If

        For i = log.Entries.Count - 1 To 0 Step -1
            Dim entry = log.Entries(i)
            If entry.Status <> "done" AndAlso entry.Status <> "undo-failed" Then Continue For
            If entry.Kind = "recycle-file" Then
                ' ゴミ箱送付は自動では戻せない。失敗として残すと
                ' それより前の操作までundoできなくなるため、対象外として確定する。
                entry.Status = "undo-skipped"
                entry.Message = "ゴミ箱へ送ったファイルはゴミ箱から手動で復元してください。"
                result.Messages.Add($"対象外: {Path.GetFileName(entry.SourcePath)}(ゴミ箱から手動復元)")
                Continue For
            End If
            Try
                UndoEntry(entry)
                entry.Status = "undone"
                result.Succeeded += 1
                result.Messages.Add($"復元: {Path.GetFileName(entry.SourcePath)}")
            Catch ex As Exception
                entry.Status = "undo-failed"
                entry.Message = ex.Message
                result.Failed += 1
                result.Messages.Add($"復元失敗: {entry.SourcePath} ({ex.Message})")
            End Try
        Next

        ' 失敗が残る間は完了扱いにせず、原因を直して再試行できるようにする
        If result.Failed = 0 Then
            log.UndoneAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        Else
            result.Messages.Add("戻せなかった項目があります。原因を直してから、もう一度「元に戻す(直近)」を押すと再試行できます。")
        End If
        SaveLogTo(logPath, log)
        Return result
    End Function

    Private Sub UndoEntry(entry As OperationEntry)
        Select Case entry.Kind
            Case "move", "archive"
                If Not File.Exists(entry.DestinationPath) Then
                    Throw New FileNotFoundException("移動先のファイルが見つかりません。", entry.DestinationPath)
                End If
                Dim sourceDir = Path.GetDirectoryName(Path.GetFullPath(entry.SourcePath))
                Directory.CreateDirectory(sourceDir)
                Dim actualSource = Planner.UniquifyDestination(entry.SourcePath)
                File.Move(entry.DestinationPath, actualSource)
                If Not String.Equals(actualSource, entry.SourcePath,
                                     StringComparison.OrdinalIgnoreCase) Then
                    entry.Message = $"同名回避のため {Path.GetFileName(actualSource)} として復元"
                End If
            Case "remove-empty-folder"
                Directory.CreateDirectory(entry.SourcePath)
            Case "recycle-file"
                Throw New InvalidOperationException(
                    "ゴミ箱へ送ったファイルは自動で戻せません。ゴミ箱から手動で復元してください。")
            Case Else
                Throw New InvalidOperationException($"未知の操作です: {entry.Kind}")
        End Select
    End Sub

    Public Shared Function KindName(kind As PlanKind) As String
        Select Case kind
            Case PlanKind.MoveFile : Return "move"
            Case PlanKind.ArchiveFile : Return "archive"
            Case PlanKind.RemoveEmptyFolder : Return "remove-empty-folder"
            Case PlanKind.RecycleFile : Return "recycle-file"
            Case Else : Return kind.ToString()
        End Select
    End Function

    ' ---------- 操作ログの保存/読み込み ----------

    Public Function SaveLog(log As OperationLog) As String
        Directory.CreateDirectory(_logDirectory)
        Dim logPath = Path.Combine(_logDirectory, $"operation-{log.Id}.json")
        SaveLogTo(logPath, log)
        Return logPath
    End Function

    Public Shared Sub SaveLogTo(path As String, log As OperationLog)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(IO.Path.GetFullPath(path)))
        File.WriteAllText(path,
                          JsonSerializer.Serialize(log, SettingsStore.JsonOptions),
                          New UTF8Encoding(False))
    End Sub

    Public Shared Function LoadLog(path As String) As OperationLog
        Try
            Return JsonSerializer.Deserialize(Of OperationLog)(
                File.ReadAllText(path, Encoding.UTF8), SettingsStore.JsonOptions)
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>まだundoしていない最新の操作ログのパス。なければ空文字。</summary>
    Public Function FindLatestUndoableLogPath() As String
        If Not Directory.Exists(_logDirectory) Then Return ""
        Dim candidates = Directory.GetFiles(_logDirectory, "operation-*.json").
            OrderByDescending(Function(p) p, StringComparer.OrdinalIgnoreCase)
        For Each candidate In candidates
            Dim log = LoadLog(candidate)
            If log IsNot Nothing AndAlso String.IsNullOrEmpty(log.UndoneAt) AndAlso
               log.Entries.Any(Function(e) e.Status = "done" OrElse
                                            e.Status = "undo-failed") Then
                Return candidate
            End If
        Next
        Return ""
    End Function

    ''' <summary>最近の操作ログを新しい順に読む(レポート用)。</summary>
    Public Function LoadRecentLogs(maxCount As Integer) As List(Of OperationLog)
        Dim logs As New List(Of OperationLog)
        If Not Directory.Exists(_logDirectory) Then Return logs
        For Each path In Directory.GetFiles(_logDirectory, "operation-*.json").
                OrderByDescending(Function(p) p, StringComparer.OrdinalIgnoreCase).
                Take(Math.Max(0, maxCount))
            Dim log = LoadLog(path)
            If log IsNot Nothing Then logs.Add(log)
        Next
        Return logs
    End Function

End Class
