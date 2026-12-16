Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>アプリ設定。無料版/有料版で共通の場所に保存する。</summary>
Public Class AppSettings
    Public Property TargetFolder As String = ""
    Public Property DestinationRoot As String = ""
    ''' <summary>DateGroupingの値(0=分けない、1=年、2=年-月)。</summary>
    Public Property Grouping As Integer = CInt(DateGrouping.YearMonth)
    Public Property ArchiveEnabled As Boolean = True
    Public Property ArchiveAfterDays As Integer = 90
    Public Property IncludeEmptyFolders As Boolean = True
    ''' <summary>監視中に自動実行するか。既定はOFF(プレビュー更新のみ)。</summary>
    Public Property WatchAutoExecute As Boolean = False
    ''' <summary>SameNamePolicyの値(0=名前(2)に回避、1=同名はスキップ)。</summary>
    Public Property SameNamePolicy As Integer = CInt(Global.DownloadSeiriKoubou.SameNamePolicy.Rename)
    ''' <summary>共通の簡単振り分けルール(拡張子・キーワード)。</summary>
    Public Property SimpleRules As New List(Of SimpleSortRule)

    Public Function ToScanOptions() As ScanOptions
        Return New ScanOptions With {
            .TargetFolder = TargetFolder,
            .DestinationRoot = DestinationRoot,
            .Grouping = CType(Math.Max(0, Math.Min(2, Grouping)), DateGrouping),
            .ArchiveEnabled = ArchiveEnabled,
            .ArchiveAfterDays = Math.Max(1, ArchiveAfterDays),
            .IncludeEmptyFolders = IncludeEmptyFolders,
            .SameNamePolicy = CType(Math.Max(0, Math.Min(1, SameNamePolicy)),
                                    Global.DownloadSeiriKoubou.SameNamePolicy),
            .SimpleRules = If(SimpleRules, New List(Of SimpleSortRule)).
                Where(Function(r) r IsNot Nothing).
                Select(Function(r) r.Clone()).ToList()}
    End Function
End Class

''' <summary>設定と操作ログの置き場(%AppData%\DownloadSeiriKoubou)。</summary>
Public Module SettingsStore

    Public ReadOnly JsonOptions As New JsonSerializerOptions With {
        .WriteIndented = True,
        .Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}

    Public Function SettingsDirectory() As String
        Return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DownloadSeiriKoubou")
    End Function

    Public Function DefaultSettingsPath() As String
        Return Path.Combine(SettingsDirectory(), "settings.json")
    End Function

    Public Function LogDirectory() As String
        Return Path.Combine(SettingsDirectory(), "logs")
    End Function

    ''' <summary>既定のダウンロードフォルダ(ユーザープロファイル配下のDownloads)。</summary>
    Public Function DefaultDownloadFolder() As String
        Dim profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        If String.IsNullOrEmpty(profile) Then Return ""
        Dim downloads = Path.Combine(profile, "Downloads")
        Return If(Directory.Exists(downloads), downloads, profile)
    End Function

    Public Function LoadSettings(path As String) As AppSettings
        Try
            If File.Exists(path) Then
                Dim loaded = JsonSerializer.Deserialize(Of AppSettings)(
                    File.ReadAllText(path, Encoding.UTF8), JsonOptions)
                If loaded IsNot Nothing Then
                    If loaded.SimpleRules Is Nothing Then
                        loaded.SimpleRules = New List(Of SimpleSortRule)
                    End If
                    Return loaded
                End If
            End If
        Catch
            ' 壊れた設定は既定に戻す
        End Try
        Return New AppSettings()
    End Function

    Public Sub SaveSettings(path As String, settings As AppSettings)
        SaveJson(path, settings)
    End Sub

    Public Sub SaveJson(Of T)(path As String, value As T)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(IO.Path.GetFullPath(path)))
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions),
                          New UTF8Encoding(False))
    End Sub

End Module
