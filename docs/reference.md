# キー操作と設定

## キー操作

メニューは Alt+F のように、Alt と表示されている文字のキーで開きます。
`Ctrl+K E` は、Ctrl+K を押して離してから E を押す操作です。

### ファイルとタブ

| キー | 操作 |
|---|---|
| Ctrl+N | 新しいファイル |
| Ctrl+O | フォルダを開く |
| Ctrl+S | 保存 |
| Ctrl+K S | 名前を付けて保存 |
| Ctrl+W | タブを閉じる |
| Alt+. | 次のタブ |
| Alt+, | 前のタブ |
| Ctrl+K Enter | タブを固定 |
| Ctrl+K , | 設定 |
| Ctrl+Q | 終了 |

一覧で選んだだけのファイルは仮のタブで開き、次に選んだファイルと入れ替わります。
編集するか、ダブルクリックするか、固定すると残ります。

### 編集

| キー | 操作 |
|---|---|
| Ctrl+Z | 元に戻す |
| Ctrl+Y | やり直し |
| Ctrl+X | 切り取り |
| Ctrl+C | コピー |
| Ctrl+V | 貼り付け |
| Ctrl+A | すべて選択 |
| Ctrl+/ | 行コメントの切り替え |
| Alt+Up | 行を上へ移動 |
| Alt+Down | 行を下へ移動 |
| Ctrl+Enter | 下に行を挿入 |
| Ctrl+K K | 行を削除 |
| Ctrl+K J | 行を結合 |
| Ctrl+K O | 行を並べ替え |
| Ctrl+F | 検索 |
| Ctrl+R | 置換 |
| F3 | 次を検索 |
| Shift+F3 | 前を検索 |
| Ctrl+G | 行へ移動 |
| Ctrl+K M | 対応する括弧へ移動 |
| Ctrl+K [ | 折りたたみの切り替え |
| Ctrl+K 0 | すべて折りたたむ |
| Ctrl+K 9 | すべて展開 |

選択範囲がないときの切り取りとコピーは、行全体が対象です。

### 画面の移動

| キー | 操作 |
|---|---|
| Ctrl+B | サイドバーの切り替え |
| Ctrl+0 | サイドバーへ移動 |
| Ctrl+K E | エクスプローラー |
| Ctrl+K F | 複数ファイルを検索 |
| Ctrl+K R | 複数ファイルを置換 |
| Ctrl+K C | 変更 |
| F6 | 次の領域へ移動 |
| Shift+F6 | 前の領域へ移動 |
| Ctrl+K Left | 左のペインへ移動 |
| Ctrl+K Right | 右のペインへ移動 |
| Ctrl+K Up | 上のペインへ移動 |
| Ctrl+K Down | 下のペインへ移動 |

ペインは「表示」メニューかタブの ⋮ から、右または下に分割します。

### エクスプローラー

| キー | 操作 |
|---|---|
| Enter、Space | ファイルを開く、フォルダを開閉する |
| Left、Right | フォルダを閉じる、開く |
| / | 名前で絞り込む |
| M、Shift+Enter | 作成、名前の変更、複製、削除のメニュー |
| R | 最新の状態に更新 |

日本語入力がオンのままでも、`/` のキーで絞り込みを始められます。

### 複数ファイルの検索

| キー | 操作 |
|---|---|
| Alt+C | 大文字と小文字を区別する |
| Alt+R | 正規表現を使う |
| Alt+A | すべて置換 |
| Enter | 選んだ結果を開く。置換欄では選んだ1件を置換する |
| Tab | 次の欄へ移動 |

「含める」と「除外」には `*.cs, src/**` のように、コンマで区切って書きます。

### Git

| キー | 操作 |
|---|---|
| Ctrl+K D | このファイルの差分を開く |
| F7 | 差分の次の変更・競合へ |
| Shift+F7 | 差分の前の変更・競合へ |
| Alt+F5 | 次の変更へ移動 |
| Shift+Alt+F5 | 前の変更へ移動 |

「変更」パネルの一覧では、次のキーも使えます。

| キー | 操作 |
|---|---|
| Enter | 差分、または競合の解決画面を開く |
| Space、S | ステージ、ステージ解除 |
| A | すべてステージ |
| U | すべてステージ解除 |
| D | 変更を破棄 |
| Shift+D | すべての変更を破棄 |
| O | ファイルそのものを開く |
| R | 更新 |

プル、プッシュ、新しいブランチは、パネルの ⋮ メニューにあります。

### 差分

作業ツリーのファイルとの差分では、右側をそのまま編集して保存できます。
「⋯」の行で Enter を押すと、隠れている行が開きます。
「上下」と「全体」で、並べ方と表示する範囲を切り替えます。

### 競合の解決

上に両方のブランチの内容、下に結果が並びます。

| キー | 操作 |
|---|---|
| F7、Shift+F7 | 次、前の競合へ移動 |
| F6 | Incoming、Current、結果の順に移動 |
| Space、Enter | Incoming か Current にいるとき、その側の採用を切り替える |

両方を採用することも、結果を直接書き換えることもできます。
順序の入れ替えや、すべてを一度に採用する操作は ⋮ メニューにあります。
「完了」を押すと、ファイルを保存してステージします。
途中で保存すると、残りの競合は競合の印としてファイルに残ります。

### プルリクエスト

「差分」メニューの「プルリクエストを開く…」で番号か URL を入力するか、`cs-ttt <プルリクエストの URL>` で起動します。
サイドバーの PR パネルに説明と変更されたファイルが並び、ファイルを選ぶと差分が開きます。
対応しているのは github.com だけです。[GitHub CLI](https://cli.github.com) でログインしておく必要があります。

### ターミナル

| キー | 操作 |
|---|---|
| Ctrl+T | ターミナルの切り替え |
| Alt+T | ターミナルの最大化 |
| Ctrl+K T | 新しいターミナル |
| Alt+PageDown | 次のターミナル |
| Alt+PageUp | 前のターミナル |
| Shift+PageUp、Shift+PageDown | 過去の出力へスクロール |
| Ctrl+C | 選択中はコピー、それ以外はプログラムへ送る |

ターミナルの中では、Ctrl+T、Alt+T、Alt+PageUp、Alt+PageDown、Ctrl+B、Ctrl+Q、F6、Shift+F6 だけがエディタの操作になります。
ほかのキーはシェルに届きます。

## 設定

`Ctrl+K ,` で settings.json が開きます。保存するとすぐに反映されます。

| OS | 場所 |
|---|---|
| macOS、Linux | `~/.config/cs-ttt/settings.json` (`XDG_CONFIG_HOME` があればその中) |
| Windows | `%APPDATA%\cs-ttt\settings.json` |

別のファイルを使うときは `cs-ttt --config <ファイル>` で指定します。
リポジトリに置いたファイルを指定すれば、チームで同じ設定を共有できます。

書かなかった項目には既定値が使われます。コメントと末尾のコンマも書けます。

| 項目 | 既定値 | 内容 |
|---|---|---|
| `editor.tabSize` | `4` | インデントの幅。既存のファイルでは中身から判断する |
| `editor.insertSpaces` | `true` | タブの代わりに空白を入れる |
| `editor.autoIndent` | `true` | 改行したときにインデントを引き継ぐ |
| `editor.autoDedent` | `true` | 閉じ括弧を打ったときにインデントを戻す |
| `editor.lineNumbers` | `true` | 行番号を表示する |
| `editor.syntaxHighlighting` | `true` | シンタックスハイライトを使う |
| `editor.encoding` | `"utf-8"` | 新しいファイルの文字コード。`"utf-8"`、`"utf-8-bom"`、`"shift_jis"` |
| `editor.insertFinalNewline` | `true` | 保存するときに末尾へ改行を付ける |
| `editor.trimTrailingWhitespace` | `false` | 保存するときに行末の空白を消す |
| `editor.diffMode` | `"split"` | 差分の並べ方。`"split"` は左右、`"unified"` は上下 |
| `editor.diffContext` | `"changes"` | `"changes"` は変更の周辺だけ、`"full"` はファイル全体を表示する |
| `explorer.showHidden` | `true` | `.` で始まるファイルを表示する |
| `explorer.showGitIgnored` | `true` | Git が無視するファイルを表示する |
| `explorer.gitStatusColors` | `true` | Git の状態で色を変える |
| `explorer.useTrash` | `true` | 削除したファイルをゴミ箱に移す。`false` は完全に削除する |
| `search.debounce` | `350` | 入力してから検索を始めるまでのミリ秒 |
| `git.pollInterval` | `5` | 「変更」パネルを更新する間隔の秒数。`0` は自動で更新しない |
| `terminal.shell` | `""` | 使うシェル。空なら OS の既定 |
| `terminal.args` | `[]` | シェルに渡す引数 |
| `terminal.scrollback` | `1000` | 残しておく過去の出力の行数 |
| `terminal.ctrlVPastes` | `true` | Ctrl+V で貼り付ける。`false` はプログラムへ送る |

## 文字コード

開くときに BOM 付き UTF-8、UTF-8、Shift_JIS の順に判断し、保存するときは元の文字コードを保ちます。
どれでもないファイルは、壊さないように開きません。

ステータスバーの文字コードを押すと、別の文字コードで開き直すか、変換して保存できます。
Shift_JIS にない文字を入れて保存しようとすると、UTF-8 での保存を提案します。

ASCII だけのファイルは文字コードを判断できません。
`editor.encoding` が `"shift_jis"` のときは Shift_JIS、それ以外は UTF-8 として扱います。

EUC-JP などのファイルは、偶然 Shift_JIS としても読めると文字化けして開くことがあります。
