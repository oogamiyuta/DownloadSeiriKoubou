Imports System.IO
Imports System.Text

''' <summary>
''' 自動検証(無料版)。分類、プレビュー(移動/日付/アーカイブ提案/空フォルダ/
''' 対象外)、実行と操作ログ、元に戻す、同名回避、対象フォルダの安全確認、
''' 設定の保存往復を確認する。
''' 扱うのは出力フォルダ配下の一時フォルダに作る架空ファイルだけで、
''' 実ファイルの移動・削除は行わない。ゴミ箱送付は偽実装に差し替える。
''' </summary>
Public Module SelfTestRunner

    Private _passed As Integer
    Private _failed As Integer
    Private ReadOnly _log As New StringBuilder()

    ''' <summary>ゴミ箱の偽実装: 一時フォルダへ退避して記録する。</summary>
    Private Class FakeRecycleBin
        Implements IRecycleBin
        Public ReadOnly TrashDir As String
        Public ReadOnly Sent As New List(Of String)
        Public Sub New(trashDir As String)
            Me.TrashDir = trashDir
            Directory.CreateDirectory(trashDir)
        End Sub
        Public Sub SendFile(path As String) Implements IRecycleBin.SendFile
            Sent.Add(path)
            File.Move(path, Planner.UniquifyDestination(
                IO.Path.Combine(TrashDir, IO.Path.GetFileName(path))))
        End Sub
        Public Sub SendDirectory(path As String) Implements IRecycleBin.SendDirectory
            Sent.Add(path)
            Directory.Move(path, Planner.UniquifyDestination(
                IO.Path.Combine(TrashDir, IO.Path.GetFileName(path))))
        End Sub
    End Class

    Public Function Run(outputDir As String) As Integer
        _passed = 0
        _failed = 0
        _log.Clear()
        Directory.CreateDirectory(outputDir)
        Dim work = Path.Combine(Path.GetFullPath(outputDir),
                                "work-" & DateTime.Now.ToString("yyyyMMddHHmmssfff"))
        Directory.CreateDirectory(work)

        TestClassifier()
        TestValidation(work)
        TestPlanAndExecute(work, outputDir)
        TestArchiveProposal(work)
        TestUndoAndLog(work)
        TestEmptyFolderSafety(work)
        TestSettingsRoundTrip(work)
        TestEditionGates()
        TestWatcher(work)
        TestCustomRuleEscape(work)
        TestSafeSkipAndSimpleRules(work)
        WriteSamples(outputDir)

        Dim summary = $"selftest: {_passed} passed, {_failed} failed"
        _log.AppendLine(summary)
        Console.WriteLine(_log.ToString())
        File.WriteAllText(Path.Combine(outputDir, "selftest-report.txt"),
                          _log.ToString(), New UTF8Encoding(False))
        Return If(_failed = 0, 0, 1)
    End Function

    Private Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _passed += 1
            _log.AppendLine($"PASS {name}")
        Else
            _failed += 1
            _log.AppendLine($"FAIL {name} {detail}")
        End If
    End Sub

    Private Sub CheckEqual(name As String, expected As String, actual As String)
        Check(name, String.Equals(expected, actual, StringComparison.Ordinal),
              $"(expected=[{expected}] actual=[{actual}])")
    End Sub

    Private Function MakeFile(dir As String, name As String, content As String,
                              Optional modifiedAt As DateTime? = Nothing) As String
        Directory.CreateDirectory(dir)
        Dim path = IO.Path.Combine(dir, name)
        File.WriteAllText(path, content, New UTF8Encoding(False))
        If modifiedAt.HasValue Then File.SetLastWriteTime(path, modifiedAt.Value)
        Return path
    End Function

    ' ---------- 分類 ----------

    Private Sub TestClassifier()
        CheckEqual("分類 jpgは画像", "画像", CategoryClassifier.CategoryFor("photo.jpg"))
        CheckEqual("分類 PNG大文字も画像", "画像", CategoryClassifier.CategoryFor("PHOTO.PNG"))
        CheckEqual("分類 mp4は動画", "動画", CategoryClassifier.CategoryFor("movie.mp4"))
        CheckEqual("分類 mp3は音声", "音声", CategoryClassifier.CategoryFor("song.mp3"))
        CheckEqual("分類 pdfは文書", "文書", CategoryClassifier.CategoryFor("manual.pdf"))
        CheckEqual("分類 xlsxは表計算", "表計算", CategoryClassifier.CategoryFor("table.xlsx"))
        CheckEqual("分類 pptxはプレゼン", "プレゼン", CategoryClassifier.CategoryFor("slides.pptx"))
        CheckEqual("分類 zipは圧縮", "圧縮", CategoryClassifier.CategoryFor("pack.zip"))
        CheckEqual("分類 msiはインストーラー", "インストーラー", CategoryClassifier.CategoryFor("setup.msi"))
        CheckEqual("分類 exeはプログラム", "プログラム", CategoryClassifier.CategoryFor("tool.exe"))
        CheckEqual("分類 未知拡張子はその他", "その他", CategoryClassifier.CategoryFor("data.xyz123"))
        CheckEqual("分類 拡張子なしはその他", "その他", CategoryClassifier.CategoryFor("README"))
        Check("途中 crdownload検出", CategoryClassifier.IsIncompleteDownload("a.zip.crdownload"))
        Check("途中 part検出", CategoryClassifier.IsIncompleteDownload("a.iso.part"))
        Check("途中 通常ファイルは対象", Not CategoryClassifier.IsIncompleteDownload("a.zip"))
        Check("途中 aria2検出", CategoryClassifier.IsIncompleteDownload("a.zip.aria2"))
        Check("途中 !ut検出", CategoryClassifier.IsIncompleteDownload("a.zip.!ut"))
        CheckEqual("日付 年-月", "2026-03",
                   CategoryClassifier.DateFolderName(New DateTime(2026, 3, 5), DateGrouping.YearMonth))
        CheckEqual("日付 年", "2026",
                   CategoryClassifier.DateFolderName(New DateTime(2026, 3, 5), DateGrouping.Year))
        CheckEqual("日付 分けない", "",
                   CategoryClassifier.DateFolderName(New DateTime(2026, 3, 5), DateGrouping.None))
        CheckEqual("名前整形 禁止文字", "a_b", CategoryClassifier.SanitizeFolderName("a/b"))
        CheckEqual("サイズ表示 KB", "1.0 KB", CategoryClassifier.FormatSize(1024))
    End Sub

    ' ---------- 対象フォルダの安全確認 ----------

    Private Sub TestValidation(work As String)
        Check("検証 空は不可", Planner.ValidateTargetFolder("") <> "")
        Check("検証 存在しないフォルダは不可",
              Planner.ValidateTargetFolder(Path.Combine(work, "ないフォルダ")) <> "")
        Dim root = Path.GetPathRoot(work)
        Check("検証 ドライブ直下は不可", Planner.ValidateTargetFolder(root) <> "")
        Dim windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
        If windows <> "" Then
            Check("検証 Windowsフォルダは不可", Planner.ValidateTargetFolder(windows) <> "")
        End If
        Dim profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        If profile <> "" Then
            Check("検証 プロファイル直下は不可", Planner.ValidateTargetFolder(profile) <> "")
        End If
        Check("検証 通常フォルダは可", Planner.ValidateTargetFolder(work) = "")
        Check("配下判定 子は真", Planner.IsUnder(Path.Combine(work, "a", "b.txt"), work))
        Check("配下判定 外は偽", Not Planner.IsUnder(work & "-other", work))
    End Sub

    ' ---------- プレビューと実行 ----------

    Private Sub TestPlanAndExecute(work As String, outputDir As String)
        Dim target = Path.Combine(work, "downloads1")
        Dim now = New DateTime(2026, 12, 15, 12, 0, 0)
        MakeFile(target, "sample-photo.jpg", "fake-jpeg", now.AddDays(-1))
        MakeFile(target, "sample-doc.pdf", "fake-pdf", now.AddDays(-2))
        MakeFile(target, "sample-pack.zip", "fake-zip", now.AddDays(-3))
        MakeFile(target, "downloading.zip.crdownload", "partial", now)
        MakeFile(Path.Combine(target, "画像", "2026-12"), "already.jpg", "done", now.AddDays(-1))
        Directory.CreateDirectory(Path.Combine(target, "空フォルダA"))
        Directory.CreateDirectory(Path.Combine(target, "親", "空の子"))
        MakeFile(Path.Combine(target, "中身あり"), "keep.txt", "keep", now)

        Dim options As New ScanOptions With {
            .TargetFolder = target, .Grouping = DateGrouping.YearMonth,
            .ArchiveEnabled = True, .ArchiveAfterDays = 90,
            .IncludeEmptyFolders = True, .NowOverride = now}
        Dim plan = Planner.BuildPlan(options)

        Check("計画 移動3件", plan.CountOf(PlanKind.MoveFile) = 3,
              $"(actual={plan.CountOf(PlanKind.MoveFile)})")
        Check("計画 対象外1件(ダウンロード途中)", plan.Skipped.Count = 1,
              $"(actual={plan.Skipped.Count})")
        Check("計画 空フォルダ3件(空A/親/空の子)",
              plan.CountOf(PlanKind.RemoveEmptyFolder) = 3,
              $"(actual={plan.CountOf(PlanKind.RemoveEmptyFolder)})")
        Dim photoItem = plan.Items.FirstOrDefault(
            Function(i) Path.GetFileName(i.SourcePath) = "sample-photo.jpg")
        Check("計画 画像はカテゴリ+年-月へ",
              photoItem IsNot Nothing AndAlso
              photoItem.DestinationPath = Path.Combine(target, "画像", "2026-12", "sample-photo.jpg"),
              $"(actual={If(photoItem?.DestinationPath, "なし")})")
        Check("計画 プレビューではファイルが動いていない",
              File.Exists(Path.Combine(target, "sample-photo.jpg")))

        Dim preview = Planner.FormatPlanPreview(plan)
        Check("計画 プレビュー文に移動先が出る", preview.Contains("sample-photo.jpg"))
        File.WriteAllText(Path.Combine(outputDir, "sample-preview.txt"),
                          preview, New UTF8Encoding(False))

        Dim fakeBin As New FakeRecycleBin(Path.Combine(work, "trash1"))
        Dim executor As New PlanExecutor(fakeBin, Path.Combine(work, "logs1"))
        Dim result = executor.Execute(plan)
        Check("実行 全件成功", result.Failed = 0 AndAlso result.Succeeded = plan.Items.Count,
              $"(ok={result.Succeeded} ng={result.Failed})")
        Check("実行 画像が移動した",
              File.Exists(Path.Combine(target, "画像", "2026-12", "sample-photo.jpg")))
        Check("実行 文書が移動した",
              File.Exists(Path.Combine(target, "文書", "2026-12", "sample-doc.pdf")))
        Check("実行 ダウンロード途中は残る",
              File.Exists(Path.Combine(target, "downloading.zip.crdownload")))
        Check("実行 空フォルダはゴミ箱経由で消えた",
              Not Directory.Exists(Path.Combine(target, "空フォルダA")) AndAlso
              fakeBin.Sent.Count = 3)
        Check("実行 中身ありフォルダは残る",
              File.Exists(Path.Combine(target, "中身あり", "keep.txt")))
        Check("実行 操作ログが保存された",
              result.LogPath <> "" AndAlso File.Exists(result.LogPath))
        Dim log = PlanExecutor.LoadLog(result.LogPath)
        Check("実行 ログ件数が一致", log IsNot Nothing AndAlso log.Entries.Count = plan.Items.Count)

        ' 元に戻す
        Dim undo = executor.UndoLast()
        Check("undo 全件成功", undo.Failed = 0 AndAlso undo.Succeeded = plan.Items.Count,
              $"(ok={undo.Succeeded} ng={undo.Failed})")
        Check("undo 画像が戻った", File.Exists(Path.Combine(target, "sample-photo.jpg")))
        Check("undo 空フォルダが作り直された",
              Directory.Exists(Path.Combine(target, "空フォルダA")) AndAlso
              Directory.Exists(Path.Combine(target, "親", "空の子")))
        Dim undoAgain = executor.UndoLast()
        Check("undo 2回目は対象なし", undoAgain.NothingToUndo)
    End Sub

    ' ---------- アーカイブ提案 ----------

    Private Sub TestArchiveProposal(work As String)
        Dim target = Path.Combine(work, "downloads2")
        Dim now = New DateTime(2026, 12, 15, 12, 0, 0)
        MakeFile(target, "old-report.pdf", "old", now.AddDays(-120))
        MakeFile(target, "new-report.pdf", "new", now.AddDays(-1))

        Dim options As New ScanOptions With {
            .TargetFolder = target, .Grouping = DateGrouping.None,
            .ArchiveEnabled = True, .ArchiveAfterDays = 90,
            .IncludeEmptyFolders = False, .NowOverride = now}
        Dim plan = Planner.BuildPlan(options)
        Dim archiveItem = plan.Items.FirstOrDefault(Function(i) i.Kind = PlanKind.ArchiveFile)
        Check("アーカイブ 古いファイルが提案に出る", archiveItem IsNot Nothing)
        Check("アーカイブ 提案は既定で未選択",
              archiveItem IsNot Nothing AndAlso Not archiveItem.Selected)
        Check("アーカイブ 移動先はアーカイブ/年-月",
              archiveItem IsNot Nothing AndAlso
              archiveItem.DestinationPath.Contains(
                  Path.Combine("アーカイブ", now.AddDays(-120).ToString("yyyy-MM"))))
        Check("アーカイブ 新しいファイルは通常移動",
              plan.Items.Any(Function(i) i.Kind = PlanKind.MoveFile AndAlso
                                         Path.GetFileName(i.SourcePath) = "new-report.pdf"))

        ' 未選択のまま実行してもアーカイブ対象は動かない
        Dim executor As New PlanExecutor(New FakeRecycleBin(Path.Combine(work, "trash2")),
                                         Path.Combine(work, "logs2"))
        Dim result = executor.Execute(plan)
        Check("アーカイブ 未選択分は実行されない",
              result.Succeeded = 1 AndAlso File.Exists(Path.Combine(target, "old-report.pdf")))

        ' アーカイブ無効なら通常カテゴリへ
        options.ArchiveEnabled = False
        Dim plan2 = Planner.BuildPlan(options)
        Check("アーカイブ 無効時は提案なし",
              plan2.CountOf(PlanKind.ArchiveFile) = 0)
    End Sub

    ' ---------- undoと同名回避 ----------

    Private Sub TestUndoAndLog(work As String)
        Dim target = Path.Combine(work, "downloads3")
        Dim now = New DateTime(2026, 12, 15, 12, 0, 0)
        MakeFile(target, "same.txt", "new-content", now)
        MakeFile(Path.Combine(target, "文書"), "same.txt", "existing-content", now.AddDays(-1))

        Dim options As New ScanOptions With {
            .TargetFolder = target, .Grouping = DateGrouping.None,
            .ArchiveEnabled = False, .IncludeEmptyFolders = False,
            .NowOverride = now}
        Dim plan = Planner.BuildPlan(options)
        Dim item = plan.Items.FirstOrDefault()
        Check("同名 プレビューで(2)に回避",
              item IsNot Nothing AndAlso
              Path.GetFileName(item.DestinationPath) = "same(2).txt",
              $"(actual={If(item?.DestinationPath, "なし")})")

        Dim executor As New PlanExecutor(New FakeRecycleBin(Path.Combine(work, "trash3")),
                                         Path.Combine(work, "logs3"))
        Dim result = executor.Execute(plan)
        Check("同名 実行成功", result.Failed = 0)
        Check("同名 既存ファイルは上書きされていない",
              File.ReadAllText(Path.Combine(target, "文書", "same.txt")) = "existing-content")
        Check("同名 回避先に移動した",
              File.ReadAllText(Path.Combine(target, "文書", "same(2).txt")) = "new-content")

        ' 対象フォルダ外の項目は実行しない
        Dim outsidePlan As New CleanupPlan With {.TargetFolder = target}
        Dim outsideFile = MakeFile(work, "outside.txt", "outside", now)
        outsidePlan.Items.Add(New PlanItem With {
            .Kind = PlanKind.MoveFile, .SourcePath = outsideFile,
            .DestinationPath = Path.Combine(target, "文書", "outside.txt"),
            .Selected = True})
        Dim outsideResult = executor.Execute(outsidePlan)
        Check("防御 対象外の項目は実行しない",
              outsideResult.Failed = 1 AndAlso File.Exists(outsideFile))
    End Sub

    ' ---------- 空フォルダの実行直前再確認 ----------

    Private Sub TestEmptyFolderSafety(work As String)
        Dim target = Path.Combine(work, "downloads4")
        Directory.CreateDirectory(Path.Combine(target, "あとで中身が増える"))
        Dim options As New ScanOptions With {
            .TargetFolder = target, .ArchiveEnabled = False,
            .IncludeEmptyFolders = True}
        Dim plan = Planner.BuildPlan(options)
        Check("空フォルダ 計画に入る", plan.CountOf(PlanKind.RemoveEmptyFolder) = 1)
        ' プレビュー後に中身が増えたら消さない
        MakeFile(Path.Combine(target, "あとで中身が増える"), "new.txt", "new")
        Dim executor As New PlanExecutor(New FakeRecycleBin(Path.Combine(work, "trash4")),
                                         Path.Combine(work, "logs4"))
        Dim result = executor.Execute(plan)
        Check("空フォルダ 中身が増えたら中止",
              result.Failed = 1 AndAlso
              File.Exists(Path.Combine(target, "あとで中身が増える", "new.txt")))
    End Sub

    ' ---------- 設定 ----------

    Private Sub TestSettingsRoundTrip(work As String)
        Dim path = IO.Path.Combine(work, "settings-test.json")
        Dim settings As New AppSettings With {
            .TargetFolder = "D:\Sample\Downloads",
            .Grouping = CInt(DateGrouping.Year),
            .ArchiveAfterDays = 45,
            .WatchAutoExecute = True,
            .SameNamePolicy = CInt(SameNamePolicy.Skip)}
        settings.SimpleRules.Add(New SimpleSortRule With {
            .Name = "請求書", .Extensions = "pdf", .Keyword = "請求",
            .DestinationSubfolder = "仕事\請求書"})
        SettingsStore.SaveSettings(path, settings)
        Dim loaded = SettingsStore.LoadSettings(path)
        CheckEqual("設定 対象フォルダ往復", settings.TargetFolder, loaded.TargetFolder)
        Check("設定 日付分け往復", loaded.Grouping = CInt(DateGrouping.Year))
        Check("設定 アーカイブ日数往復", loaded.ArchiveAfterDays = 45)
        Check("設定 自動実行往復", loaded.WatchAutoExecute)
        Check("設定 同名ポリシー往復", loaded.SameNamePolicy = CInt(SameNamePolicy.Skip))
        Check("設定 簡単ルール往復", loaded.SimpleRules.Count = 1 AndAlso
              loaded.SimpleRules(0).Keyword = "請求")
        Dim broken = IO.Path.Combine(work, "settings-broken.json")
        File.WriteAllText(broken, "{broken", New UTF8Encoding(False))
        Check("設定 壊れた設定は既定に戻る",
              SettingsStore.LoadSettings(broken).ArchiveAfterDays = 90)
        Dim scanOptions = loaded.ToScanOptions()
        Check("設定 スキャン条件へ変換", scanOptions.Grouping = DateGrouping.Year AndAlso
              scanOptions.ArchiveAfterDays = 45 AndAlso
              scanOptions.SameNamePolicy = SameNamePolicy.Skip AndAlso
              scanOptions.SimpleRules.Count = 1)
    End Sub

    ' ---------- 版ゲート ----------

    Private Sub TestEditionGates()
#If PRO Then
        Check("版 有料版ビルド", EditionGate.IsPro)
#Else
        Check("版 無料版ビルド", Not EditionGate.IsPro)
        Check("版 無料版はルールセット不可", Not EditionGate.CanUseRuleSets)
        Check("版 無料版は重複検出不可", Not EditionGate.CanDetectDuplicates)
        Check("版 無料版は定期レポート不可", Not EditionGate.CanPeriodicReport)
#End If
        Check("版 基本振り分けは可", EditionGate.CanBasicSort)
        Check("版 空フォルダ削除は可", EditionGate.CanRemoveEmptyFolders)
        Check("版 アーカイブ提案は可", EditionGate.CanArchiveProposal)
    End Sub

    ' ---------- 監視 ----------

    Private Sub TestWatcher(work As String)
        Dim target = Path.Combine(work, "watch-target")
        Directory.CreateDirectory(target)
        Using watcher As New FolderWatcher(200)
            watcher.Start(target)
            Check("監視 開始できる", watcher.IsWatching)
            watcher.Stop()
            Check("監視 停止できる", Not watcher.IsWatching)
        End Using
    End Sub


    ' ---------- カスタムルールの振り分け先逸脱 ----------

    Private Sub TestCustomRuleEscape(work As String)
        Dim target = Path.Combine(work, "downloads-escape")
        Dim now = New DateTime(2026, 12, 15, 12, 0, 0)
        MakeFile(target, "photo.jpg", "jpeg", now.AddDays(-1))
        Dim options As New ScanOptions With {
            .TargetFolder = target, .Grouping = DateGrouping.None,
            .ArchiveEnabled = False, .IncludeEmptyFolders = False,
            .NowOverride = now,
            .CustomRuleEvaluator = Function(info) New CustomRuleMatch With {
                .RuleName = "逸脱ルール", .DestinationFolder = "..\outside"}}
        Dim plan = Planner.BuildPlan(options)
        Dim item = plan.Items.FirstOrDefault()
        Check("逸脱 ルール先が外なら基本ルールへ",
              item IsNot Nothing AndAlso item.Category = "画像" AndAlso
              Planner.IsUnder(item.DestinationPath, target))
        Check("逸脱 警告が出る", plan.Warnings.Count = 1)

        ' ドライブ相対パス(C:outside)は完全修飾でないため基本ルールへ落とす
        Dim driveRelativeOptions As New ScanOptions With {
            .TargetFolder = target, .Grouping = DateGrouping.None,
            .ArchiveEnabled = False, .IncludeEmptyFolders = False,
            .NowOverride = now,
            .CustomRuleEvaluator = Function(info) New CustomRuleMatch With {
                .RuleName = "ドライブ相対ルール", .DestinationFolder = "C:outside"}}
        Dim drivePlan = Planner.BuildPlan(driveRelativeOptions)
        Dim driveItem = drivePlan.Items.FirstOrDefault()
        Check("逸脱 ドライブ相対パスも基本ルールへ",
              driveItem IsNot Nothing AndAlso driveItem.Category = "画像" AndAlso
              Planner.IsUnder(driveItem.DestinationPath, target))
        Check("逸脱 ドライブ相対で警告が出る", drivePlan.Warnings.Count = 1)

        ' ジャンクション先(対象外)の空フォルダを計画に入れない
        Dim junctionTarget = Path.Combine(work, "downloads-junction")
        Dim external = Path.Combine(work, "external-empty")
        Directory.CreateDirectory(junctionTarget)
        Directory.CreateDirectory(Path.Combine(external, "外の空フォルダ"))
        Dim junctionPath = Path.Combine(junctionTarget, "リンク")
        Dim mklink = Global.System.Diagnostics.Process.Start(
            New Global.System.Diagnostics.ProcessStartInfo("cmd.exe",
                $"/c mklink /J ""{junctionPath}"" ""{external}""") With {
                .UseShellExecute = False, .CreateNoWindow = True})
        mklink.WaitForExit()
        If Directory.Exists(junctionPath) Then
            Dim junctionPlan = Planner.BuildPlan(New ScanOptions With {
                .TargetFolder = junctionTarget, .ArchiveEnabled = False,
                .IncludeEmptyFolders = True, .NowOverride = now})
            Check("リンク 先の空フォルダは計画に入らない",
                  junctionPlan.CountOf(PlanKind.RemoveEmptyFolder) = 0,
                  $"(actual={junctionPlan.CountOf(PlanKind.RemoveEmptyFolder)})")
        Else
            Check("リンク ジャンクション作成不可のため省略", True)
        End If
    End Sub


    ' ---------- 安全なスキップ・簡単ルール・プレビュー鮮度・undo再試行 ----------

    Private Sub TestSafeSkipAndSimpleRules(work As String)
        Dim target = Path.Combine(work, "downloads-safe")
        Dim now = New DateTime(2026, 12, 15, 12, 0, 0)
        MakeFile(target, "請求書-12月.pdf", "invoice", now.AddDays(-1))
        MakeFile(target, "manual.pdf", "manual", now.AddDays(-1))
        MakeFile(target, "movie.mp4", "movie", now.AddDays(-1))
        MakeFile(Path.Combine(target, "動画"), "movie.mp4", "existing", now.AddDays(-2))
        MakeFile(target, "setup.zip", "zip", now.AddDays(-1))
        MakeFile(target, "setup.zip.crdownload", "partial", now)
        Dim busyPath = MakeFile(target, "busy.txt", "busy", now.AddDays(-1))

        Dim rules As New List(Of SimpleSortRule) From {
            New SimpleSortRule With {
                .Name = "請求書", .Extensions = "pdf", .Keyword = "請求",
                .DestinationSubfolder = "仕事\請求書"},
            New SimpleSortRule With {
                .Name = "壊れたルール", .Extensions = "", .Keyword = "",
                .DestinationSubfolder = "どこか"}}
        Check("簡単ルール 条件なしは不正", rules(1).Validate() <> "")
        Check("簡単ルール ..は不正",
              New SimpleSortRule With {.Extensions = "pdf",
                  .DestinationSubfolder = "..\外"}.Validate() <> "")

        Dim plan As CleanupPlan
        Using busyStream As New FileStream(busyPath, FileMode.Open, FileAccess.ReadWrite,
                                           FileShare.None)
            plan = Planner.BuildPlan(New ScanOptions With {
                .TargetFolder = target, .Grouping = DateGrouping.None,
                .ArchiveEnabled = False, .IncludeEmptyFolders = False,
                .NowOverride = now, .SimpleRules = rules,
                .SameNamePolicy = SameNamePolicy.Skip})
        End Using
        Dim invoiceItem = plan.Items.FirstOrDefault(
            Function(i) Path.GetFileName(i.SourcePath) = "請求書-12月.pdf")
        Check("簡単ルール 拡張子+キーワードで振り分け先へ",
              invoiceItem IsNot Nothing AndAlso
              invoiceItem.DestinationPath = Path.Combine(
                  target, "仕事", "請求書", "請求書-12月.pdf"),
              $"(actual={If(invoiceItem?.DestinationPath, "なし")})")
        Check("簡単ルール キーワード不一致は基本ルールへ",
              plan.Items.Any(Function(i) Path.GetFileName(i.SourcePath) = "manual.pdf" AndAlso
                                         i.Category = "文書"))
        Check("同名スキップ 計画に入らず理由表示",
              Not plan.Items.Any(Function(i) Path.GetFileName(i.SourcePath) = "movie.mp4") AndAlso
              plan.Skipped.Any(Function(s) Path.GetFileName(s.Path) = "movie.mp4" AndAlso
                                           s.Reason.Contains("同名")))
        Check("途中 同名一時ファイルがある本体も対象外",
              plan.Skipped.Any(Function(s) Path.GetFileName(s.Path) = "setup.zip"))
        Check("使用中 開いているファイルは対象外",
              plan.Skipped.Any(Function(s) Path.GetFileName(s.Path) = "busy.txt" AndAlso
                                           s.Reason.Contains("使用中")))
        Check("プレビュー 同名の扱いを表示",
              Planner.FormatPlanPreview(plan).Contains("スキップ(上書きしない)"))

        ' プレビュー後に変更されたファイルは実行しない
        Dim staleTarget = Path.Combine(work, "downloads-stale")
        Dim stalePath = MakeFile(staleTarget, "photo.jpg", "before", now.AddDays(-1))
        Dim stalePlan = Planner.BuildPlan(New ScanOptions With {
            .TargetFolder = staleTarget, .Grouping = DateGrouping.None,
            .ArchiveEnabled = False, .IncludeEmptyFolders = False,
            .NowOverride = now})
        File.WriteAllText(stalePath, "after-longer-content", New UTF8Encoding(False))
        Dim staleExecutor As New PlanExecutor(
            New FakeRecycleBin(Path.Combine(work, "trash-stale")),
            Path.Combine(work, "logs-stale"))
        Dim staleResult = staleExecutor.Execute(stalePlan)
        Check("鮮度 プレビュー後変更はスキップ",
              staleResult.Failed = 1 AndAlso File.Exists(stalePath))

        ' undo失敗は完了扱いにせず再試行できる
        Dim undoTarget = Path.Combine(work, "downloads-undo-retry")
        MakeFile(undoTarget, "a.txt", "a", now.AddDays(-1))
        MakeFile(undoTarget, "b.txt", "b", now.AddDays(-1))
        Dim undoPlan = Planner.BuildPlan(New ScanOptions With {
            .TargetFolder = undoTarget, .Grouping = DateGrouping.None,
            .ArchiveEnabled = False, .IncludeEmptyFolders = False,
            .NowOverride = now})
        Dim undoExecutor As New PlanExecutor(
            New FakeRecycleBin(Path.Combine(work, "trash-undo")),
            Path.Combine(work, "logs-undo"))
        undoExecutor.Execute(undoPlan)
        Dim movedB = Path.Combine(undoTarget, "文書", "b.txt")
        Check("undo再試行 対象の説明が出る",
              undoExecutor.PeekUndoSummary().Contains("2件"))
        ' 移動先を1件消して一部失敗を作る(aは戻る)
        File.Delete(movedB)
        Dim firstUndo = undoExecutor.UndoLast()
        Check("undo再試行 一部失敗を報告",
              firstUndo.Failed = 1 AndAlso firstUndo.Succeeded = 1 AndAlso
              File.Exists(Path.Combine(undoTarget, "a.txt")),
              $"(ok={firstUndo.Succeeded} ng={firstUndo.Failed})")
        ' 失敗分を直して再試行(消えたbを戻す)
        MakeFile(Path.Combine(undoTarget, "文書"), "b.txt", "b", now.AddDays(-1))
        Dim retryUndo = undoExecutor.UndoLast()
        Check("undo再試行 失敗分だけ戻せる",
              retryUndo.Failed = 0 AndAlso retryUndo.Succeeded = 1 AndAlso
              File.Exists(Path.Combine(undoTarget, "b.txt")),
              $"(ok={retryUndo.Succeeded} ng={retryUndo.Failed})")
        Check("undo再試行 完了後は対象なし", undoExecutor.UndoLast().NothingToUndo)
    End Sub

    ' ---------- サンプル ----------

    Private Sub WriteSamples(outputDir As String)
        Dim sampleSettings As New AppSettings With {
            .TargetFolder = "D:\Sample\Downloads",
            .DestinationRoot = "",
            .Grouping = CInt(DateGrouping.YearMonth),
            .ArchiveEnabled = True, .ArchiveAfterDays = 90,
            .IncludeEmptyFolders = True, .WatchAutoExecute = False}
        SettingsStore.SaveSettings(Path.Combine(outputDir, "sample-settings.json"),
                                   sampleSettings)
        Check("サンプル 設定JSONを書いた",
              File.Exists(Path.Combine(outputDir, "sample-settings.json")))
    End Sub

End Module
