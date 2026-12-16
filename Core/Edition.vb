' 無料版/有料版の出し分け(無料版ビルド)。
' 無料版: 基本ルール(拡張子カテゴリ+日付)での自動振り分け、空フォルダ削除、
' 一定期間経過ファイルのアーカイブ提案、実行前プレビュー、操作ログと元に戻す。
' 有料版(BOOTHで販売予定): 複数ルールセット、重複ファイル検出、定期レポート。
' 有料版の実装はこのリポジトリには含まれず、無料版では案内表示のみ行う。
' 版はビルドで固定され、実行時の切替はない。

Public Enum Edition
    Free = 0
    Pro = 1
End Enum

Public Module EditionGate

    Public ReadOnly Property Current As Edition
        Get
            Return Edition.Free
        End Get
    End Property

    Public ReadOnly Property IsPro As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property DisplayName As String
        Get
            Return "無料版"
        End Get
    End Property

    ' --- 無料版で使えるもの ---
    Public ReadOnly Property CanBasicSort As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanRemoveEmptyFolders As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanArchiveProposal As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanWatchFolder As Boolean
        Get
            Return True
        End Get
    End Property

    ''' <summary>拡張子・キーワードの簡単ルールは無料版・有料版共通。</summary>
    Public ReadOnly Property CanUseSimpleRules As Boolean
        Get
            Return True
        End Get
    End Property

    ' --- 有料版のみ(無料版では案内表示だけ) ---
    Public ReadOnly Property CanUseRuleSets As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanDetectDuplicates As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanPeriodicReport As Boolean
        Get
            Return False
        End Get
    End Property

    ''' <summary>有料版機能を無料版で呼んだときの案内文。</summary>
    Public Function ProOnlyMessage(featureName As String) As String
        Return $"{featureName}は有料版の機能です。" &
               "無料版では基本ルールの自動振り分けと空フォルダ削除が使えます。"
    End Function

End Module
