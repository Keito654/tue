# キー操作と設定

## キー操作

メニューは Alt+F のように、Alt と表示されている文字のキーで開きます。
`Ctrl+K E` は、Ctrl+K を押して離してから E を押す操作です。
Ctrl+K か Ctrl+L を押すと、画面の下に「次のキーを待っています」と出ます。待つ時間に制限はありません。Esc で取り消せます。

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
| Ctrl+P | コマンドパレット |
| Ctrl+Q | 終了 |

タブの移動には Ctrl+PageDown と Ctrl+PageUp も使えます。
Alt+. と Alt+, は、macOS・Linux では kitty や Ghostty のような kitty keyboard protocol 対応端末で動き、Windows でもそのまま動きます。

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
| Shift+Alt+A | ブロックコメントの切り替え |
| Ctrl+K Ctrl+C | 行コメントの追加 |
| Ctrl+K Ctrl+U | 行コメントの削除 |
| Alt+Up | 行を上へ移動 |
| Alt+Down | 行を下へ移動 |
| Ctrl+Enter | 下に行を挿入 |
| Alt+Delete | 単語の終わりまで削除 |
| Alt+Backspace | 単語の始まりまで削除 |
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
| Alt+Z | 右端での折り返しの切り替え |

選択範囲がないときの切り取りとコピーは、行全体が対象です。
右端での折り返しは、Alt+Z か「表示」メニューで、開いているすべてのファイルについて一時的に切り替えられます。settings.json は書き換えません。次に起動したときか settings.json を保存したときに、`editor.wordWrap` の値に戻ります。
Alt を押しながらホイールを回すと、横にスクロールします。Shift でも同じですが、Windows Terminal や VS Code のターミナルのように、Shift を押している間のホイールをアプリに渡さない端末では動きません。
Alt+Backspace (Mac では Option+Delete) は、macOS・Linux では kitty keyboard protocol 対応端末で動き、Windows でもそのまま動きます。単語削除には Ctrl+Backspace も使えます。ほかの端末では Alt+Shift+Left や Ctrl+Shift+Left で単語を選択してから削除します。
Ctrl+/ はキー入力が文字を送る環境や ConPTY で動きます。Windows の一部キーボード配列 (`VK_OEM_2` が文字を送らない環境) では、「編集」メニューの「行コメントの切り替え」を使ってください。
macOS では、⌘/ をアプリに渡す kitty keyboard protocol 対応端末なら、⌘/ でも切り替えられます。
CSS、HTML、XML、Markdown のように行コメントがない種類のファイルでは、行コメントの各キーは、対象の行全体を1つのブロックコメントで囲みます。
ブロックコメントは、kitty keyboard protocol 対応端末なら Ctrl+Shift+A でも切り替えられます。
Mac で Shift+Alt+A (Shift+Option+A) を使うには、Option を Alt として送るように端末を設定します。設定できない端末では、「編集」メニューの「ブロックコメントの切り替え」を使ってください。

### Markdown プレビュー

| キー | 操作 |
|---|---|
| Ctrl+K V | Markdown プレビュー |

`.md` と `.markdown` のファイル、まだ名前のないファイルを、整形した見た目で表示します。
カーソルのある場所から表示し、もう一度押すと元のテキストに戻ります。
「表示」メニューの「Markdown プレビューを右に分割して開く」を使うと、書きながら右側で確かめられます。

保存していない内容も表示し、編集すると少し遅れて追いつきます。
プレビューの中でも、選択、コピー、検索、保存ができます。書き換えはできません。
文章はペインの幅、広いときは80桁で折り返します。表とコードは折り返さないので、横にスクロールしてください。
折り返した行をコピーすると、折り返しの位置に改行が入ります。検索も画面の行ごとに行います。

### 言語サーバー

言語サーバーを入れておくと、対応するファイルを開いたときに自動で起動します。

| キー | 操作 |
|---|---|
| Ctrl+Space | 補完候補を表示 |
| Ctrl+K I | 型と説明を表示 |
| F12 | 定義へ移動 |
| Shift+F12 | 実装へ移動 |
| Ctrl+L T | 型の定義へ移動 |
| Ctrl+L R | 参照を検索 |
| Ctrl+L B | 前の場所へ戻る |
| F2 | 名前を変更 |
| Ctrl+L E | ドキュメントの整形 |
| Ctrl+L P | 問題の一覧 |
| F8 | 次の問題へ移動 |
| Shift+F8 | 前の問題へ移動 |

次の操作には、もう1つキーがあります。Ctrl+Space を日本語入力の切り替えに使っているときなどに使ってください。

| キー | 操作 |
|---|---|
| Ctrl+U | 補完候補を表示 |
| Ctrl+L I | 実装へ移動 |
| Ctrl+L N | 名前を変更。kitty や Ghostty では F2 が届かないため、こちらを使う |

サーバーの再起動は「コード」メニューにあります。

補完候補は、単語を打ち始めるか `.` などを打つと自動で開きます。
Up、Down、PageUp、PageDown で選び、Enter か Tab で決定します。Esc で閉じると、その単語の間は開きません。

名前の変更は、開いているファイルでは保存前の編集になり、元に戻せます。
開いていないファイルはディスク上で書き換えるので、その前に確認します。
開いていないファイルが UTF-8 でないときは、言語サーバーが正しく読めないため変更を中止します。そのファイルを開いてからやり直してください。

エラーと警告は、本文の下線、行番号の色、スクロールバーの印で示します。左下の件数を押すと一覧が開きます。

ステータスバーの言語名の横に、サーバーの状態が出ます。

| 表示 | 状態 |
|---|---|
| `(LSP)` | 使える |
| `(LSP 起動中)` | 起動している |
| `(LSP エラー)` | 止まった。押すと理由を表示する |
| なし | 対応するサーバーがない |

よく使うサーバーは次のように入れます。`PATH` にあるプログラムだけを使うので、入れたあとに tue を起動し直してください。

| 言語 | 入れ方 |
|---|---|
| C# | `dotnet tool install --global roslyn-language-server --prerelease` |
| Python | `npm install --global pyright` |
| TypeScript、JavaScript | `npm install --global typescript-language-server typescript` |
| HTML、CSS、JSON | `npm install --global vscode-langservers-extracted` |
| Bash | `npm install --global bash-language-server` |
| Go | `go install golang.org/x/tools/gopls@latest` |
| Rust | `rustup component add rust-analyzer` |
| C、C++ | OS のパッケージの `clangd` |

ほかに Dart、Dockerfile、Elixir、Haskell、Java、Kotlin、Lua、Markdown、PHP、Ruby、Svelte、Terraform、Vue、YAML、Zig のサーバーを知っています。
それ以外のサーバーは[設定](#言語サーバーの設定)で追加できます。

C# のサーバーは、プロジェクトを読み終えるまで数十秒かかることがあります。その間は、定義や候補が見つかりません。
HTML、CSS、JSON のサーバーは、問題の表示と整形などに使えます。補完候補は出しません。

> [!WARNING]
> 言語サーバーには、開いたフォルダにあるコードを実行するものがあります。たとえば C# のサーバーは、プロジェクトを読み込むときに MSBuild の処理を実行します。
> 信頼できないフォルダを開く前に、`lsp.enabled` を `false` にしてください。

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
| M、Shift+Enter | 作成、名前の変更、移動、複製、削除、ファイルマネージャーで開くメニュー |
| R | 最新の状態に更新 |

移動するには、ファイルやフォルダのメニューで「移動」を選び、移動先のフォルダのメニューで「ここに移動」を選びます。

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
正規表現で置換するときは、`$1` や `${名前}` で一致した部分の一部を使えます。
対応するグループがない `$HOME` などは、書いたとおりの文字になります。`$1` という文字を入れるには `$$1` と書きます。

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

プル、プッシュ、同期、フェッチ、新しいブランチは、パネルの ⋮ メニューにあります。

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

「差分」メニューの「プルリクエストを開く…」で番号か URL を入力するか、`tue <プルリクエストの URL>` で起動します。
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
「表示」メニューの「ターミナルをタブで開く」と「ターミナルを右に分割して開く」で、コードの横のタブでも使えます。
ただし Alt+. のような Alt と一部の記号の組み合わせは、kitty keyboard protocol 対応端末で届きます。タブの移動は Ctrl+PageDown、Ctrl+PageUp であればどの端末でも使えます。

Linux でターミナルを使うには、カーネル 5.3 以降が必要です。

### Windows Terminal でのキー割り当て

Windows Terminal の既定のキー割り当ては、Alt+Up、Alt+Down、Alt+Left、Alt+Right、Alt+Shift+Left、Ctrl+0、ターミナルの Ctrl+V と衝突します。
これらを使う場合は、必要に応じて Windows Terminal 側のキー割り当てを解除してください。

代替キーとして次も使えます。

- 単語の削除・選択: Ctrl+Backspace、Ctrl+Shift+Left
- タブの移動: Ctrl+PageDown、Ctrl+PageUp
- サイドバーの切り替え・領域の移動: Ctrl+B、F6、Shift+F6

## 設定

`Ctrl+K ,` で settings.json が開きます。保存するとすぐに反映されます。

| OS | 場所 |
|---|---|
| macOS、Linux | `~/.config/tue/settings.json` (`XDG_CONFIG_HOME` があればその中) |
| Windows | `%APPDATA%\tue\settings.json` (`XDG_CONFIG_HOME` は使わず常にこの場所) |

別のファイルを使うときは `tue --config <ファイル>` で指定します。
リポジトリに置いたファイルを指定すれば、チームで同じ設定を共有できます。

書かなかった項目には既定値が使われます。コメントと末尾のコンマも書けます。
読めない内容のときは、ステータスバーに理由を表示します。設定は起動時なら既定値、起動後ならそれまでのままです。

| 項目 | 既定値 | 内容 |
|---|---|---|
| `theme` | `"default-dark"` | 色のテーマの名前。組み込みのテーマか、[自分で足したテーマ](#テーマ) |
| `appearance.icons` | `"none"` | `"nerd-font"` は [Nerd Font](https://www.nerdfonts.com) の記号を使い、ファイルの種類のアイコンも出す。端末のフォントが Nerd Font でないと四角になる |
| `appearance.overrides` | `{}` | 記号の名前と、代わりに出す文字の組。[記号の名前](#記号) |
| `appearance.scrollbarGlyphs` | `"blocks"` | スクロールバーの Git の印に使う文字。`"legacy"` は対応するフォントで位置がより細かくなる |
| `appearance.colorDepth` | `"auto"` | 端末に送る色の数。`"truecolor"` は約1677万色、`"256"` は256色。次に起動したときから変わる |
| `appearance.pointerShapes` | `true` | マウスポインターの形を場所に合わせて変える |
| `appearance.highlightActiveGroupBorder` | `true` | 作業中の分割の枠を目立たせる |
| `appearance.highlightDividers` | `true` | 幅を変えられる境目を、ポインターが載ったときに目立たせる |
| `appearance.animations` | `false` | 画面の動きを付ける |
| `appearance.animationDuration` | `150` | 動きにかけるミリ秒。1 から 2000 |
| `editor.tabSize` | `4` | インデントの幅。既存のファイルでは中身から判断する |
| `editor.insertSpaces` | `true` | タブの代わりに空白を入れる |
| `editor.autoIndent` | `true` | 改行したときにインデントを引き継ぐ |
| `editor.autoDedent` | `true` | 閉じ括弧を打ったときにインデントを戻す |
| `editor.lineNumbers` | `true` | 行番号を表示する |
| `editor.wordWrap` | `false` | 長い行を右端で折り返して表示する。ファイルの内容は変わらない。コミットの内容の表示も折り返す。差分、競合の解決画面、Markdown プレビューには影響しない |
| `editor.wordWrapColumn` | `0` | 折り返す桁。`0` は表示の右端 |
| `editor.wordWrapBreak` | `"word"` | `"word"` は単語の切れ目で、`"character"` は文字単位で折り返す |
| `editor.indentGuides` | `false` | インデントの縦線を引く |
| `editor.highlightFirstIndentGuide` | `true` | いちばん外側のインデントの縦線も、カーソルがあるときに目立たせる |
| `editor.scrollLines` | `0` | 上下にスクロールするコマンドで動く行数。`0` は表示の高さの半分 |
| `editor.mouseScrollLines` | `3` | ホイール1目盛りで動く行数。1 から 20 |
| `editor.showTrailingNewline` | `true` | 末尾の改行の後ろの空行を表示する |
| `editor.cursorStyle` | `""` | カーソルの形。`"block"`、`"underline"`、`"bar"`。空なら端末の設定に従う |
| `editor.gitGutter` | `true` | 変更した行の印を行番号の横に出す |
| `editor.scrollbarGitMarks` | `true` | 変更した行の印をスクロールバーに出す。`editor.gitGutter` も要る |
| `editor.inlineBlame` | `false` | カーソルのある行の右に、最後に変えた人と時期を出す |
| `editor.menuBar` | `true` | メニューバーを表示する |
| `editor.transparentBackground` | `false` | 背景を塗らず、端末の背景を見せる |
| `editor.tabBarStyle` | `"extended"` | タブの並び。`"extended"` は3行、`"hidden"` は区切りの1行だけ、`"auto-hide"` はポインターを載せたときだけ出す |
| `editor.gutterStyle` | `"compact"` | 行番号の左右の余白。`"minimal"`、`"compact"`、`"extended"` の順に広い |
| `editor.borderStyle` | `"rounded"` | 枠の線。`"theme"` と `"default"` はテーマの線、ほかに `"sharp"`、`"double"`、`"bold"`、`"ascii"`、`"none"` |
| `editor.selectionStyle` | `"background"` | 選択範囲の見せ方。`"invert"` は文字と背景の色を入れ替える |
| `editor.fullLineSelection` | `false` | 改行を含む選択を、行の右端まで塗る |
| `editor.bracketPairColorization` | `false` | 括弧の色を深さで変える |
| `editor.previewTabs` | `true` | 1回のクリックで開いたファイルを、次に開くファイルと入れ替わるタブに出す |
| `editor.focusOnOpen` | `false` | 1回のクリックでファイルを開いたときにエディタへ移る |
| `editor.autoClosing.brackets` | `false` | 開き括弧を打ったときに閉じ括弧も入れる |
| `editor.autoClosing.quotes` | `false` | 引用符を打ったときに閉じる引用符も入れる |
| `editor.autoClosing.skipClosing` | `true` | 自動で入った閉じ括弧と同じ文字を打つと、その後ろへ進む |
| `editor.autoClosing.deletePairs` | `true` | 自動で入った空の組の中で Backspace を押すと、両方消す |
| `editor.autoClosing.inStrings` | `false` | 文字列の中でも自動で閉じる |
| `editor.autoClosing.plainText` | `false` | 言語が分からないファイルでも自動で閉じる |
| `editor.autoSurround.enabled` | `true` | 選択して括弧か引用符を打つと、選択範囲を囲む |
| `editor.autoSurround.extraPairs` | `[]` | 囲むのに使う文字の組を足す。`[["«", "»"]]` のように開きと閉じを1文字ずつ書く |
| `editor.autoReload` | `true` | 開いているファイルをほかのプログラムが変更したら、自動で読み込み直す。保存していない変更があるファイルは読み込み直さない |
| `editor.syntaxHighlight` | `true` | シンタックスハイライトを使う |
| `editor.encoding` | `"utf-8"` | 新しいファイルの文字コード。`"utf-8"`、`"utf-8-bom"`、`"shift_jis"` |
| `editor.insertFinalNewline` | `true` | 保存するときに末尾へ改行を付ける |
| `editor.trimTrailingWhitespace` | `false` | 保存するときに行末の空白を消す |
| `editor.diffMode` | `"split"` | 差分の並べ方。`"split"` は左右、`"unified"` は上下 |
| `editor.diffContext` | `"changes"` | `"changes"` は変更の周辺だけ、`"full"` はファイル全体を表示する |
| `editor.diffWordWrap` | `false` | 差分の長い行を折り返す |
| `editor.diffHighContrast` | `false` | 差分の行の文字にも赤と緑を使う |
| `editor.diffEmphasizeCollapsedRows` | `false` | 差分で隠した行の見出しを目立たせる |
| `editor.diffSigns` | `false` | 差分の行に `+` と `-` を出す |
| `editor.diffSignsColor` | `true` | `+` と `-` に色を付ける |
| `editor.diffGutterHighlight` | `true` | 差分の色を行番号の背景にも付ける |
| `editor.diffColorGutterNumbers` | `false` | 変更した行の行番号に色を付ける |
| `editor.diffScrollbarGitMarks` | `false` | 差分の変更箇所をスクロールバーに出す |
| `explorer.showHidden` | `true` | `.` で始まるファイルを表示する |
| `explorer.showGitIgnored` | `true` | Git が無視するファイルを表示する |
| `explorer.gitStatusColors` | `true` | Git の状態で色を変える |
| `explorer.dimStagedGitColors` | `false` | ステージ済みのファイルの色を薄くする |
| `explorer.autoReveal` | `false` | 開いているファイルをエクスプローラーでも選ぶ |
| `explorer.compactFolders` | `true` | フォルダが1つだけ入ったフォルダを1行にまとめる |
| `explorer.folderIcons` | `false` | フォルダにもアイコンを出す。`appearance.icons` が `"nerd-font"` のときだけ効く |
| `explorer.useTrash` | `true` | 削除したファイルをゴミ箱に移す。`false` は完全に削除する |
| `sidebar.width` | `30` | サイドバーの幅 |
| `sidebar.tabStyle` | `"label"` | サイドバーの見出し。`"label"` は名前、`"label-icon"` は名前とアイコン、`"icon"` はアイコン |
| `sidebar.panelOrder` | `[]` | サイドバーの見出しを並べる順。書かなかった見出しは後ろに続く |
| `panel.position` | `"bottom"` | ターミナルと問題のパネルの場所。`"right"` は右 |
| `quickOpen.showHidden` | `false` | ファイル名の検索に `.` で始まるファイルを含める |
| `quickOpen.showGitIgnored` | `false` | ファイル名の検索に Git が無視するファイルを含める |
| `search.debounce` | `350` | 入力してから検索を始めるまでのミリ秒 |
| `git.fileView` | `"list"` | 変更したファイルの並べ方。`"tree"` はフォルダごとの木 |
| `git.pollInterval` | `5` | 「変更」パネルを更新する間隔の秒数。`0` は自動で更新しない |
| `terminal.shell` | `""` | 使うシェル。空なら OS の既定 |
| `terminal.args` | `[]` | シェルに渡す引数 |
| `terminal.scrollback` | `1000` | 残しておく過去の出力の行数 |
| `terminal.ctrlVPastes` | `true` | Ctrl+V で貼り付ける。`false` はプログラムへ送る |
| `terminal.padding_x` | `1` | ターミナルの左右の余白の桁数 |
| `terminal.selectionStyle` | `"background"` | ターミナルの選択範囲の見せ方。`"invert"` は文字と背景の色を入れ替える |
| `markdown.wrapWidth` | `80` | Markdown プレビューの行の最大の幅 |
| `lsp.enabled` | `true` | 言語サーバーを使う |
| `lsp.servers` | `{}` | 言語サーバーの追加と変更 |

### テーマ

組み込みのテーマは [ttt](https://github.com/eugenioenko/ttt) のものです。`theme` には次の名前を書きます。

`aurora`、`bubblegum`、`default-dark`、`default-light`、`dracula`、`high-contrast-dark`、`high-contrast-light`、`hotline`、`monokai`、`neon-dark`、`nord`、`one-dark`、`patagonia`、`rainy-day`、`rainy-day-dark`、`solarized-dark`、`solarized-light`、`turbo-vision`、`ukiyo-e`、`vermeer`、`virtru-dark`、`vscode-dark-plus`、`zenith`

自分のテーマは、`settings.json` と同じフォルダの `themes/<名前>.json` に置きます。組み込みのテーマと同じ名前にすると、自分のテーマが使われます。
形式は [ttt のテーマ](https://tttedit.dev/guides/themes/)と同じで、書かなかった色はほかの色から決まります。

```jsonc
{
  "default": { "fg": "#d8dee9", "bg": "#2e3440" },
  "editor": { "selection": { "bg": "#434c5e" }, "bracketColors": ["yellow", "magenta", "#88c0d0"] },
  // コードの色。"bold" と "italic" も書ける
  "syntax": { "comment": { "fg": "#616e88", "italic": true } },
  // VS Code のテーマの tokenColors もそのまま書ける。当てはまる規則があれば "syntax" より優先する
  "tokenColors": [{ "scope": "keyword.control", "settings": { "foreground": "#81a1c1" } }]
}
```

設定やテーマの名前を変えると、開いている画面の色もすぐに変わります。テーマのファイルを書き直したときは、`settings.json` を保存し直すと読み直します。

### 記号

`appearance.overrides` で、画面の記号を好きな文字に変えられます。`appearance.icons` がどちらの値でも、ここに書いた文字が優先されます。
書けるのは半角1文字だけです。それ以外の文字や知らない名前は使わず、ステータスバーで知らせます。

```json
{
  "appearance": { "overrides": { "chevron-right": "▸", "chevron-down": "▾" } }
}
```

| 名前 | 使う場所 |
|---|---|
| `chevron-right`、`chevron-down` | 閉じた項目と開いた項目 |
| `chevron-left` | 閉じた検索の条件 |
| `chevron-up` | 開いた選択肢 |
| `arrow-left`、`arrow-right` | はみ出したタブの送り |
| `close` | 閉じるボタン |
| `dirty` | 保存していない変更 |
| `lock` | 読み取り専用のタブ |
| `more` | メニューを開くボタン |
| `ellipsis` | 省略した行 |
| `add`、`remove`、`discard` | ステージ、ステージ解除、変更の破棄 |
| `replace`、`replace-all` | 置換、すべて置換 |
| `branch`、`commit` | ブランチ、コミット |
| `panel-explorer`、`panel-search`、`panel-changes`、`panel-pull-request` | サイドバーの見出し |
| `function`、`class`、`interface`、`module`、`field`、`constant`、`variable`、`string`、`keyword`、`snippet`、`symbol` | 補完候補の種類 |

### 言語サーバーの設定

`lsp.servers` には、サーバーの名前ごとに次の項目を書きます。

| 項目 | 内容 |
|---|---|
| `command` | プログラムと引数。プログラムは `PATH` にある名前か絶対パス |
| `languages` | 拡張子かファイル名と、LSP の言語 ID の組 |
| `initializationOptions` | 起動するときにサーバーへ渡す値 |
| `settings` | サーバーが読む設定 |

```json
{
  "lsp": {
    "servers": {
      "pyright": {
        "settings": { "python": { "analysis": { "typeCheckingMode": "strict" } } }
      },
      "nil": {
        "command": ["nil"],
        "languages": { ".nix": "nix" }
      }
    }
  }
}
```

次の名前は組み込みなので、変える項目だけを書けば足ります。ほかの名前では `command` と `languages` が必要です。

`roslyn`、`csharp-ls`、`pyright`、`ruff`、`typescript-language-server`、`tsc`、`bash-language-server`、`clangd`、`gopls`、`rust-analyzer`、
`vscode-css-language-server`、`vscode-html-language-server`、`vscode-json-language-server`、`yaml-language-server`、`marksman`、`docker-langserver`、
`dart`、`elixir-ls`、`haskell-language-server`、`lathe`、`jdtls`、`kotlin-language-server`、`lua-language-server`、`phpactor`、`ruby-lsp`、
`svelteserver`、`terraform-ls`、`vue-language-server`、`zls`

1つのファイルに使うサーバーは1つです。複数が当てはまるときは `lsp.servers` に書いた順、次に上の順で、最初に見つかったものを使います。
設定を保存すると、内容が変わったサーバーだけが起動し直します。

## ファイルの保存

保存すると、元のファイルに直接書き込みます。リンク、所有者、権限は変わりません。
ディスクの空きが足りないときは、元のファイルに触れずに保存を中止します。
書き込みの途中で失敗したときは、書き込もうとした内容を残した一時ファイルの場所を表示します。
途中で電源が切れたときは表示できません。一時フォルダの `tue-` で始まるファイルを探してください。
書き込み禁止のファイルは上書きしません。

開いている間にほかのプログラムがファイルを変更すると、約2秒以内に表示を更新します。
保存していない変更があるときは更新せず、編集中の内容を残してステータスバーで知らせます。
`editor.autoReload` を `false` にすると、タブの内容はそのままです。ただし、変更の破棄や置換など tue 自身の操作のあとには更新します。
ほかのプログラムが変更したファイルに保存するときは、上書きする前に確認します。

CRLF や LF が混ざったファイルでは、変更していない行の改行をそのまま残します。
ステータスバーには「改行混在」と表示されます。新しい行には、そのファイルで多いほうの改行を使います。

## 文字コード

開くときに BOM 付き UTF-8、UTF-8、Shift_JIS の順に判断し、保存するときは元の文字コードを保ちます。
どれでもないファイルは、壊さないように開きません。

ステータスバーの文字コードを押すと、別の文字コードで開き直すか、変換して保存できます。
Shift_JIS にない文字を入れて保存しようとすると、UTF-8 での保存を提案します。

Shift_JIS には、「≒」のように符号を2つ持つ文字があります。変更していない部分は元の符号のまま保存します。
「〜」と「～」のように片方しか Shift_JIS にない文字は、もう一方に置き換えて保存します。
Shift_JIS のファイルを検索するときは、どちらを入力しても見つかります。

ASCII だけのファイルは文字コードを判断できません。
`editor.encoding` が `"shift_jis"` のときは Shift_JIS、それ以外は UTF-8 として扱います。

半角カナのほかに日本語がない短い Shift_JIS のファイルは、偶然 UTF-8 としても読めると文字化けして開くことがあります。
ステータスバーの文字コードから、Shift_JIS で開き直してください。

EUC-JP などのファイルは、偶然 Shift_JIS としても読めると文字化けして開くことがあります。
