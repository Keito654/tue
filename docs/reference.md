# キー操作と設定

## キー操作

キーは VS Code の Windows 版と Linux 版に合わせています。macOS の VS Code のキーは「Cmd を使うキー」の列にあります。
1つの操作に複数のキーがあるときは、どれでも使えます。メニューとコマンドパレットには、使っている端末から届く最初のキーが出ます。

`Ctrl+K E` は、Ctrl+K を押して離してから E を押す操作です。
Ctrl+K を押すと、画面の下に「次のキーを待っています」と出ます。待つ時間に制限はありません。Esc で取り消せます。
割り当てのないキーを続けて押したときは、何もせずにそのことを知らせます。日本語入力で確定した文字と貼り付けは、本文に入ります。
Ctrl+K で始まるキーは、Ctrl の代わりに Cmd でも押せます。

メニューは Alt+E のように、Alt と表示されている文字のキーで開きます。F10 でメニューバーに移り、矢印キーか文字のキーで選ぶこともできます。
macOS の多くの端末は、Option+Left と Option+Right を Alt+B、Alt+F と同じ符号で送ります。そのため、macOS では Alt+F を単語の移動に使います。「ファイル」メニューは F10 のあとに Enter で開いてください。

「オプション」メニューでは、見た目や動きの[設定](#設定)を選ぶだけで変えられます。有効なものには ✓ が付き、選ぶと settings.json に保存します。
行番号などの切り替えは、コマンドパレットにも「…の切り替え」という名前で出ます。

### 端末から届くキー

Ctrl+Shift+E のように、端末によっては届かないキーがあります。よく使う操作には、どの端末でも届く Ctrl+K で始まるキーを付けました。
Ctrl+Shift+文字の代わりは、Ctrl+K のあとに Shift+文字か、ttt と同じ文字のキーです。

| 端末 | 届かないキー |
|---|---|
| kitty、Ghostty など、kitty keyboard protocol に対応する端末 | F3 と、修飾キーのない F1、F2、F4。代わりは Ctrl+K G、Ctrl+Shift+P、Ctrl+K N など |
| Windows Terminal など、Windows の端末 | Ctrl+Shift+文字、Ctrl+数字、Ctrl+H、Ctrl+I、Ctrl+J、Ctrl+`、Ctrl+Alt+文字など、Ctrl と記号の多く |
| macOS のターミナルなど、ほかの端末 | 上の Windows の端末と同じ (Ctrl+J は届く)。Alt+. のような Alt と一部の記号、Ctrl+Enter も届かない |

次のキーは同じ符号で届くので、左側の働きになります。kitty keyboard protocol に対応する端末では区別できます。

- Tab と Ctrl+I、Enter と Ctrl+M、Backspace と Ctrl+H、Esc と Ctrl+[
- Windows の Ctrl+Enter と Ctrl+J
- Ctrl+文字と Ctrl+Shift+文字

Ctrl+/ はキー入力が文字を送る環境や ConPTY で動きます。Windows の一部のキーボード配列 (`VK_OEM_2` が文字を送らない環境) では、Ctrl+K Ctrl+C と Ctrl+K Ctrl+U を使ってください。

端末が自分の操作に使うキーも届きません。使うには、端末の設定で割り当てを外してください。

| 端末 | 既定で自分の操作に使うキー |
|---|---|
| Windows Terminal | Alt+矢印、Alt+Shift+矢印、Ctrl+Alt+Left、Ctrl+0、Ctrl+-、Ctrl+,、Ctrl+Insert、Shift+Insert、Ctrl+Alt+数字、Ctrl+Tab、Ctrl+V (貼り付け。結果は同じ)。Ctrl+Shift と A、C、D、F、K、M、N、P、T、V、W、数字の組み合わせ |
| macOS の Ghostty | Cmd と A、C、D、E、F、G、J、K、N、Q、T、V、W、Z、数字、Enter、`,`、`[`、`]` の組み合わせ。Shift+Cmd と F、G、J、P、V、Z、`[`、`]` の組み合わせ |

Cmd を使うキーは、kitty keyboard protocol に対応する端末が自分で使わずに渡したときだけ動きます。端末が使うキーでは Ctrl を使ってください。
macOS の VS Code では、Ctrl+B や Ctrl+N のような Ctrl+文字でカーソルを動かします。tue では macOS でも、これらを Windows 版と同じ操作に使います。次の Ctrl+E と Ctrl+U だけは macOS に合わせました。

Ghostty は既定で、Cmd と矢印などの組み合わせを Ctrl+文字と同じ符号で送ります。

| 押すキー | 届くキー | tue での働き |
|---|---|---|
| Cmd+Right | Ctrl+E | 行末へ移動 |
| Cmd+Backspace | Ctrl+U | 行頭まで削除 |
| Cmd+Left | Ctrl+A | **すべて選択** |

Cmd+Left を押したあとに文字を打つと、ファイル全体が置き換わります (Ctrl+Z で戻せます)。行頭へ移動するキーにするには、Ghostty の設定ファイルに次の行を足してください。

```
keybind = cmd+left=text:\x1b[H
```

この行は Home と同じ符号を送るので、シェルでも行頭へ移動します。
Mac で Alt を使うキーには、Option を Alt として送るように端末を設定します。

### キーの変更

Ctrl+K Ctrl+S で、すべてのコマンドとキーの一覧が開きます。名前、ID、キーで絞り込めます。

| キー | 操作 |
|---|---|
| Enter、ダブルクリック | 選んだコマンドのキーを変える。新しいキーを押して Enter で決める。続けて2つ押すと、2つ続けて押すキーになる |
| Delete | 選んだコマンドのキーをなくす |
| Tab | 「閉じる」「変更」「リセット」「解除」「JSON で編集」のボタンへ移る |
| Escape | 閉じる。新しいキーを待っている間は取り消し |

- 変更はすぐに保存されます。変えたコマンドには `*` が付き、「リセット」で既定のキーに戻ります。
- 同じキーを使うほかのコマンドがあれば、一覧の下に出ます。
- 新しいキーは、そのコマンドのキーをすべて置き換えます。複数のキーを割り当てるときは keybindings.json に書いてください。
- 端末が自分で使うキーは tue に届かないため、押しても入りません。

変更は settings.json と同じフォルダの keybindings.json に入ります。「JSON で編集」か、コマンドパレットの「keybindings.json を開く」で開けます。保存するとすぐに反映されます。
`tue --config <ファイル>` で起動したときは、そのファイルと同じフォルダの keybindings.json を使います。

```json
{
  "file.saveAs": "ctrl+alt+s",
  "tab.close": ["ctrl+w", "ctrl+k q"],
  "terminal.toggle": ""
}
```

- 左にコマンドの ID、右にキーを書きます。ID はコマンドパレットで名前の横に出ます。
- 書いたコマンドでは、既定のキーがすべて置き換わります。`""` にすると、キーがなくなります。
- 修飾キーは `ctrl`、`shift`、`alt`、`cmd` です。2つ続けて押すキーは空白で区切ります。
- キーの名前は、文字と記号のほかに `f1`～`f12`、`enter`、`escape`、`tab`、`space`、`backspace`、`delete`、`insert`、`home`、`end`、`pageup`、`pagedown`、`up`、`down`、`left`、`right` です。
- ほかのコマンドの既定のキーを書くと、書いたほうが優先されます。
- ttt と同じ形式です。ttt の古い形式 (`key` と `command` の一覧) も読めます。

読めない内容のときは、ステータスバーに理由を表示し、それまでのキーのまま動きます。

### ファイル

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+P、Ctrl+E (macOS 以外)、Ctrl+K Ctrl+P | Cmd+P、Alt+Cmd+Tab | ファイルを名前で開く |
| Ctrl+Shift+P、F1 | Shift+Cmd+P | コマンドパレット |
| Ctrl+Shift+O、Ctrl+K Shift+O | Shift+Cmd+O | シンボルへ移動 |
| Ctrl+N | Cmd+N | 新しいファイル |
| Ctrl+K Ctrl+O、Ctrl+O | Cmd+O | フォルダを開く |
| Ctrl+S | Cmd+S | 保存 |
| Ctrl+Shift+S、Ctrl+K Shift+S | Shift+Cmd+S | 名前を付けて保存 |
| Ctrl+K S | Alt+Cmd+S | すべて保存 |
| Ctrl+K P、Shift+Alt+C、Ctrl+Alt+C (macOS 以外)、Ctrl+K Ctrl+Alt+C | Alt+Cmd+C | 絶対パスをコピー |
| Ctrl+K Ctrl+Shift+C、Ctrl+Shift+Alt+C (macOS 以外)、Ctrl+K Ctrl+Shift+Alt+C | Shift+Alt+Cmd+C | 相対パスをコピー |
| Shift+Alt+R、Ctrl+Alt+R (macOS 以外) | Alt+Cmd+R | ファイルマネージャーで表示 |
| Alt+Left (macOS 以外)、Ctrl+Alt+-、Ctrl+K -、Ctrl+- (macOS) | | 前の場所へ戻る |
| Alt+Right (macOS 以外)、Ctrl+Shift+-、Ctrl+K Shift+- | | 次の場所へ進む |
| Ctrl+,、Ctrl+K , | Cmd+, | 設定 |
| Ctrl+K Ctrl+T | | テーマの選択 |
| Ctrl+K Ctrl+S、Ctrl+K Y | | キーの設定 |
| Shift+F10 | | メニューを表示 |
| Ctrl+Q | Cmd+Q | 終了 |

Ctrl+P の欄では、フォルダにあるファイルを名前で探します。`appcs` のように文字を飛ばして打っても、フォルダの名前を空白で区切って足しても見つかります。
何も打たないときは、最近開いた順に並びます。もう一度 Ctrl+P を押すと次の行へ移るので、Ctrl+P と Enter だけで直前のファイルに戻れます。
ファイルが 10 万件より多いフォルダでは、10 万件だけから探します。そのことは一覧の下に表示します。
Ctrl+Enter で決めると、右のグループに開きます。Ctrl+Enter が届かない端末では Ctrl+\ を使ってください。

| 打つもの | 働き |
|---|---|
| `Program.cs:10:5` | ファイルを開いて、10 行目の 5 文字目へ移動する |
| `:10` | 今のファイルの 10 行目へ移動する (Ctrl+G と同じ) |
| `@` | 今のファイルのクラスや関数を探す (Ctrl+Shift+O と同じ) |
| `>` | コマンドを探す (Ctrl+Shift+P と同じ)。最近使ったものから並ぶ |

クラスや関数の一覧は[言語サーバー](#言語サーバー)が作ります。一覧で選んでいる間は、本文がその場所を見せます。Esc で閉じると、元の場所に戻ります。

一覧に出すファイルは [`quickOpen`](#設定) で変えられます。最近開いたファイルとフォルダ、使ったコマンドは、終了するときに settings.json と同じフォルダの state.json に残します。端末のウィンドウを閉じて終わったときも残ります。

Ctrl+O では、最近開いたフォルダと、今のフォルダの中のフォルダが一覧に出ます。Enter で選んだフォルダを開きます。
Tab を押すと、選んだフォルダのパスが欄に入り、その中のフォルダが並びます。`..` は1つ上のフォルダです。
欄には、フォルダの名前の一部のほかに、`~/work` のようなパスも打てます。ファイルのパスを打つと、そのファイルを開きます。

「前の場所へ戻る」は、ほかのファイルへ移ったとき、定義などへ移動したとき、10 行以上離れた所へ移ったときの元の場所へ戻ります。

右クリックか Shift+F10 で、その場所で使えるメニューが開きます。

### タブとグループ

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+W、Ctrl+F4 | Cmd+W | タブを閉じる |
| Ctrl+Shift+T、Ctrl+K Shift+T | Shift+Cmd+T | 閉じたタブを開く |
|  | Alt+Cmd+T | ほかのタブを閉じる |
| Ctrl+K U | | 保存済みのタブを閉じる |
| Ctrl+K W | | グループのタブをすべて閉じる |
| Ctrl+K Ctrl+W、Ctrl+K Ctrl+Shift+W | | すべてのタブを閉じる |
| Ctrl+K Enter | | タブを開いたままにする |
| Ctrl+PageDown、Alt+.、Ctrl+K Ctrl+PageDown | Shift+Cmd+] | 次のタブ |
| Ctrl+PageUp、Alt+,、Ctrl+K Ctrl+PageUp | Shift+Cmd+[ | 前のタブ |
| Ctrl+Tab、Ctrl+K L | | 前に使ったタブへ移動 |
| Ctrl+Shift+Tab、Ctrl+K Shift+L | | いちばん前に使ったタブへ移動 |
| Alt+1、Ctrl+1 (macOS) | | 1 番目のタブへ移動 |
| Alt+2、Ctrl+2 (macOS) | | 2 番目のタブへ移動 |
| Alt+3、Ctrl+3 (macOS) | | 3 番目のタブへ移動 |
| Alt+4、Ctrl+4 (macOS) | | 4 番目のタブへ移動 |
| Alt+5、Ctrl+5 (macOS) | | 5 番目のタブへ移動 |
| Alt+6、Ctrl+6 (macOS) | | 6 番目のタブへ移動 |
| Alt+7、Ctrl+7 (macOS) | | 7 番目のタブへ移動 |
| Alt+8、Ctrl+8 (macOS) | | 8 番目のタブへ移動 |
| Alt+9、Ctrl+9 (macOS) | | 9 番目のタブへ移動 |
| Alt+0、Ctrl+9 (macOS 以外)、Ctrl+0 (macOS) | Cmd+9 | 最後のタブへ移動 |
| Ctrl+Shift+PageUp | | タブを左へ移動 |
| Ctrl+Shift+PageDown | | タブを右へ移動 |
| Ctrl+Alt+Right | Ctrl+Cmd+Right | タブを次のグループへ移す |
| Ctrl+Alt+Left | Ctrl+Cmd+Left | タブを前のグループへ移す |
| Shift+Alt+1 | Ctrl+Cmd+1 | タブを最初のグループへ移す |
| Shift+Alt+9 | Ctrl+Cmd+9 | タブを最後のグループへ移す |
| Ctrl+\ | Cmd+\ | 右に分割 |
| Ctrl+K Ctrl+\ | | 下に分割 |
| Ctrl+K = | | 分割の幅をそろえる |
| Ctrl+K Ctrl+M、Ctrl+K X | | グループの最大化の切り替え |
| Ctrl+K Ctrl+Left、Ctrl+K Left | | 左のペインへ移動 |
| Ctrl+K Ctrl+Right、Ctrl+K Right | | 右のペインへ移動 |
| Ctrl+K Ctrl+Up、Ctrl+K Up | | 上のペインへ移動 |
| Ctrl+K Ctrl+Down、Ctrl+K Down | | 下のペインへ移動 |
| Ctrl+1 (macOS 以外) | Cmd+1 | 1 番目のグループへ移動 |
| Ctrl+2 (macOS 以外) | Cmd+2 | 2 番目のグループへ移動 |
| Ctrl+3 (macOS 以外) | Cmd+3 | 3 番目のグループへ移動 |
| Ctrl+4 (macOS 以外) | Cmd+4 | 4 番目のグループへ移動 |
| Ctrl+5 (macOS 以外) | Cmd+5 | 5 番目のグループへ移動 |
| Ctrl+6 (macOS 以外) | Cmd+6 | 6 番目のグループへ移動 |
| Ctrl+7 (macOS 以外) | Cmd+7 | 7 番目のグループへ移動 |
| Ctrl+8 (macOS 以外) | Cmd+8 | 8 番目のグループへ移動 |

Ctrl+Tab は押すとすぐ前のタブへ移り、続けて押すとさらに前へたどります。1 秒あけるか文字を打つと、そこで決まります。Ctrl を離したことは端末からわからないためです。
最後のグループの次の番号を押すと、右に新しいグループができます。最後のグループでタブを次へ移したときも同じです。
分割を閉じても、中のタブは隣のグループに残ります。

一覧で選んだだけのファイルは仮のタブで開き、次に選んだファイルと入れ替わります (`editor.previewTabs`)。
編集するか、ダブルクリックするか、「タブを開いたままにする」を実行すると残ります。

### 編集

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+Z | Cmd+Z | 元に戻す |
| Ctrl+Y、Ctrl+Shift+Z | Shift+Cmd+Z | やり直し |
| Ctrl+X、Shift+Delete | Cmd+X | 切り取り |
| Ctrl+C、Ctrl+Insert | Cmd+C | コピー |
| Ctrl+V、Shift+Insert | Cmd+V | 貼り付け |
| Ctrl+A | Cmd+A | すべて選択 |
| Ctrl+/、Ctrl+Shift+/ | Cmd+/ | 行コメントの切り替え |
| Shift+Alt+A、Ctrl+Shift+A | | ブロックコメントの切り替え |
| Ctrl+K Ctrl+C | | 行コメントの追加 |
| Ctrl+K Ctrl+U | | 行コメントの削除 |
| Alt+Up | | 行を上へ移動 |
| Alt+Down | | 行を下へ移動 |
| Shift+Alt+Up | | 行を上へコピー |
| Shift+Alt+Down | | 行を下へコピー |
| Ctrl+Enter | Cmd+Enter | 下に行を挿入 |
| Ctrl+Shift+Enter | Shift+Cmd+Enter | 上に行を挿入 |
| Ctrl+L | Cmd+L | 行を選択 |
| Ctrl+] | Cmd+] | 行の字下げを増やす |
| Ctrl+[ | Cmd+[ | 行の字下げを減らす |
| Ctrl+K Ctrl+X | | 行末の空白を削除 |
| Ctrl+E (macOS) | | 行末へ移動 |
| Ctrl+U (macOS) | Cmd+Backspace | 行頭まで削除 |
| Alt+Delete | | 単語の終わりまで削除 |
| Alt+Backspace | | 単語の始まりまで削除 |
| Ctrl+Shift+K、Ctrl+K K | Shift+Cmd+K | 行を削除 |
| Ctrl+K J | | 行を結合 |
| Ctrl+K O | | 行を並べ替え |
| Ctrl+G | | 行へ移動 |
| Shift+Alt+Right (macOS 以外)、Ctrl+Shift+Right (macOS) | | 選択範囲を広げる |
| Shift+Alt+Left (macOS 以外)、Ctrl+Shift+Left (macOS) | | 選択範囲を狭める |
| Ctrl+K Ctrl+B | | 選択の起点を設定 |
| Ctrl+K Ctrl+K | | 起点からカーソルまで選択 |
| Ctrl+Shift+\、Ctrl+K M | Shift+Cmd+\ | 対応する括弧へ移動 |
| Ctrl+K Ctrl+Q | | 最後に編集した場所へ移動 |
| Ctrl+Up | | カーソルを動かさずに1行上へスクロール |
| Ctrl+Down | | カーソルを動かさずに1行下へスクロール |
| Alt+PageUp | | カーソルを動かさずに1画面上へスクロール |
| Alt+PageDown | | カーソルを動かさずに1画面下へスクロール |
| Ctrl+K Ctrl+L、Ctrl+K [ | | 折りたたみの切り替え |
| Ctrl+Shift+[ | Alt+Cmd+[ | 折りたたむ |
| Ctrl+Shift+] | Alt+Cmd+] | 展開 |
| Ctrl+K Ctrl+Shift+L | | 内側も含めて折りたたみを切り替え |
| Ctrl+K Ctrl+[ | | 内側も含めて折りたたむ |
| Ctrl+K Ctrl+] | | 内側も含めて展開 |
| Ctrl+K Ctrl+0、Ctrl+K 0 | | すべて折りたたむ |
| Ctrl+K Ctrl+J、Ctrl+K 9 | | すべて展開 |
| Ctrl+K Ctrl+1、Ctrl+K 1 | | 1 段目を折りたたむ |
| Ctrl+K Ctrl+2、Ctrl+K 2 | | 2 段目を折りたたむ |
| Ctrl+K Ctrl+3、Ctrl+K 3 | | 3 段目を折りたたむ |
| Ctrl+K Ctrl+4、Ctrl+K 4 | | 4 段目を折りたたむ |
| Ctrl+K Ctrl+5、Ctrl+K 5 | | 5 段目を折りたたむ |
| Ctrl+K Ctrl+6、Ctrl+K 6 | | 6 段目を折りたたむ |
| Ctrl+K Ctrl+7、Ctrl+K 7 | | 7 段目を折りたたむ |
| Alt+Z | | 右端での折り返しの切り替え |

「折りたたむ」をもう一度押すと、1つ外側も折りたたみます。「1 段目を折りたたむ」などは、カーソルのある場所を開いたままにします。
選択範囲がないときの切り取りとコピーは、行全体が対象です。
選択範囲は、カーソルのある単語、括弧の中、括弧を含む範囲、行、全体の順に広がります。狭めると、広げる前に順に戻ります。
選択の起点は Esc で取り消せます。
右端での折り返しは、Alt+Z か「表示」メニューで切り替えます。settings.json の `editor.wordWrap` に保存するので、次に起動したときも変わりません。拡張子に関係なく、すべてのファイルに効きます。
折り返した行の続きは、その行のインデントに揃えて表示します。インデントの右に全角1文字も入らないときは、左端から表示します。
折り返していない行がペインの幅に入らないときは、下に横スクロールバーを表示します。バーをクリックするか、ドラッグしてスクロールします。差分と競合の画面では、1つのペインで必要なときも、並んでいるすべてのペインに表示します。
Alt を押しながらホイールを回しても、横にスクロールします。Shift でも同じですが、Windows Terminal や VS Code のターミナルのように、Shift を押している間のホイールをアプリに渡さない端末では動きません。
Alt+Backspace (Mac では Option+Delete) は、macOS・Linux では kitty keyboard protocol 対応端末で動き、Windows でもそのまま動きます。単語削除には Ctrl+Backspace も使えます。ほかの端末では Ctrl+Shift+Left (macOS では Shift+Alt+Left) で単語を選択してから削除します。
CSS、HTML、XML、Markdown のように行コメントがない種類のファイルでは、行コメントの各キーは、対象の行全体を1つのブロックコメントで囲みます。

### 複数のカーソル

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+D | Cmd+D | 次の一致を選択に追加 |
| Ctrl+K Ctrl+D | | 選択を次の一致へ移動 |
| Ctrl+Shift+L、Ctrl+F2、Ctrl+K A | Shift+Cmd+L | 一致をすべて選択 |
| Ctrl+Alt+Up、Ctrl+Shift+Up | | カーソルを上に追加 |
| Ctrl+Alt+Down、Ctrl+Shift+Down | | カーソルを下に追加 |
| Shift+Alt+I | | 選択した行の終わりにカーソルを追加 |
| Ctrl+U (macOS 以外)、Ctrl+K Shift+U | Cmd+U | カーソルの操作を元に戻す |
| Esc | | カーソルを1つに戻す |
| Ctrl+Shift+Alt+Up | | 矩形選択を上へ広げる |
| Ctrl+Shift+Alt+Down | | 矩形選択を下へ広げる |
| Ctrl+Shift+Alt+Left | | 矩形選択を左へ広げる |
| Ctrl+Shift+Alt+Right | | 矩形選択を右へ広げる |
| Ctrl+Shift+Alt+PageUp | | 矩形選択を1画面上へ広げる |
| Ctrl+Shift+Alt+PageDown | | 矩形選択を1画面下へ広げる |

Alt を押しながらクリックすると、その場所にカーソルを追加します。カーソルのある場所をクリックすると、そのカーソルを外します。
Shift と Alt を押しながらドラッグするか、中ボタンでドラッグすると、矩形に選択します。端末がこれらの操作を自分で使うときは、キーで選択してください。

文字の入力、削除、カーソルの移動、行の操作、コメントは、すべてのカーソルに効きます。元に戻すと、1回で全部戻ります。
複数の選択範囲をコピーして同じ数のカーソルに貼り付けると、1つずつ入ります。ほかのテキストも、行の数とカーソルの数が同じなら1行ずつ入ります。
カーソルは 10,000 個までです。一致がそれより多いときは、先頭の 10,000 件だけを選び、ステータスバーで知らせます。すべて変えるには置換を使ってください。

何も選択していないときの Ctrl+D は、カーソルのある単語を選択します。そのあとは、大文字と小文字を区別して、同じ単語だけを探します。
範囲を選択してから Ctrl+D を押したときは、単語の一部にも一致します。大文字と小文字を区別するかどうかは、検索欄の設定に従います。

### 検索と置換

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+F | Cmd+F | 検索 |
| Ctrl+H、Ctrl+R | Alt+Cmd+F | 置換 |
| F3、Ctrl+K G | Cmd+G | 次を検索 |
| Shift+F3、Ctrl+K Shift+G | Shift+Cmd+G | 前を検索 |
| Ctrl+F3、Ctrl+K Ctrl+G | Cmd+F3 | 選択した語で次を検索 |
| Ctrl+Shift+F3、Ctrl+K Ctrl+Shift+G | Shift+Cmd+F3 | 選択した語で前を検索 |

Ctrl+F と Ctrl+H は、選択した文字を検索欄に入れます。選択していないときは、カーソルのある単語を入れます。単語の上にいなければ、前に入力した文字が残ります。

検索欄と置換欄にいるときは、次のキーも使えます。

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Enter、Shift+Enter | | 次、前へ移動。置換欄の Enter は1件を置換する |
| Alt+C | Alt+Cmd+C | 大文字と小文字を区別する |
| Alt+W | Alt+Cmd+W | 単語単位で検索する |
| Alt+R | Alt+Cmd+R | 正規表現を使う |
| Ctrl+Shift+1 | Shift+Cmd+1 | 1件を置換 |
| Ctrl+Alt+Enter、Alt+A | Cmd+Enter、Alt+Cmd+Enter | すべて置換 |
| Alt+Enter、Ctrl+K A | | 一致をすべて選択してエディタへ移動 |

### Markdown プレビュー

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+Shift+V、Ctrl+K Shift+V | Shift+Cmd+V | Markdown プレビュー |
| Ctrl+K V | | Markdown プレビューを右に分割して開く |
| Ctrl+K Shift+B | | Markdown プレビューをブラウザで開く |

`.md` と `.markdown` のファイル、まだ名前のないファイルを、整形した見た目で表示します。
カーソルのある場所から表示し、もう一度押すと元のテキストに戻ります。
右に分割して開くと、書きながら確かめられます。

保存していない内容も表示し、編集すると少し遅れて追いつきます。
プレビューの中でも、選択、コピー、検索、保存ができます。書き換えはできません。
コードは、書いてある言語の色で表示します。
文章はペインの幅、広いときは80桁で折り返します。表とコードは折り返さないので、横にスクロールしてください。
折り返した行をコピーすると、折り返しの位置に改行が入ります。検索も画面の行ごとに行います。

Ctrl+K Shift+B で、外部のコマンドを使ってブラウザで開きます。既定のコマンドは [tmv](https://github.com/Keito654/tmv) です。tue には入っていないので、別にインストールしてください。コマンドは[設定](#ブラウザで開くコマンドの設定)で変えられます。

最初は、保存していない編集も表示します。そのあとは、ファイルを保存すると自動で表示が変わります。
自動で変わるのは tmv 1.2.0 以降です。1.1.0 では、保存してから tmv の再読み込みボタンを押してください。

次の場合は、保存しても開いているページは変わりません。保存してから、もう一度 Ctrl+K Shift+B を押してください。

- まだ名前のないファイルをブラウザで開いたあとで、名前を付けて保存したとき
- ブラウザで開いたファイルを、別の名前で保存したとき

### Markdown の編集

この機能は既定で無効です (`markdown.editing` は `false`)。使うには、`markdown.editing` を `true` にしてください。「オプション」メニューの「Markdown」、設定画面 (Ctrl+K ,)、コマンドパレット (`Markdown の編集支援の切り替え`)、または `settings.json` から切り替えられます。

`markdown.editing` が有効なとき、`.md` と `.markdown` のファイルのエディタ内で次のキーが使えます。設定が無効なときや、それ以外のファイル、サイドバーなどにフォーカスがあるときは、元のキーの働きになります。

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+B | Cmd+B | Markdown: 太字の切り替え |
| Ctrl+I、Alt+I | Cmd+I | Markdown: 斜体の切り替え |
| Alt+S | | Markdown: 取り消し線の切り替え |
| Ctrl+Shift+]、Ctrl+K Shift+] | Alt+Cmd+] | Markdown: 見出しレベルを上げる |
| Ctrl+Shift+[、Ctrl+K Shift+[ | Alt+Cmd+[ | Markdown: 見出しレベルを下げる |
| Alt+C | | Markdown: タスクリストの切り替え |

インラインコードの切り替え、リスト形式の切り替え、番号付きリストの番号の振り直し、カーソル位置のテーブルを整形する操作は、コマンドパレットと「編集」メニューの「Markdown」にあります。まだ名前のないファイルでも、メニューとコマンドパレットから実行できます。

リストの行では、次のキーがリストに合わせて動きます。コードブロックとフロントマターの中では働きません。

- `Enter`: 次の項目を続けます。空の項目で押すと1段戻すかリストを終わります。番号付きリストは後ろの番号を振り直します。
- `Shift+Enter`: 新しい項目を作らず、本文の位置まで字下げして改行します (kitty keyboard protocol 対応端末)。
- `Tab` / `Shift+Tab`: リストの段を深くする、浅くします。番号付きリストは番号を振り直します。
- `Backspace`: 本文の先頭で押すと、チェックボックスやリストの記号をまとめて消します。

文字を選んだ状態で `http://` か `https://` で始まる URL を貼り付けると、`[選んだ文字](URL)` のリンクにします。

テーブルの整形は `Shift+Alt+F` (ドキュメント全体) と `Ctrl+K Ctrl+F` (選択範囲) でも使えます。言語サーバーが整形に対応しているときは言語サーバーを使い、対応していないときは組み込みの整形でテーブルの列をそろえます。右クリックのメニューにも整形が出ます。

### 言語サーバー

言語サーバーを入れておくと、対応するファイルを開いたときに自動で起動します。

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+Space、Ctrl+I、Ctrl+K Space、Alt+Escape (macOS) | Cmd+I | 補完候補を表示 |
| Ctrl+K Ctrl+I、Ctrl+K I | | 型と説明を表示 |
| Ctrl+Shift+Space、Ctrl+K Shift+I | Shift+Cmd+Space | 引数の説明を表示 |
| Ctrl+.、Ctrl+K . | Cmd+. | クイックフィックス |
| F12 | | 定義へ移動 |
| Ctrl+K F12、Ctrl+K Ctrl+F12 | | 定義を横に開く |
| Ctrl+F12 | | 実装へ移動 |
| Ctrl+K Shift+D | | 型の定義へ移動 |
| Shift+F12、Shift+Alt+F12 | | 参照を検索 |
| F2、Ctrl+K N | | 名前を変更 |
| Shift+Alt+F、Ctrl+Shift+I | | ドキュメントの整形 |
| Ctrl+K Ctrl+F | | 選択範囲の整形 |
| Ctrl+Shift+M、Ctrl+K Shift+M | Shift+Cmd+M | 問題のパネル |
| F8、Alt+F8 | | 次の問題へ移動 |
| Shift+F8、Shift+Alt+F8 | | 前の問題へ移動 |

Ctrl+Space を日本語入力の切り替えに使っているときは、Ctrl+K Space で補完候補を出してください。

サーバーの再起動は「編集」メニューの「コード」にあります。

補完候補は、単語を打ち始めるか `.` などを打つと自動で開きます。
Up、Down、PageUp、PageDown で選び、Enter か Tab で決定します。Esc で閉じると、その単語の間は開きません。

引数の説明は、`(` や `,` を打つと自動で出ます。今の引数に色が付き、`)` を打つか、カーソルを動かすか、Esc を押すと消えます。
自動で出さないようにするには、`autocomplete.signatureHelp` を `false` にしてください。Ctrl+Shift+Space では出せます。

クイックフィックスは、カーソルのある場所や選択範囲で言語サーバーができる修正や書き換えを一覧に出し、選んだものを実行します。
言語サーバーがファイルを書き換えられるのは、選んだものを実行している間だけです。

選択範囲がないときの「選択範囲の整形」は、カーソルのある行が対象です。

名前の変更とクイックフィックスは、開いているファイルでは保存前の編集になり、元に戻せます。
開いていないファイルはディスク上で書き換えるので、その前に確認します。
開いていないファイルが UTF-8 でないときは、言語サーバーが正しく読めないため変更を中止します。そのファイルを開いてからやり直してください。

エラーと警告は、本文の下線、行番号の色、スクロールバーの印で示します。左下の件数か Ctrl+Shift+M を押すと、下のパネルに一覧が開きます。パネルにフォーカスがあるときにもう一度押すと閉じます。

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
| TypeScript、JavaScript | `npm install --global typescript` |
| HTML、CSS、JSON | `npm install --global vscode-langservers-extracted` |
| Bash | `npm install --global bash-language-server` |
| Go | `go install golang.org/x/tools/gopls@latest` |
| Rust | `rustup component add rust-analyzer` |
| C、C++ | OS のパッケージの `clangd` |

TypeScript と JavaScript には、TypeScript 7 以降の `tsc` を使います。`PATH` の `tsc` が 6 以前なら、`typescript-language-server` を使います。
TypeScript 6 以前を使い続けるときは、`npm install --global typescript-language-server typescript@6` で入れてください。

ほかに Dart、Dockerfile、Elixir、Haskell、Java、Kotlin、Lua、Markdown、PHP、Ruby、Svelte、Terraform、Vue、YAML、Zig のサーバーを知っています。
それ以外のサーバーは[設定](#言語サーバーの設定)で追加できます。

C# のサーバーは、プロジェクトを読み終えるまで数十秒かかることがあります。その間は、定義や候補が見つかりません。
HTML、CSS、JSON のサーバーは、問題の表示と整形などに使えます。補完候補は出しません。

> [!WARNING]
> 言語サーバーには、開いたフォルダにあるコードを実行するものがあります。たとえば C# のサーバーは、プロジェクトを読み込むときに MSBuild の処理を実行します。
> 信頼できないフォルダを開く前に、`lsp.enabled` を `false` にしてください。

### 画面の移動

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+B | Cmd+B | サイドバーの切り替え |
| Ctrl+0 (macOS 以外) | Cmd+0 | サイドバーへ移動 |
| Ctrl+Shift+E、Ctrl+K E | Shift+Cmd+E | エクスプローラー |
| Ctrl+Shift+F、Ctrl+K F | Shift+Cmd+F | 複数ファイルを検索 |
| Ctrl+Shift+H、Ctrl+K R | Shift+Cmd+H | 複数ファイルを置換 |
| Ctrl+Shift+G、Ctrl+K C | | 変更 |
| Ctrl+J、Ctrl+K B | Cmd+J | 下のパネルの切り替え |
| Ctrl+K Z | | Zen モードの切り替え |
| Shift+Alt+M | | メニューバーの切り替え |
| F10 | | メニューバーへ移動 |
| F6 | | 次の領域へ移動 |
| Shift+F6 | | 前の領域へ移動 |

Zen モードでは、サイドバー、下のパネル、メニューバー、タブ、ステータスバーを隠して、本文だけにします。もう一度 Ctrl+K Z を押すか、Esc を 2 回押すと戻ります。
隠している間も、メッセージは画面の下に出ます。settings.json は書き換えません。

エクスプローラー、変更、ターミナルのキーは、そこにいるときにもう一度押すとエディタへ戻ります。ターミナルは閉じます。

### エクスプローラー

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Enter | | ファイルを開く、フォルダを開閉する |
| Space | | Enter と同じ。ファイルを開いても、フォーカスは一覧に残る |
| Ctrl+Enter | | 横に開く |
| Left、Right | | フォルダを閉じる、開く |
| Ctrl+X | Cmd+X | 切り取り |
| Ctrl+C | Cmd+C | コピー |
| Ctrl+V | Cmd+V | 貼り付け |
| F2、Ctrl+K N | | 名前の変更 |
| Delete | Cmd+Backspace | 削除 |
| Shift+Delete | Alt+Cmd+Backspace | 完全に削除 |
| Shift+Alt+C、Ctrl+Alt+C (macOS 以外)、Ctrl+K Ctrl+Alt+C | Alt+Cmd+C | パスをコピー |
| Ctrl+K Ctrl+Shift+C、Ctrl+Shift+Alt+C (macOS 以外)、Ctrl+K Ctrl+Shift+Alt+C | Shift+Alt+Cmd+C | 相対パスをコピー |
| Shift+Alt+R、Ctrl+Alt+R (macOS 以外) | Alt+Cmd+R | ファイルマネージャーで開く |
| / | | 名前で絞り込む |
| M、Shift+Enter | | 選択した項目のメニュー |
| R | | 最新の状態に更新 |

メニューには、上の操作のほかに、作成、複製、すべてのフォルダを閉じる操作があります。右クリックでも開きます。端末から F2 や Ctrl+Enter が届かないときも、メニューから選べます。

切り取り、コピー、貼り付けは、選んだファイルやフォルダに働きます。貼り付け先は選んだフォルダで、ファイルを選んでいるときはそのファイルのあるフォルダです。
切り取って貼り付けると移動します。貼り付けるまでは薄く表示し、Esc で取りやめます。
貼り付け先に同じ名前のファイルがあっても、上書きしません。コピーには `a copy.txt` のような空いている名前を付け、移動は中止します。
コピーと切り取りは tue の中だけで使えます。ほかのアプリとの間では貼り付けられません。

「完全に削除」は、設定 `explorer.useTrash` に関係なくゴミ箱を使いません。

フォルダが1つだけ入ったフォルダは、開くと `a/b/c` のように1行になります (`explorer.compactFolders`)。右クリックしたときのメニューは、マウスの位置にあるフォルダが対象です。

エディタで開いているファイルの行には、エクスプローラーにいないときも色が付きます。

日本語入力がオンのままでも、`/` のキーで絞り込みを始められます。

### 複数ファイルの検索

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Alt+C | Alt+Cmd+C | 大文字と小文字を区別する |
| Alt+W | Alt+Cmd+W | 単語単位で検索する |
| Alt+R | Alt+Cmd+R | 正規表現を使う |
| Ctrl+Shift+J | Shift+Cmd+J | 検索するファイルの条件 |
| Ctrl+Alt+Enter、Alt+A | Alt+Cmd+Enter | すべて置換 |
| F4 | | 次の検索結果へ移動 |
| Shift+F4 | | 前の検索結果へ移動 |
| Enter | | 選んだ結果を開く。置換欄では選んだ1件を置換する |
| Tab | | 次の欄へ移動 |

F4 と Shift+F4 は、エディタにいるときも使えます。

「単語単位で検索する」では、`cat` を探しても `concat` や `cat_1` には一致しません。日本語の文は、空白や句読点までを1つの単語と数えます。

検索するファイルの条件は、欄の下の線の右端にある `‹` でも開けます。「含めるファイル」と「除外するファイル」には `*.cs, src/**` のように、コンマで区切って書きます。
欄を閉じても条件は残り、`‹` に色が付きます。
正規表現で置換するときは、`$1` や `${名前}` で一致した部分の一部を使えます。
対応するグループがない `$HOME` などは、書いたとおりの文字になります。`$1` という文字を入れるには `$$1` と書きます。

### Git

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+K D | | 保存した内容と比較 |
| Alt+F5 | | 次の変更へ移動 |
| Shift+Alt+F5 | | 前の変更へ移動 |

「保存した内容と比較」は、保存していない編集を差分で見せます。右側はそのまま編集できます。
コミットした内容との差分は、「変更」パネルか、コマンドパレットの「このファイルの差分を開く」で開きます。

「変更」パネルには、変更したファイル、コミットメッセージの欄、コミットの履歴が上から並びます。矢印キーは一覧の端まで来ると隣の欄へ移り、Tab でも移れます。
コミットメッセージの欄で Enter を押すとコミットします。
一覧では、次のキーも使えます。

| キー | 操作 |
|---|---|
| Enter | 差分、競合の解決画面、コミットの内容を開く |
| Right、Left | フォルダやコミットのファイルを開く、閉じる |
| Space、S | ステージ、ステージ解除。フォルダの行では、中のファイルすべて |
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

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Alt+F5、F7 | | 差分の次の変更・競合へ |
| Shift+Alt+F5、Shift+F7 | | 差分の前の変更・競合へ |

### 競合の解決

上に両方のブランチの内容、下に結果が並びます。

| キー | 操作 |
|---|---|
| Alt+F5、Shift+Alt+F5、F7、Shift+F7 | 次、前の競合へ移動 |
| F6 | Incoming、Current、結果の順に移動 |
| Space、Enter | Incoming か Current にいるとき、その側の採用を切り替える |

両方を採用することも、結果を直接書き換えることもできます。
順序の入れ替えや、すべてを一度に採用する操作は ⋮ メニューにあります。
「完了」を押すと、ファイルを保存してステージします。
途中で保存すると、残りの競合は競合の印としてファイルに残ります。

### プルリクエスト

「ファイル」メニューの「プルリクエストを開く…」で番号か URL を入力するか、`tue <プルリクエストの URL>` で起動します。
サイドバーの PR パネルに説明と変更されたファイルが並び、ファイルを選ぶと差分が開きます。
対応しているのは github.com だけです。[GitHub CLI](https://cli.github.com) でログインしておく必要があります。

### ターミナル

| キー | Cmd を使うキー | 操作 |
|---|---|---|
| Ctrl+`、Ctrl+T | | ターミナルの切り替え |
| Alt+T | | ターミナルの最大化 |
| Ctrl+Shift+`、Ctrl+K T | | 新しいターミナル |
| Ctrl+PageDown、Alt+PageDown | Shift+Cmd+] | 次のターミナル |
| Ctrl+PageUp、Alt+PageUp | Shift+Cmd+[ | 前のターミナル |
| Ctrl+Shift+C | Cmd+C | 選択した範囲をコピー |
| Ctrl+Shift+V | Cmd+V | 貼り付け |
| Shift+PageUp、Shift+PageDown | | 過去の出力へスクロール |
| Ctrl+C | | 選択中はコピー、それ以外はプログラムへ送る |

ターミナルの中では、ほかのキーはシェルに届きます。次のキーはエディタの操作になります。

- 上の表のキー (Ctrl+Shift+` の代わりの Ctrl+K T を除く)
- Ctrl+B、Ctrl+J、Ctrl+Q、F6、Shift+F6
- Ctrl+Shift+E や Ctrl+0 のように、シェルがほかのキーと区別できないキー

シェルやプログラムに送りたいキーは、[keybindings.json](#キーの変更) で外してください。たとえば `"panel.toggle": ""` と書くと、Ctrl+J がプログラムに届きます。

「表示」メニューの「ターミナルをタブで開く」と「ターミナルを右に分割して開く」で、コードの横のタブでも使えます。
エディタのタブで開いたターミナルでは、Ctrl+PageDown と Ctrl+PageUp でタブを移動します。

Linux でターミナルを使うには、カーネル 5.3 以降が必要です。

### VS Code にあって tue にないキー

次のキーは、VS Code と同じ働きをしません。

| VS Code のキー | VS Code での働き | tue では |
|---|---|---|
| Ctrl+T | ワークスペース全体のシンボルを探す | Ctrl+Shift+O で今のファイルから探す |
| Alt+F12、Ctrl+Shift+F12 | 定義や実装を本文の中の小さな窓で見る | Ctrl+K F12 で定義を横に開く |
| Shift+Alt+H | 呼び出しや型の階層を見る | Shift+F12 で参照を探す |
| Ctrl+Shift+R、Shift+Alt+O、Shift+Alt+. | リファクタリング、import の整理、自動の修正 | Ctrl+. の一覧から選ぶ。言語サーバーが一覧に入れないものは使えない |
| Ctrl+Shift+F2 | 対になるタグを一緒に変える | F2 で名前を変える |
| F7、Shift+F7 | 強調された同じ語へ移る | Ctrl+F3 で選んだ語を探す |
| Ctrl+Shift+.、Ctrl+Shift+, | 数や true などを次の値に替える | 代わりはない |
| Ctrl+Alt+Backspace | 囲んでいる括弧を消す | 代わりはない |
| Insert | 上書き入力に切り替える | 代わりはない |
| Ctrl+M | Tab で次の欄へ移るようにする | F6 で次の領域へ移る |
| Alt+L、Alt+P | 選択範囲だけの検索、大文字と小文字を保った置換 | 代わりはない |
| Ctrl+K Ctrl+/、Ctrl+K Ctrl+8、Ctrl+K Ctrl+9 | コメントや #region だけを折りたたむ | 字下げの段ごとに折りたたむ |
| Ctrl+K Ctrl+,、Ctrl+K Ctrl+.、Ctrl+K Ctrl+-、Ctrl+K Ctrl+= | 選択範囲を折りたたむ、選んだ所以外を折りたたむ | 字下げの段ごとに折りたたむ |
| Ctrl+K Ctrl+R、Ctrl+K Ctrl+Alt+S、Ctrl+K Ctrl+N | 選択範囲の変更だけを戻す、ステージする | ファイルごとに「変更」パネルで行う |
| Alt+F3、Shift+Alt+F3 | 変更を本文の中の小さな窓で見る | Alt+F5 で次の変更へ移る |
| Ctrl+K C | クリップボードと比較する | Ctrl+K D で保存した内容と比較する |
| Ctrl+K M | 言語を変える | ファイルの名前で決まる |
| Ctrl+R | 最近使ったフォルダを開く | Ctrl+O の一覧から選ぶ |
| Ctrl+K F、Ctrl+Shift+N、Ctrl+K O | フォルダを閉じる、新しいウィンドウを開く | 端末の別のタブで tue を開く |
| Ctrl+K E | 開いているエディタの一覧 | Ctrl+P に最近開いた順に並ぶ |
| Ctrl+K Shift+Enter | タブを左端にピン留めする | 代わりはない |
| Ctrl+K Ctrl+Shift+\、Shift+Alt+0 | 1つのタブの中を分割する、分割の縦と横を入れ替える | Ctrl+\ と Ctrl+K Ctrl+\ で分割する |
| Ctrl+K Left | グループを並べ替える | Ctrl+Alt+Right などでタブを移す |
| Shift+Alt+F | エクスプローラーで選んだフォルダの中を検索する | 検索する条件にフォルダを書く |
| Delete、Ctrl+C、Ctrl+Enter | 検索結果から外す、コピーする、横に開く | Enter で開く |
| Ctrl+Shift+L、Alt+Enter | 検索結果をまとめて編集する | パネルの置換を使う |
| Ctrl+Shift+5 | ターミナルを分割する | 「ターミナルを右に分割して開く」でタブに分ける |
| Ctrl+F | ターミナルの出力を検索する | 代わりはない。シェルに送る |
| Ctrl+Shift+B、Ctrl+Shift+U、Ctrl+Alt+B | ビルドのタスク、出力のパネル、右のサイドバー | ターミナルでビルドする |
| Ctrl+=、Ctrl+-、F11 | 文字の大きさ、全画面 | 端末の機能を使う |

## 設定

Ctrl+K , で設定の画面が開きます。上の見出しで分類を選び、項目を変えてから「適用」を押すと settings.json に保存します。変えた項目だけを書き、ほかの行とコメントは残します。

| キー | 操作 |
|---|---|
| Tab、Shift+Tab、Up、Down | 項目を移る |
| Left、Right | 分類を移る (分類の見出しにいるとき) |
| Space、Enter | 切り替える。一覧から選ぶ |
| Ctrl+S | 適用 |

適用する前に「キャンセル」を押すかタブを閉じると、変更は捨てられます。
表の形をした項目は画面では変えられません。「settings.json で編集」か、コマンドパレットの「settings.json を開く」で開いて書いてください。保存するとすぐに反映されます。

| OS | 場所 |
|---|---|
| macOS、Linux | `~/.config/tue/settings.json` (`XDG_CONFIG_HOME` があればその中) |
| Windows | `%APPDATA%\tue\settings.json` (`XDG_CONFIG_HOME` は使わず常にこの場所) |

別のファイルを使うときは `tue --config <ファイル>` で指定します。
リポジトリに置いたファイルを指定すれば、チームで同じ設定を共有できます。

`tue --reuse` (`-r`) を付けて起動すると、同じフォルダかその上のフォルダを開いている tue があれば、そこに開いてすぐに終了します。`editor.reuseWindow` を `true` にすると、ファイルやフォルダを渡した起動でも同じ動きになります。設定が `true` のときに新しい画面で開くには、`--new-window` (`-n`) を付けます。

書かなかった項目には既定値が使われます。中身が空のファイルは、何も書いていないのと同じです。コメントと末尾のコンマも書けます。
選択肢にない値や種類の違う値を書いた項目は、既定値で動きます。項目の名前と値はステータスバーに表示します。ほかの項目には影響しません。
JSON として読めないときは、ステータスバーに理由を表示します。設定は起動時なら既定値、起動後ならそれまでのままです。
`editor.syntaxHighlighting` は `editor.syntaxHighlight` に名前が変わりました。古い名前は読みません。

| 項目 | 既定値 | 内容 |
|---|---|---|
| `theme` | `"default-dark"` | 色のテーマの名前。組み込みのテーマか、[自分で足したテーマ](#テーマ) |
| `appearance.icons` | `"none"` | `"nerd-font"` は [Nerd Font](https://www.nerdfonts.com) の記号を使い、ファイルの種類のアイコンも出す。端末のフォントが Nerd Font でないと四角になる |
| `appearance.overrides` | `{}` | 記号の名前と、代わりに出す文字の組。[記号の名前](#記号) |
| `appearance.scrollbarGlyphs` | `"blocks"` | スクロールバーの Git の印に使う文字。`"legacy"` は対応するフォントで位置がより細かくなる |
| `appearance.colorDepth` | `"auto"` | 端末に送る色の数。`"truecolor"` は約1677万色、`"256"` は256色。次に起動したときから変わる |
| `appearance.pointerShapes` | `true` | マウスポインターの形を場所に合わせて変える。押せるところでは指、文字を選べるところでは I 字、幅や高さを変えられる境目では両向きの矢印になる。OSC 22 に対応する端末 (kitty、Ghostty、foot、xterm) で働く。`false` なら形を変えない |
| `appearance.highlightActiveGroupBorder` | `true` | 作業中の分割の枠を目立たせる |
| `appearance.highlightDividers` | `true` | 幅を変えられる境目を、ポインターが載ったときに目立たせる |
| `appearance.animations` | `false` | アニメーションを付ける |
| `appearance.animationDuration` | `150` | アニメーションにかけるミリ秒。1 から 2000 |
| `editor.tabSize` | `4` | インデントの幅。既存のファイルでは中身から判断する |
| `editor.insertSpaces` | `true` | タブの代わりに空白を入れる |
| `editor.autoIndent` | `true` | 改行したときにインデントを引き継ぐ |
| `editor.autoDedent` | `true` | 閉じ括弧を打ったときにインデントを戻す |
| `editor.lineNumbers` | `true` | 行番号を表示する |
| `editor.wordWrap` | `false` | 長い行を右端で折り返して表示する。Alt+Z でも切り替わる。ファイルの内容は変わらない。コミットの内容の表示も折り返す。差分、競合の解決画面、Markdown プレビューには影響しない |
| `editor.wordWrapColumn` | `0` | 折り返す桁。`0` は表示の右端 |
| `editor.wordWrapBreak` | `"word"` | `"word"` は単語の切れ目で、`"character"` は文字単位で折り返す |
| `editor.languageOverrides` | `{}` | 折り返す桁や切れ目などを言語ごとに変える。書き方は「[言語ごとの設定](#言語ごとの設定)」に書いてある |
| `editor.indentGuides` | `false` | インデントの縦線を引く |
| `editor.highlightFirstIndentGuide` | `true` | いちばん外側のインデントの縦線も、カーソルがあるときに目立たせる |
| `editor.scrollLines` | `0` | コマンド「上へスクロール」(`view.scrollUp`) と「下へスクロール」(`view.scrollDown`) で動く行数。`0` は表示の高さの半分 |
| `editor.mouseScrollLines` | `3` | ホイール1目盛りで動く行数。1 から 20 |
| `editor.showTrailingNewline` | `true` | 末尾の改行の後ろの空行を表示する。隠しても、改行はファイルに残る |
| `editor.cursorStyle` | `""` | カーソルの形。`"block"`、`"underline"`、`"bar"`。空なら端末の設定に従う |
| `editor.gitGutter` | `true` | 変更した行の印を行番号の横に出す |
| `editor.scrollbarGitMarks` | `true` | 変更した行の印をスクロールバーに出す。`editor.gitGutter` も要る |
| `editor.inlineBlame` | `false` | カーソルのある行の右に、最後に変えた人と時期を出す |
| `editor.menuBar` | `true` | メニューバーを表示する |
| `editor.transparentBackground` | `false` | 背景を塗らず、端末の背景を見せる |
| `editor.tabBarStyle` | `"extended"` | タブバーの表示。`"extended"` は3行、`"hidden"` は区切りの1行だけ、`"auto-hide"` はポインターを載せたときだけ出す |
| `editor.gutterStyle` | `"compact"` | 行番号の左右の余白。`"minimal"`、`"compact"`、`"extended"` の順に広い |
| `editor.borderStyle` | `"rounded"` | 枠線の種類。`"theme"` と `"default"` はテーマの線、ほかに `"sharp"`、`"double"`、`"bold"`、`"ascii"`、`"none"` |
| `editor.selectionStyle` | `"background"` | 選択範囲の見せ方。`"invert"` は文字と背景の色を入れ替える |
| `editor.fullLineSelection` | `false` | 改行を含む選択を、行の右端まで塗る |
| `editor.bracketPairColorization` | `false` | 括弧の色を深さで変える。1万行を超えるファイルでは変えない |
| `editor.previewTabs` | `true` | 1回のクリックで開いたファイルを、次に開くファイルと入れ替わるタブに出す |
| `editor.focusOnOpen` | `false` | 1回のクリックでファイルを開いたときにエディタへ移る |
| `editor.reuseWindow` | `false` | 同じフォルダかその上のフォルダを開いている tue があれば、そこにファイルを開く |
| `editor.autoClosing.brackets` | `false` | 開き括弧を打ったときに閉じ括弧も入れる。行の終わり、空白の前、`)` `]` `}` の前でだけ働く |
| `editor.autoClosing.quotes` | `false` | 引用符を打ったときに閉じる引用符も入れる |
| `editor.autoClosing.skipClosing` | `true` | 自動で入った閉じ括弧と同じ文字を打つと、その後ろへ進む |
| `editor.autoClosing.deletePairs` | `true` | 自動で入った空の組の中で Backspace を押すと、両方消す |
| `editor.autoClosing.inStrings` | `false` | 文字列の中でも自動で閉じる |
| `editor.autoClosing.plainText` | `false` | 言語が分からないファイルでも自動で閉じる |
| `editor.autoSurround.enabled` | `true` | 選択して `(` `[` `{` `"` `'` `` ` `` を打つと、選択範囲を囲む |
| `editor.autoSurround.extraPairs` | `[]` | 囲むのに使う文字の組を足す。`[["«", "»"]]` のように開きと閉じを1文字ずつ書く |
| `editor.autoReload` | `true` | 開いているファイルをほかのプログラムが変更したら、自動で読み込み直す。保存していない変更があるファイルは読み込み直さない |
| `editor.syntaxHighlight` | `true` | シンタックスハイライトを使う |
| `editor.encoding` | `"utf-8"` | 新しいファイルの文字コード。`"utf-8"`、`"utf-8-bom"`、`"shift_jis"` |
| `editor.insertFinalNewline` | `true` | 保存するときに末尾へ改行を付ける |
| `editor.trimTrailingWhitespace` | `false` | 保存するときに行末の空白を消す |
| `editor.diffMode` | `"split"` | 差分の並べ方。`"split"` は左右、`"unified"` は上下 |
| `editor.diffContext` | `"changes"` | `"changes"` は変更の周辺だけ、`"full"` はファイル全体を表示する |
| `editor.diffWordWrap` | `false` | 差分の長い行を折り返す。折り返す桁と切れ目は `editor.wordWrapColumn` と `editor.wordWrapBreak` に従う |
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
| `sidebar.panelOrder` | `[]` | サイドバーの見出しを並べる順。`"explorer"`、`"search"`、`"changes"`、`"pullRequest"` で書く。書かなかった見出しは後ろに続く |
| `panel.position` | `"bottom"` | ターミナル、問題、参照を出すパネルの場所。`"right"` は右 |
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
| `markdown.editing` | `false` | Markdown ファイル編集時の整形、リスト編集、テーブル整形を有効にする |
| `markdown.wrapWidth` | `80` | Markdown プレビューの行の最大の幅 |
| `markdown.previewCommand` | `["tmv","-","--stdin-filepath=${file}"]` | [ブラウザで開くコマンド](#ブラウザで開くコマンドの設定)のプログラムと引数 |
| `lsp.enabled` | `true` | 言語サーバーを使う |
| `lsp.shared` | `true` | 同じフォルダを開く複数の tue で言語サーバーを共有する。1つの tue で再起動すると、ほかの tue も新しいサーバーにつながる |
| `lsp.idleTimeout` | `60` | 対応するタブをすべて閉じてから言語サーバーを止めるまでの秒数。`0` は止めない |
| `lsp.maxThreads` | `0` | 言語サーバーが使うスレッド数の上限の目安。`0` は制限しない |
| `lsp.servers` | `{}` | 言語サーバーの追加と変更 |
| `autocomplete.signatureHelp` | `true` | `(` や `,` を打ったときに引数の説明を出す |

### 言語ごとの設定

`editor.languageOverrides` に書くと、その言語のファイルでだけ値が変わります。形は ttt と同じです。

```json
{
  "editor": {
    "languageOverrides": {
      "markdown": { "wordWrapColumn": 80, "autoSurround": { "extraPairs": [["*", "*"]] } },
      "log": { "wordWrapBreak": "character" }
    }
  }
}
```

書けるのは `wordWrapColumn`、`wordWrapBreak`、`autoSurround` です。書かなかった項目は `editor` の同じ名前の項目に従います。`autoSurround.extraPairs` は `editor.autoSurround.extraPairs` に足されます。
言語の名前は `markdown`、`typescript`、`csharp` のように、VS Code の言語 ID で書きます。

折り返すかどうかは、言語ごとには変えられません。`editor.wordWrap` がすべてのファイルに効きます。以前の版で書いた言語ごとの `wordWrap` は、残っていても読みません。

### テーマ

Ctrl+K Ctrl+T で一覧から選べます。選んでいる間は画面の色が変わり、Enter で保存、Escape で元に戻ります。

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
  // VS Code のテーマの tokenColors もそのまま書ける。書いたときは "syntax" を使わず、当てはまる規則のない部分は標準の文字色になる
  "tokenColors": [{ "scope": "keyword.control", "settings": { "foreground": "#81a1c1" } }]
}
```

設定やテーマの名前を変えると、開いている画面の色もすぐに変わります。テーマのファイルを書き直したときは、`settings.json` を保存し直すと読み直します。

### 記号

`appearance.overrides` で、画面の記号を好きな文字に変えられます。`appearance.icons` がどちらの値でも、ここに書いた文字が優先されます。
書けるのは半角1文字だけです。それ以外の文字は使わず、ステータスバーで知らせます。ttt にだけある名前など、知らない名前は無視します。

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
| `more` | メニューを開くボタン |
| `add`、`remove`、`discard` | ステージ、ステージ解除、変更の破棄 |
| `replace`、`replace-all` | 置換、すべて置換 |
| `branch`、`commit` | ブランチ、コミット |
| `git-merge` | 行の右に出す、最後に変えた人の前 |
| `panel-explorer`、`panel-search`、`panel-changes`、`panel-pull-request` | サイドバーの見出し |
| `function`、`class`、`module`、`field`、`constant`、`variable`、`keyword`、`snippet` | 補完候補の種類 |

### 言語サーバーの設定

`lsp.servers` には、サーバーの名前ごとに次の項目を書きます。

| 項目 | 内容 |
|---|---|
| `command` | プログラムと引数。プログラムは `PATH` にある名前か絶対パス |
| `languages` | 拡張子かファイル名と、LSP の言語 ID の組 |
| `env` | サーバーに渡す環境変数の組 |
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

`roslyn`、`csharp-ls`、`pyright`、`ruff`、`tsc`、`typescript-language-server`、`bash-language-server`、`clangd`、`gopls`、`rust-analyzer`、
`vscode-css-language-server`、`vscode-html-language-server`、`vscode-json-language-server`、`yaml-language-server`、`marksman`、`docker-langserver`、
`dart`、`elixir-ls`、`haskell-language-server`、`lathe`、`jdtls`、`kotlin-language-server`、`lua-language-server`、`phpactor`、`ruby-lsp`、
`svelteserver`、`terraform-ls`、`vue-language-server`、`zls`

1つのファイルに使うサーバーは1つです。複数が当てはまるときは `lsp.servers` に書いた順、次に上の順で、最初に見つかったものを使います。ただし、`tsc` は 6 以前なら飛ばします。`command` を書くと、バージョンは確かめません。
設定を保存すると、内容が変わったサーバーだけが起動し直します。

### ブラウザで開くコマンドの設定

`markdown.previewCommand` には、プログラムと引数を順に書きます。プログラムは `PATH` にある名前か絶対パスです。
引数の `${file}` は、文書の絶対パスに置き換えます。まだ名前のないファイルでは、`${file}` を含む引数を省きます。

次の例は [mo](https://github.com/k1LoW/mo) を使います。

```json
{
  "markdown": { "previewCommand": ["mo"] }
}
```

tue は文書をいつも標準入力で渡します。mo は標準入力とパスを一緒に受け取ると失敗するので、`${file}` は書きません。
開いたあとの編集は、もう一度 Ctrl+K Shift+B を押すと表示します。相対パスの画像は表示しません。

tue は、コマンドを次のように起動します。

| 項目 | 内容 |
|---|---|
| 標準入力 | 編集中の全文。UTF-8、BOM なし、改行は LF |
| 作業フォルダ | 文書のフォルダ。まだないときは、tue で開いているフォルダ |
| 終了コード | `0` 以外なら失敗とみなし、標準エラーの内容 (UTF-8) をステータスバーに表示する |
| 動き続けるコマンド | tue を終了するときに止める |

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

確認の画面では、Left と Right か Tab で選んで Enter を押すか、`削除(D)` のようにかっこの中の文字を押します。Esc はキャンセルです。
元に戻せない操作の確認では、最初に「キャンセル」が選ばれています。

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
