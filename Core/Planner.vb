Imports System.IO
Imports System.Text

''' <summary>
''' 実行前プレビューを作る。ここではファイルを一切変更しない。
'''
''' 安全設計:
''' - 対象はフォルダ直下のファイルだけ(振り分け済みサブフォルダは触らない)
''' - ドライブ直下・Windows・Program Files・ユーザープロファイル直下は対象外
''' - ダウンロード途中(.crdownload等)・隠し/システム・リンクは対象外で理由表示
''' - 同名ファイルは上書きせず「名前(2).拡張子」に回避した先をプレビューに出す
''' - アーカイブ提案は既定で未選択(ユーザーが選んだ分だけ実行される)
''' - 空フォルダは中身が空のものだけ。振り分け先カテゴリフォルダは除く
''' </summary>
Public Module Planner

    ''' <summary>対象フォルダとして安全か。問題があれば理由、なければ空文字。</summary>
    Public Function ValidateTargetFolder(folder As String) As String
        If String.IsNullOrWhiteSpace(folder) Then Return "対象フォルダが指定されていません。"
        Dim full As String
        Try
            full = Path.GetFullPath(folder.Trim())
        Catch ex As Exception
            Return $"対象フォルダのパスが不正です: {ex.Message}"
        End Try
        If Not Directory.Exists(full) Then Return $"対象フォルダが存在しません: {full}"

        Dim root = Path.GetPathRoot(full)
        If String.Equals(TrimEndSeparator(full), TrimEndSeparator(root),
                         StringComparison.OrdinalIgnoreCase) Then
            Return "ドライブ直下は整理対象にできません。ダウンロードフォルダ等を指定してください。"
        End If

        Dim guarded As New List(Of String)
        For Each special In {Environment.SpecialFolder.Windows,
                             Environment.SpecialFolder.System,
                             Environment.SpecialFolder.ProgramFiles,
                             Environment.SpecialFolder.ProgramFilesX86,
                             Environment.SpecialFolder.UserProfile}
            Dim p = Environment.GetFolderPath(special)
            If Not String.IsNullOrEmpty(p) Then guarded.Add(p)
        Next
        For Each g In guarded
            If String.Equals(TrimEndSeparator(full), TrimEndSeparator(Path.GetFullPath(g)),
                             StringComparison.OrdinalIgnoreCase) Then
                Return $"システムフォルダは整理対象にできません: {full}"
            End If
        Next
        Return ""
    End Function

    Public Function TrimEndSeparator(value As String) As String
        If String.IsNullOrEmpty(value) Then Return value
        Dim trimmed = value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        Return If(trimmed = "", value, trimmed)
    End Function

    ''' <summary>childがparent配下(または同一)か。</summary>
    Public Function IsUnder(child As String, parent As String) As Boolean
        Dim c = TrimEndSeparator(Path.GetFullPath(child))
        Dim p = TrimEndSeparator(Path.GetFullPath(parent))
        Return String.Equals(c, p, StringComparison.OrdinalIgnoreCase) OrElse
               c.StartsWith(p & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>プレビューを作成する。エラー時はWarningsに理由を入れて返す。</summary>
    Public Function BuildPlan(options As ScanOptions) As CleanupPlan
        Dim plan As New CleanupPlan With {
            .TargetFolder = If(options.TargetFolder, ""),
            .DestinationRoot = options.EffectiveDestinationRoot(),
            .SameNamePolicy = options.SameNamePolicy,
            .CreatedAt = options.Now()}

        Dim errorMessage = ValidateTargetFolder(options.TargetFolder)
        If errorMessage <> "" Then
            plan.Warnings.Add(errorMessage)
            Return plan
        End If

        Dim target = TrimEndSeparator(Path.GetFullPath(options.TargetFolder.Trim()))
        Dim destRoot = TrimEndSeparator(Path.GetFullPath(options.EffectiveDestinationRoot().Trim()))
        plan.TargetFolder = target
        plan.DestinationRoot = destRoot
        Dim now = options.Now()
        Dim plannedDestinations As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

        ' --- 直下のファイルの振り分け ---
        Dim files As String()
        Try
            files = Directory.GetFiles(target)
        Catch ex As Exception
            plan.Warnings.Add($"対象フォルダを読めませんでした: {ex.Message}")
            Return plan
        End Try
        Array.Sort(files, StringComparer.OrdinalIgnoreCase)

        For Each filePath In files
            Dim info As FileInfo
            Try
                info = New FileInfo(filePath)
            Catch ex As Exception
                plan.Skipped.Add(New SkippedItem With {.Path = filePath, .Reason = $"読めません: {ex.Message}"})
                Continue For
            End Try

            If (info.Attributes And FileAttributes.ReparsePoint) <> 0 Then
                plan.Skipped.Add(New SkippedItem With {.Path = filePath, .Reason = "リンク(シンボリックリンク等)のため対象外"})
                Continue For
            End If
            If (info.Attributes And (FileAttributes.Hidden Or FileAttributes.System)) <> 0 Then
                plan.Skipped.Add(New SkippedItem With {.Path = filePath, .Reason = "隠し/システムファイルのため対象外"})
                Continue For
            End If
            If CategoryClassifier.IsIncompleteDownload(info.Name) Then
                plan.Skipped.Add(New SkippedItem With {.Path = filePath, .Reason = "ダウンロード途中の可能性があるため対象外"})
                Continue For
            End If
            If CategoryClassifier.HasIncompleteCompanion(filePath) Then
                plan.Skipped.Add(New SkippedItem With {
                    .Path = filePath,
                    .Reason = "同名のダウンロード途中ファイルがあるため、完了まで対象外"})
                Continue For
            End If
            Dim inUseReason As String = ""
            If FileSafety.IsInUse(filePath, inUseReason) Then
                plan.Skipped.Add(New SkippedItem With {.Path = filePath, .Reason = inUseReason})
                Continue For
            End If

            Dim item = BuildFileItem(info, target, destRoot, options, now, plan.Warnings)
            If item Is Nothing Then
                plan.Skipped.Add(New SkippedItem With {.Path = filePath, .Reason = "既に振り分け先にあるため対象外"})
                Continue For
            End If
            Dim collides = File.Exists(item.DestinationPath) OrElse
                           Directory.Exists(item.DestinationPath) OrElse
                           plannedDestinations.Contains(item.DestinationPath)
            If collides AndAlso options.SameNamePolicy = SameNamePolicy.Skip Then
                plan.Skipped.Add(New SkippedItem With {
                    .Path = filePath,
                    .Reason = $"移動先に同名ファイルがあるためスキップ(上書きしません): {item.DestinationPath}"})
                Continue For
            End If
            If collides Then
                item.DestinationPath = UniquifyDestination(item.DestinationPath, plannedDestinations)
                item.Reason &= $" / 同名回避のため {Path.GetFileName(item.DestinationPath)} として移動"
            End If
            plannedDestinations.Add(item.DestinationPath)
            plan.Items.Add(item)
        Next

        ' --- 空フォルダ ---
        If options.IncludeEmptyFolders Then
            Dim protectedNames = If(options.SimpleRules, New List(Of SimpleSortRule)).
                Where(Function(r) r.Enabled AndAlso r.Validate() = "").
                Select(Function(r) r.DestinationSubfolder.Trim().
                    Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)(0)).
                ToList()
            For Each dirPath In FindEmptyFolders(target, destRoot, protectedNames)
                plan.Items.Add(New PlanItem With {
                    .Kind = PlanKind.RemoveEmptyFolder,
                    .SourcePath = dirPath,
                    .DestinationPath = "",
                    .Category = "空フォルダ",
                    .Reason = "中身が空のフォルダ(ゴミ箱へ送ります)",
                    .SizeBytes = 0,
                    .ModifiedAt = SafeLastWriteTime(dirPath),
                    .Selected = True})
            Next
        End If

        ' 移動 -> アーカイブ提案 -> 空フォルダ削除(深い順)の順に並べる
        plan.Items = plan.Items.
            OrderBy(Function(i) KindOrder(i.Kind)).
            ThenByDescending(Function(i) If(i.Kind = PlanKind.RemoveEmptyFolder,
                                           i.SourcePath.Length, 0)).
            ThenBy(Function(i) i.Category, StringComparer.OrdinalIgnoreCase).
            ThenBy(Function(i) i.SourcePath, StringComparer.OrdinalIgnoreCase).
            ToList()
        Return plan
    End Function

    Private Function KindOrder(kind As PlanKind) As Integer
        Select Case kind
            Case PlanKind.MoveFile : Return 0
            Case PlanKind.ArchiveFile : Return 1
            Case PlanKind.RecycleFile : Return 2
            Case PlanKind.RemoveEmptyFolder : Return 3
            Case Else : Return 9
        End Select
    End Function

    Private Function BuildFileItem(info As FileInfo, target As String, destRoot As String,
                                   options As ScanOptions, now As DateTime,
                                   warnings As List(Of String)) As PlanItem
        ' 有料版カスタムルールが最優先
        If options.CustomRuleEvaluator IsNot Nothing Then
            Dim match = options.CustomRuleEvaluator(info)
            If match IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(match.DestinationFolder) Then
                Dim fullyQualified = Path.IsPathFullyQualified(match.DestinationFolder)
                Dim rootedButRelative = Path.IsPathRooted(match.DestinationFolder) AndAlso
                                        Not fullyQualified
                Dim destDir = If(fullyQualified,
                                 Path.GetFullPath(match.DestinationFolder),
                                 Path.GetFullPath(Path.Combine(destRoot, match.DestinationFolder)))
                If rootedButRelative OrElse
                   (Not fullyQualified AndAlso Not IsUnder(destDir, destRoot)) Then
                    ' 相対指定が振り分け先ルートの外へ出るルールは適用せず、基本ルールに落とす
                    warnings.Add($"ルール「{match.RuleName}」の振り分け先が振り分け先ルートの外のため、" &
                                 $"「{info.Name}」には基本ルールを適用しました。")
                Else
                If String.Equals(TrimEndSeparator(destDir), target, StringComparison.OrdinalIgnoreCase) Then
                    Return Nothing
                End If
                Return New PlanItem With {
                    .Kind = PlanKind.MoveFile,
                    .SourcePath = info.FullName,
                    .DestinationPath = Path.Combine(destDir, info.Name),
                    .Category = If(match.RuleName, "カスタムルール"),
                    .Reason = If(String.IsNullOrEmpty(match.Reason),
                                 $"ルール「{match.RuleName}」に一致", match.Reason),
                    .SizeBytes = info.Length,
                    .ModifiedAt = info.LastWriteTime,
                    .Selected = True}
                End If
            End If
        End If

        ' 共通の簡単ルール(拡張子・キーワード)。有料版ルールセットの次に評価する
        If options.SimpleRules IsNot Nothing Then
            For Each rule In options.SimpleRules
                If Not rule.Matches(info) Then Continue For
                Dim ruleDestDir = Path.GetFullPath(
                    Path.Combine(destRoot, rule.DestinationSubfolder.Trim()))
                If Not IsUnder(ruleDestDir, destRoot) Then
                    warnings.Add($"簡単ルール「{rule.Name}」の振り分け先が振り分け先ルートの外のため、" &
                                 $"「{info.Name}」には適用しませんでした。")
                    Continue For
                End If
                If String.Equals(TrimEndSeparator(ruleDestDir), target,
                                 StringComparison.OrdinalIgnoreCase) Then
                    Return Nothing
                End If
                Dim conditions As New List(Of String)
                If rule.ExtensionList().Count > 0 Then
                    conditions.Add($"拡張子={rule.Extensions.Trim()}")
                End If
                If Not String.IsNullOrWhiteSpace(rule.Keyword) Then
                    conditions.Add($"名前に「{rule.Keyword.Trim()}」を含む")
                End If
                Return New PlanItem With {
                    .Kind = PlanKind.MoveFile,
                    .SourcePath = info.FullName,
                    .DestinationPath = Path.Combine(ruleDestDir, info.Name),
                    .Category = If(String.IsNullOrWhiteSpace(rule.Name),
                                   "振り分けルール", rule.Name.Trim()),
                    .Reason = $"簡単ルールに一致({String.Join(" / ", conditions)})",
                    .SizeBytes = info.Length,
                    .ModifiedAt = info.LastWriteTime,
                    .Selected = True}
            Next
        End If

        Dim ageDays = (now - info.LastWriteTime).TotalDays
        If options.ArchiveEnabled AndAlso ageDays >= Math.Max(1, options.ArchiveAfterDays) Then
            Dim destDir = Path.Combine(destRoot, CategoryClassifier.ArchiveFolderName,
                                       info.LastWriteTime.ToString("yyyy-MM"))
            Return New PlanItem With {
                .Kind = PlanKind.ArchiveFile,
                .SourcePath = info.FullName,
                .DestinationPath = Path.Combine(destDir, info.Name),
                .Category = CategoryClassifier.ArchiveFolderName,
                .Reason = $"最終更新から{Math.Floor(ageDays)}日経過({options.ArchiveAfterDays}日以上)のためアーカイブ提案",
                .SizeBytes = info.Length,
                .ModifiedAt = info.LastWriteTime,
                .Selected = False}
        End If

        Dim category = CategoryClassifier.CategoryFor(info.Name)
        Dim categoryDir = Path.Combine(destRoot, category)
        Dim dateFolder = CategoryClassifier.DateFolderName(info.LastWriteTime, options.Grouping)
        If dateFolder <> "" Then categoryDir = Path.Combine(categoryDir, dateFolder)
        Return New PlanItem With {
            .Kind = PlanKind.MoveFile,
            .SourcePath = info.FullName,
            .DestinationPath = Path.Combine(categoryDir, info.Name),
            .Category = category,
            .Reason = $"拡張子「{Path.GetExtension(info.Name)}」は{category}カテゴリ",
            .SizeBytes = info.Length,
            .ModifiedAt = info.LastWriteTime,
            .Selected = True}
    End Function

    ''' <summary>
    ''' 空フォルダ一覧(深い順)。振り分け先配下とカテゴリフォルダは除く。
    ''' 「空のサブフォルダだけを含むフォルダ」も、まとめて消せるよう含める。
    ''' </summary>
    Public Function FindEmptyFolders(target As String, destRoot As String,
                                     Optional extraProtectedNames As IEnumerable(Of String) = Nothing) As List(Of String)
        Dim result As New List(Of String)
        Dim categoryNames As New HashSet(Of String)(
            CategoryClassifier.AllCategoryNames(), StringComparer.OrdinalIgnoreCase)
        If extraProtectedNames IsNot Nothing Then
            For Each protectedName In extraProtectedNames
                If Not String.IsNullOrWhiteSpace(protectedName) Then
                    categoryNames.Add(protectedName.Trim())
                End If
            Next
        End If
        Dim memo As New Dictionary(Of String, Boolean)(StringComparer.OrdinalIgnoreCase)

        Dim isExcluded As Func(Of String, Boolean) =
            Function(dirPath)
                ' 振り分け先が対象配下のサブフォルダなら、その配下は触らない
                If Not String.Equals(TrimEndSeparator(destRoot), TrimEndSeparator(target),
                                     StringComparison.OrdinalIgnoreCase) AndAlso
                   IsUnder(dirPath, destRoot) Then
                    Return True
                End If
                ' 振り分け先=対象のときは直下のカテゴリ/アーカイブ配下を除く
                If String.Equals(TrimEndSeparator(destRoot), TrimEndSeparator(target),
                                 StringComparison.OrdinalIgnoreCase) Then
                    Dim relative = dirPath.Substring(TrimEndSeparator(target).Length).
                        TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    Dim first = relative.Split(Path.DirectorySeparatorChar,
                                               Path.AltDirectorySeparatorChar)(0)
                    If categoryNames.Contains(first) Then Return True
                End If
                Return False
            End Function

        Dim isEffectivelyEmpty As Func(Of String, Boolean) = Nothing
        isEffectivelyEmpty =
            Function(dirPath)
                Dim cached As Boolean
                If memo.TryGetValue(dirPath, cached) Then Return cached
                memo(dirPath) = False ' 循環防止の仮置き
                Dim empty = False
                Try
                    Dim attrs = File.GetAttributes(dirPath)
                    If (attrs And FileAttributes.ReparsePoint) = 0 AndAlso
                       (attrs And (FileAttributes.Hidden Or FileAttributes.System)) = 0 AndAlso
                       Not isExcluded(dirPath) Then
                        empty = True
                        For Each entry In Directory.EnumerateFileSystemEntries(dirPath)
                            If Directory.Exists(entry) Then
                                If Not isEffectivelyEmpty(entry) Then
                                    empty = False
                                    Exit For
                                End If
                            Else
                                empty = False
                                Exit For
                            End If
                        Next
                    End If
                Catch
                    empty = False
                End Try
                memo(dirPath) = empty
                Return empty
            End Function

        ' 読めないサブフォルダがあっても、他の枝の走査を止めない
        Dim stack As New Stack(Of String)
        stack.Push(target)
        While stack.Count > 0
            Dim current = stack.Pop()
            Dim subDirs As String() = {}
            Try
                subDirs = Directory.GetDirectories(current)
            Catch
                Continue While
            End Try
            For Each dirPath In subDirs
                If isEffectivelyEmpty(dirPath) Then result.Add(dirPath)
                ' リンク(ジャンクション等)の先や隠し/システム、振り分け先配下へは降りない。
                ' 降りると対象フォルダ外の空フォルダが計画に入ってしまうため。
                Try
                    Dim attrs = File.GetAttributes(dirPath)
                    If (attrs And (FileAttributes.ReparsePoint Or FileAttributes.Hidden Or
                                   FileAttributes.System)) = 0 AndAlso
                       Not isExcluded(dirPath) Then
                        stack.Push(dirPath)
                    End If
                Catch
                    ' 読めないフォルダへは降りない
                End Try
            Next
        End While
        Return result.OrderByDescending(Function(p) p.Length).ToList()
    End Function

    ''' <summary>
    ''' 移動先が既存ファイル/計画済み移動先とぶつかる場合、
    ''' 「名前(2).拡張子」の形で空いている名前を返す。上書きはしない。
    ''' </summary>
    Public Function UniquifyDestination(destinationPath As String,
                                        Optional planned As HashSet(Of String) = Nothing) As String
        If Not File.Exists(destinationPath) AndAlso Not Directory.Exists(destinationPath) AndAlso
           (planned Is Nothing OrElse Not planned.Contains(destinationPath)) Then
            Return destinationPath
        End If
        Dim dir = Path.GetDirectoryName(destinationPath)
        Dim baseName = Path.GetFileNameWithoutExtension(destinationPath)
        Dim ext = Path.GetExtension(destinationPath)
        For n = 2 To 9999
            Dim candidate = Path.Combine(dir, $"{baseName}({n}){ext}")
            If Not File.Exists(candidate) AndAlso Not Directory.Exists(candidate) AndAlso
               (planned Is Nothing OrElse Not planned.Contains(candidate)) Then
                Return candidate
            End If
        Next
        Return Path.Combine(dir, $"{baseName}({DateTime.Now:yyyyMMddHHmmss}){ext}")
    End Function

    Private Function SafeLastWriteTime(path As String) As DateTime
        Try
            Return Directory.GetLastWriteTime(path)
        Catch
            Return DateTime.MinValue
        End Try
    End Function

    ''' <summary>プレビューをテキスト化する(サンプル・レポート・ログ用)。</summary>
    Public Function FormatPlanPreview(plan As CleanupPlan) As String
        Dim sb As New StringBuilder()
        sb.AppendLine($"ダウンロード整理工房 プレビュー({EditionGate.DisplayName})")
        sb.AppendLine($"対象: {plan.TargetFolder}")
        sb.AppendLine($"振り分け先: {plan.DestinationRoot}")
        sb.AppendLine($"作成日時: {plan.CreatedAt:yyyy-MM-dd HH:mm:ss}")
        sb.AppendLine($"同名ファイルの扱い: " &
                      If(plan.SameNamePolicy = SameNamePolicy.Skip,
                         "スキップ(上書きしない)", "名前(2)に回避して移動"))
        sb.AppendLine($"移動 {plan.CountOf(PlanKind.MoveFile)}件 / " &
                      $"アーカイブ提案 {plan.CountOf(PlanKind.ArchiveFile)}件 / " &
                      $"空フォルダ削除 {plan.CountOf(PlanKind.RemoveEmptyFolder)}件 / " &
                      $"対象外 {plan.Skipped.Count}件")
        sb.AppendLine()
        For Each item In plan.Items
            Dim mark = If(item.Selected, "[実行]", "[提案]")
            If item.DestinationPath <> "" Then
                sb.AppendLine($"{mark} {item.DisplayKind()}: {Path.GetFileName(item.SourcePath)} -> {item.DestinationPath} ({item.Reason})")
            Else
                sb.AppendLine($"{mark} {item.DisplayKind()}: {item.SourcePath} ({item.Reason})")
            End If
        Next
        For Each skipped In plan.Skipped
            sb.AppendLine($"[対象外] {Path.GetFileName(skipped.Path)} ({skipped.Reason})")
        Next
        For Each warning In plan.Warnings
            sb.AppendLine($"[警告] {warning}")
        Next
        Return sb.ToString()
    End Function

End Module
