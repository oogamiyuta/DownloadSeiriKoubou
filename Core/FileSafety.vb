Imports System.IO

''' <summary>
''' 使用中ファイルの判定。プレビュー作成時と実行直前の両方で使う。
''' 他のアプリが開いているファイルは、ダウンロード途中・編集中の
''' 可能性があるため移動せず、理由付きでスキップする。
''' </summary>
Public Module FileSafety

    ''' <summary>排他で開けなければ使用中とみなす。開けたらすぐ閉じる。</summary>
    Public Function IsInUse(path As String, Optional ByRef reason As String = Nothing) As Boolean
        reason = ""
        Try
            Using stream As New FileStream(path, FileMode.Open, FileAccess.Read,
                                           FileShare.None)
                ' 開けた時点で使用中ではない
            End Using
            Return False
        Catch ex As IOException
            reason = "使用中(他のアプリが開いている)のため対象外"
            Return True
        Catch ex As UnauthorizedAccessException
            reason = "使用中またはアクセス権がないため対象外"
            Return True
        Catch ex As Exception
            reason = $"開けないため対象外: {ex.Message}"
            Return True
        End Try
    End Function

    ''' <summary>ファイルのサイズと更新時刻の控え(書き込み完了待ち用)。</summary>
    Public Class FileSnapshot
        Public Property SizeBytes As Long
        Public Property ModifiedAt As DateTime
    End Class

    Public Function TrySnapshot(path As String) As FileSnapshot
        Try
            Dim info As New FileInfo(path)
            If Not info.Exists Then Return Nothing
            Return New FileSnapshot With {
                .SizeBytes = info.Length, .ModifiedAt = info.LastWriteTime}
        Catch
            Return Nothing
        End Try
    End Function

    Public Function IsUnchanged(path As String, snapshot As FileSnapshot) As Boolean
        If snapshot Is Nothing Then Return False
        Dim current = TrySnapshot(path)
        Return current IsNot Nothing AndAlso
               current.SizeBytes = snapshot.SizeBytes AndAlso
               current.ModifiedAt = snapshot.ModifiedAt
    End Function

End Module
