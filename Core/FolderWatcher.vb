Imports System.IO
Imports System.Threading

''' <summary>
''' 対象フォルダ直下の変化を監視し、静かになってから1回だけ通知する。
''' ダウンロード中はファイルが頻繁に変わるため、既定で1.5秒の
''' デバウンス(最後の変化から一定時間待つ)を挟む。
''' 通知を受けた側はプレビューを作り直し、自動実行がONのときだけ
''' 移動項目を実行する(空フォルダ削除とアーカイブは自動実行しない)。
''' </summary>
Public Class FolderWatcher
    Implements IDisposable

    Private _watcher As FileSystemWatcher
    Private _timer As Timer
    Private ReadOnly _debounceMs As Integer
    Private _disposed As Boolean

    Public Event ChangedDetected(folder As String)

    Public Property WatchedFolder As String = ""

    Public ReadOnly Property IsWatching As Boolean
        Get
            Return _watcher IsNot Nothing AndAlso _watcher.EnableRaisingEvents
        End Get
    End Property

    Public Sub New(Optional debounceMs As Integer = 1500)
        _debounceMs = Math.Max(100, debounceMs)
    End Sub

    Public Sub Start(folder As String)
        [Stop]()
        If String.IsNullOrWhiteSpace(folder) OrElse Not Directory.Exists(folder) Then
            Throw New DirectoryNotFoundException($"監視対象フォルダが存在しません: {folder}")
        End If
        WatchedFolder = folder
        _watcher = New FileSystemWatcher(folder) With {
            .IncludeSubdirectories = False,
            .NotifyFilter = NotifyFilters.FileName Or NotifyFilters.DirectoryName Or
                            NotifyFilters.LastWrite Or NotifyFilters.Size}
        AddHandler _watcher.Created, AddressOf OnFsEvent
        AddHandler _watcher.Changed, AddressOf OnFsEvent
        AddHandler _watcher.Renamed, AddressOf OnFsEvent
        AddHandler _watcher.Deleted, AddressOf OnFsEvent
        _timer = New Timer(AddressOf OnDebounceElapsed, Nothing,
                           Timeout.Infinite, Timeout.Infinite)
        _watcher.EnableRaisingEvents = True
    End Sub

    Public Sub [Stop]()
        If _watcher IsNot Nothing Then
            _watcher.EnableRaisingEvents = False
            _watcher.Dispose()
            _watcher = Nothing
        End If
        If _timer IsNot Nothing Then
            _timer.Dispose()
            _timer = Nothing
        End If
    End Sub

    Private Sub OnFsEvent(sender As Object, e As FileSystemEventArgs)
        ' 最後の変化から_debounceMs後に1回だけ通知する
        _timer?.Change(_debounceMs, Timeout.Infinite)
    End Sub

    Private Sub OnDebounceElapsed(state As Object)
        If _disposed OrElse Not IsWatching Then Return
        RaiseEvent ChangedDetected(WatchedFolder)
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        _disposed = True
        [Stop]()
    End Sub

End Class
