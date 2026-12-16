Imports System.IO

''' <summary>
''' 基本ルール: 拡張子からカテゴリフォルダ名を決める。
''' 無料版の自動振り分けはこの表+日付フォルダで動く。
''' </summary>
Public Module CategoryClassifier

    Public Const ArchiveFolderName As String = "アーカイブ"
    Public Const OtherCategory As String = "その他"

    ' カテゴリ名 -> 拡張子(小文字、先頭ドットなし)
    Private ReadOnly Table As New List(Of KeyValuePair(Of String, String())) From {
        Pair("画像", "jpg", "jpeg", "png", "gif", "bmp", "webp", "svg", "ico", "tif", "tiff", "heic", "avif"),
        Pair("動画", "mp4", "mkv", "avi", "mov", "wmv", "webm", "m4v", "ts", "mpg", "mpeg"),
        Pair("音声", "mp3", "wav", "flac", "ogg", "m4a", "aac", "wma", "opus"),
        Pair("文書", "pdf", "txt", "md", "doc", "docx", "odt", "rtf", "epub", "mobi"),
        Pair("表計算", "xls", "xlsx", "csv", "ods", "tsv"),
        Pair("プレゼン", "ppt", "pptx", "odp", "key"),
        Pair("圧縮", "zip", "rar", "7z", "tar", "gz", "bz2", "xz", "lzh"),
        Pair("インストーラー", "msi", "dmg", "pkg", "deb", "rpm", "appimage"),
        Pair("プログラム", "exe", "bat", "cmd", "ps1", "sh", "jar", "dll", "iso", "img")
    }

    Private Function Pair(category As String, ParamArray exts As String()) As KeyValuePair(Of String, String())
        Return New KeyValuePair(Of String, String())(category, exts)
    End Function

    ''' <summary>カテゴリ名の一覧(アーカイブとその他を含む)。</summary>
    Public Function AllCategoryNames() As List(Of String)
        Dim names = Table.Select(Function(p) p.Key).ToList()
        names.Add(OtherCategory)
        names.Add(ArchiveFolderName)
        Return names
    End Function

    ''' <summary>ファイル名(または拡張子)からカテゴリを決める。</summary>
    Public Function CategoryFor(fileName As String) As String
        Dim ext = Path.GetExtension(If(fileName, ""))
        If String.IsNullOrEmpty(ext) Then Return OtherCategory
        ext = ext.TrimStart("."c).ToLowerInvariant()
        For Each entry In Table
            If entry.Value.Contains(ext) Then Return entry.Key
        Next
        Return OtherCategory
    End Function

    ''' <summary>
    ''' ダウンロード途中のファイルか。ブラウザ等が作る一時拡張子は
    ''' 振り分けず、プレビューで「対象外」として理由を表示する。
    ''' </summary>
    Public Function IsIncompleteDownload(fileName As String) As Boolean
        Dim lower = If(fileName, "").ToLowerInvariant()
        Return IncompleteSuffixes.Any(Function(s) lower.EndsWith(s))
    End Function

    Private ReadOnly IncompleteSuffixes As String() = {
        ".crdownload", ".part", ".partial", ".download", ".tmp",
        ".opdownload", ".aria2", ".!ut", ".bc!", ".dctmp", ".filepart"}

    ''' <summary>
    ''' 本体名+一時拡張子の同名ファイルが隣にあるか。
    ''' 例: report.zip の隣に report.zip.crdownload がある間は、
    ''' report.zip 自体もダウンロード完了前として扱う。
    ''' </summary>
    Public Function HasIncompleteCompanion(filePath As String) As Boolean
        If String.IsNullOrEmpty(filePath) OrElse IsIncompleteDownload(filePath) Then
            Return False
        End If
        Return IncompleteSuffixes.Any(Function(s) File.Exists(filePath & s))
    End Function

    ''' <summary>日付フォルダ名。GroupingがNoneなら空文字。</summary>
    Public Function DateFolderName(modifiedAt As DateTime, grouping As DateGrouping) As String
        Select Case grouping
            Case DateGrouping.Year : Return modifiedAt.ToString("yyyy")
            Case DateGrouping.YearMonth : Return modifiedAt.ToString("yyyy-MM")
            Case Else : Return ""
        End Select
    End Function

    ''' <summary>
    ''' フォルダ名として安全な形に整える(有料版ルールの振り分け先など)。
    ''' パス区切りや禁止文字は「_」に置き換え、前後の空白とドットを落とす。
    ''' </summary>
    Public Function SanitizeFolderName(name As String) As String
        If String.IsNullOrWhiteSpace(name) Then Return OtherCategory
        Dim invalid = Path.GetInvalidFileNameChars()
        Dim chars = name.Trim().Select(Function(c) If(invalid.Contains(c), "_"c, c)).ToArray()
        Dim result = New String(chars).Trim().TrimEnd("."c, " "c)
        If result = "" OrElse result = "." OrElse result = ".." Then Return OtherCategory
        Return result
    End Function

    ''' <summary>バイト数を人が読みやすい形にする。</summary>
    Public Function FormatSize(bytes As Long) As String
        If bytes < 1024 Then Return $"{bytes} B"
        If bytes < 1024L * 1024 Then Return $"{bytes / 1024.0:0.0} KB"
        If bytes < 1024L * 1024 * 1024 Then Return $"{bytes / 1024.0 / 1024.0:0.0} MB"
        Return $"{bytes / 1024.0 / 1024.0 / 1024.0:0.00} GB"
    End Function

End Module
