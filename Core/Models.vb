Imports System.IO

''' <summary>プレビュー項目の種類。</summary>
Public Enum PlanKind
    ''' <summary>カテゴリ(またはカスタムルール)への移動。</summary>
    MoveFile = 0
    ''' <summary>一定期間経過ファイルのアーカイブ提案(既定では未選択)。</summary>
    ArchiveFile = 1
    ''' <summary>空フォルダの削除(ゴミ箱経由のみ)。</summary>
    RemoveEmptyFolder = 2
    ''' <summary>ファイルの削除(ゴミ箱経由のみ。有料版の重複検出で使う)。</summary>
    RecycleFile = 3
End Enum

''' <summary>振り分け先の日付フォルダの分け方。</summary>
Public Enum DateGrouping
    None = 0
    Year = 1
    YearMonth = 2
End Enum

''' <summary>
''' カスタムルールの一致結果。有料版のルールセットが返し、
''' 無料版の基本ルールより優先される。DestinationFolder が相対パスの場合は
''' 振り分け先ルート配下として扱う。
''' </summary>
Public Class CustomRuleMatch
    Public Property RuleName As String = ""
    Public Property DestinationFolder As String = ""
    Public Property Reason As String = ""
End Class

''' <summary>スキャン(プレビュー作成)の条件。</summary>
Public Class ScanOptions
    ''' <summary>整理対象フォルダ(通常はダウンロードフォルダ)。</summary>
    Public Property TargetFolder As String = ""
    ''' <summary>振り分け先ルート。空なら対象フォルダ自体。</summary>
    Public Property DestinationRoot As String = ""
    Public Property Grouping As DateGrouping = DateGrouping.YearMonth
    ''' <summary>一定期間経過ファイルをアーカイブ提案に出すか。</summary>
    Public Property ArchiveEnabled As Boolean = True
    Public Property ArchiveAfterDays As Integer = 90
    Public Property IncludeEmptyFolders As Boolean = True
    ''' <summary>現在時刻の上書き(selftest用)。Nothingなら実時刻。</summary>
    Public Property NowOverride As DateTime? = Nothing
    ''' <summary>有料版ルールセットの評価関数。無料版ではNothing。</summary>
    Public Property CustomRuleEvaluator As Func(Of FileInfo, CustomRuleMatch) = Nothing

    Public Function Now() As DateTime
        Return If(NowOverride.HasValue, NowOverride.Value, DateTime.Now)
    End Function

    Public Function EffectiveDestinationRoot() As String
        If String.IsNullOrWhiteSpace(DestinationRoot) Then Return TargetFolder
        Return DestinationRoot
    End Function
End Class

''' <summary>プレビュー1項目。実行前に必ずユーザーが確認する。</summary>
Public Class PlanItem
    Public Property Kind As PlanKind
    Public Property SourcePath As String = ""
    ''' <summary>移動先のフルパス。削除系では空。</summary>
    Public Property DestinationPath As String = ""
    Public Property Category As String = ""
    Public Property Reason As String = ""
    Public Property SizeBytes As Long
    Public Property ModifiedAt As DateTime
    ''' <summary>実行対象として選択されているか。アーカイブ提案は既定でFalse。</summary>
    Public Property Selected As Boolean = True

    Public Function DisplayKind() As String
        Select Case Kind
            Case PlanKind.MoveFile : Return "移動"
            Case PlanKind.ArchiveFile : Return "アーカイブ提案"
            Case PlanKind.RemoveEmptyFolder : Return "空フォルダ削除"
            Case PlanKind.RecycleFile : Return "ゴミ箱へ"
            Case Else : Return Kind.ToString()
        End Select
    End Function
End Class

''' <summary>対象外にした項目と理由(プレビューに表示する)。</summary>
Public Class SkippedItem
    Public Property Path As String = ""
    Public Property Reason As String = ""
End Class

''' <summary>実行前プレビュー全体。作成しただけではファイルは一切変わらない。</summary>
Public Class CleanupPlan
    Public Property TargetFolder As String = ""
    Public Property DestinationRoot As String = ""
    Public Property CreatedAt As DateTime = DateTime.Now
    Public Property Items As New List(Of PlanItem)
    Public Property Skipped As New List(Of SkippedItem)
    Public Property Warnings As New List(Of String)

    Public Function CountOf(kind As PlanKind) As Integer
        Return Items.Where(Function(i) i.Kind = kind).Count()
    End Function

    Public Function SelectedItems() As List(Of PlanItem)
        Return Items.Where(Function(i) i.Selected).ToList()
    End Function
End Class

''' <summary>操作ログ1件。元に戻す(undo)の材料になる。</summary>
Public Class OperationEntry
    ''' <summary>move / archive / remove-empty-folder / recycle-file</summary>
    Public Property Kind As String = ""
    Public Property SourcePath As String = ""
    ''' <summary>実際に移動した先(同名回避で変わった場合は実際のパス)。</summary>
    Public Property DestinationPath As String = ""
    ''' <summary>done / failed / undone / undo-failed</summary>
    Public Property Status As String = ""
    Public Property Message As String = ""
    Public Property Timestamp As String = ""
End Class

''' <summary>1回の実行分の操作ログ(JSONで保存する)。</summary>
Public Class OperationLog
    Public Property Id As String = ""
    Public Property CreatedAt As String = ""
    Public Property TargetFolder As String = ""
    Public Property UndoneAt As String = ""
    Public Property Entries As New List(Of OperationEntry)
End Class

Public Class ExecutionResult
    Public Property Succeeded As Integer
    Public Property Failed As Integer
    Public Property LogPath As String = ""
    Public Property Messages As New List(Of String)
End Class

Public Class UndoResult
    Public Property Succeeded As Integer
    Public Property Failed As Integer
    Public Property LogPath As String = ""
    Public Property Messages As New List(Of String)
    ''' <summary>戻せる操作ログがなかった場合True。</summary>
    Public Property NothingToUndo As Boolean
End Class
