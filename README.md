# tue

[ttt](https://github.com/eugenioenko/ttt)を.NETで書き直したTUI Editor

## 利用対象

- Windows x64 (PowerShell v7 + Windows Terminal)
- Linux x64 (WSL)
- macOS (Appleシリコン)

IntelのMacと、ARM64のWindowsとLinuxには対応していません。
macOSで動作を確認したのはmacOS 26だけです。`tue` はmacOS 14.0以降、統合ターミナルに使う `libporta_pty.dylib` はmacOS 26.0以降を対象にビルドされています。

## インストール

### macOS (Appleシリコン) と Linux (x64)

```sh
curl -sSfL https://raw.githubusercontent.com/Keito654/tue/main/install.sh | sh
```

バージョンを指定する場合は引数で渡します。

```sh
curl -sSfL https://raw.githubusercontent.com/Keito654/tue/main/install.sh | sh -s -- v1.0.0
```

本体と共有ライブラリは `~/.local/share/tue` に配置され、`~/.local/bin/tue` にシンボリックリンクが作られます。`~/.local/bin` が `PATH` になければ、シェルの設定ファイルに自動で追記されます。

配置先を変えるには環境変数 `TUE_INSTALL_DIR` と `TUE_BIN_DIR` を指定してください。シェルの設定ファイルを変更しない場合は `--no-modify-path` (または `TUE_NO_MODIFY_PATH=1`) を付けます。

### Windows (x64・PowerShell)

```powershell
irm https://raw.githubusercontent.com/Keito654/tue/main/install.ps1 | iex
```

バージョンを指定する場合は `TUE_VERSION` を設定します。

```powershell
$env:TUE_VERSION='v1.0.0'; irm https://raw.githubusercontent.com/Keito654/tue/main/install.ps1 | iex
```

`%LOCALAPPDATA%\Programs\tue` に配置され、ユーザー環境変数 `PATH` に自動で追加されます。配置先を変えるには `TUE_INSTALL_DIR` を指定してください。`PATH` を変更しない場合は `TUE_NO_MODIFY_PATH=1` を設定するか、`-NoModifyPath` を渡して実行します。

### インストーラーの動作

どちらのスクリプトもファイルを置き換える前にSHA-256チェックサムと `--version` の出力を検証します。公開リリースはHTTPSで取得します。公開リリースが見つからない場合はGitHub CLI (`gh`) にフォールバックし、下書きリリースを取得します。`gh` を使うには事前の `gh auth login` が必要です。

### 手動配置

[リリース](#リリース)から取得したバイナリか自分でビルドしたバイナリを、任意のフォルダに配置して使うこともできます。統合ターミナルを使うには、OSに応じて次のファイルを同じフォルダに置いてください。

- Linux: `tue` と `libporta_pty.so`
- macOS: `tue` と `libporta_pty.dylib`
- Windows: `tue.exe`、`conpty.dll`、`x64\OpenConsole.exe`。`conpty.dll` と `OpenConsole.exe` を同梱しない場合もWindows標準の `conhost.exe` にフォールバックしますが、同梱するとWindows Terminalと同じConPTYが使われます。

`ttt-LICENSE.txt` は、tttのカラーテーマとファイルのアイコンの表 (どちらもMITライセンス) の著作権表示です。バイナリを再配布するときは一緒に置いてください。

macOS用のバイナリはアドホック署名だけで、公証を受けていないため、`spctl --assess` は拒否します。`install.sh` や `gh release download` で取得したファイルには `com.apple.quarantine` 属性が残らないため、そのまま起動できます。ブラウザでダウンロードすると属性が付くので、展開したフォルダで外してください。

```sh
xattr -d com.apple.quarantine tue libporta_pty.dylib
```

### 依存ソフト

- git: Git統合に必要
- **ripgrep (rg): 検索に必要。** クイックオープンでも使います。クイックオープンだけは、ripgrepがなければgitなどで一覧を作ります。
- gh: GitHubのプルリクエストの確認に必要。先に `gh auth login` を実行してください。
- gio: Linuxでファイルをゴミ箱に移すために必要。ない環境では、設定 `explorer.useTrash` を `false` にすると完全に削除できます。
- xdg-open: Linuxでエクスプローラーの項目をファイルマネージャーで開くために必要。
- macOS 15以降: macOSでファイルをゴミ箱に移すために必要。それより古いmacOSでも、上の設定で完全に削除できます。
- カーネル 5.3以降: Linuxで統合ターミナルに必要。WSLではWSL 2を使ってください。
- [tmv](https://github.com/Keito654/tmv) 1.2.0以降: Markdownをブラウザで開き、保存した内容を自動で表示するために必要。ほかのコマンドに変えるには、設定 `markdown.previewCommand` を使います。
- 言語サーバー: 補完や定義への移動などに必要。使う言語のものだけを入れてください。対応する言語と入れ方は [docs/reference.md](docs/reference.md) にあります。
- Nerd Font: 設定 `appearance.icons` を `nerd-font` にするときだけ、端末のフォントに必要。既定の表示には要りません。

Windowsでファイルをゴミ箱に移すのに追加ソフトは不要です。ネットワークドライブなどゴミ箱を使えない場所では、設定 `explorer.useTrash` を `false` にすると完全に削除できます。

### ビルド

.NET SDK 11とC/C++のリンカが必要です。WindowsはVisual Studio Build Toolsの「C++ によるデスクトップ開発」 (MSVCリンカとWindows SDK)、macOSはXcode Command Line Tools、Linuxはclangとzlib1g-devを用意してください。

```sh
dotnet publish src/Tue -c Release -o out
```

macOSではMicrosoft公式の.NET SDKを使ってください。
HomebrewのSDKはリンクに失敗します。ライブラリの場所を指定してリンクしても、できたバイナリはHomebrewのOpenSSL、Brotli、Zstandardを必要とし、それらがないMacでは起動しません。

#### リリース

`v1.4.0` のようなタグをpushすると、GitHub ActionsがWindowsとLinux用のアーカイブと `.sha256` ファイルを作り、GitHub Releaseの下書きに追加します。`v1.4.0-rc.1` のように `-` を含むタグはプレリリースになります。

GitHub ActionsのmacOSジョブは、ホスト型ランナーのキュー待ちで止まるためコメントアウトしています。macOS用の `osx-arm64` アーカイブは、下書きが作られたあとに手元のMacで `pwsh -File scripts/release.ps1 -Version 1.4.0` を実行してビルドし、既存の下書きリリースに追加します。

```sh
git tag v1.4.0 && git push origin v1.4.0
pwsh -File scripts/release.ps1 -Version 1.4.0   # 下書きの作成後に、Macでosx-arm64をビルドして追加
gh release download v1.4.0                      # Actionsとアップロードの完了後に、下書きから取得
```

下書きの取得やアップロードができるのは、リポジトリに書き込めるアカウントで `gh auth login` を済ませた人だけです。

手元でビルドするときは、PowerShell 7で `scripts/release.ps1` を実行します。対象RIDは `win-x64`、`linux-x64`、`osx-arm64` です。省略すると実行環境のRIDを使います。

```sh
pwsh -File scripts/release.ps1 -Version 1.4.0 -DryRun      # 実行内容のみ確認
pwsh -File scripts/release.ps1 -Version 1.4.0 -LocalOnly   # テスト、ビルド、アーカイブと.sha256の生成
```

出力先は `artifacts/release/<タグ>/` です。`-LocalOnly` を付けないと、GitHub Releaseへのアップロードも行います。リリースがなければ公開状態で作るので、下書きにするには `-Draft` を付けてください。

### テスト

```sh
tests/check.sh   # 実行環境で動かせるテストをまとめて実行
```

コミットしていない変更も含めた今のファイルを `artifacts/check/` に書き出し、実行環境に応じて次のテストを同時に実行します。GitHub ActionsのmacOSジョブはコメントアウトしているため、macOSは手元のMacで `tests/check.sh` を実行して確認します。

| 実行環境 | テスト | 必要なもの |
| --- | --- | --- |
| macOS | Linuxの全テスト、macOSの全テスト、インストーラーのテスト、リリース用スクリプトのテスト | Docker、PowerShell 7、ripgrep、Python 3、Microsoft公式の.NET SDK |
| Linux | Linuxの全テスト、インストーラーのテスト、リリース用スクリプトのテスト | Docker、PowerShell 7、Python 3、curl |
| Windows (Git Bash) | 単体テスト、インストーラーのテスト、リリース用スクリプトのテスト | .NET SDK、PowerShell 7、ripgrep |

次のコマンドをcloneごとに一度実行すると、`tests/check.sh` に通っていない内容のブランチをpushできなくなります。Claude Codeはセッションの開始時に自動で実行します。

```sh
git config core.hooksPath .githooks
```

一部のテストだけを実行するには、次のコマンドを使います。

```sh
dotnet test tests/Tue.Tests                     # 単体テスト (Windows)
dotnet build tests/Tue.Tests && tests/unit.sh   # 単体テスト (macOS / Linux)
tests/e2e/linux.sh check_merge                  # Linuxの単体テストと、名前にcheck_mergeを含むe2eテスト
CPUS=2 LAG=0.5 tests/e2e/linux.sh               # 遅い環境の再現。CPUを2個にし、キー入力とアプリの出力をそれぞれ0.5秒遅らせる
tests/e2e/macos.sh                              # macOSの全テスト
.venv/bin/python tests/e2e/run.py artifacts/macos/tue check_merge   # macOSのe2eテストを名前で絞る。先にmacos.shを実行する
```

tttとのメモリの比較は、同じPythonで `tests/e2e/memory.py <tueのバイナリ> <tttのバイナリ>` を実行します。

## 使い方

```sh
tue                    # 現在のフォルダを開く
tue ~/src/app          # フォルダを開く
tue main.cs:10:5       # ファイルの10行目、5文字目を開く
tue -r main.cs:10:5    # 既に開いている画面があればそこに開く
tue -n main.cs         # 新しい画面で開く
tue --config team.json # 設定ファイルを指定する
tue https://github.com/<所有者>/<リポジトリ>/pull/<番号>  # プルリクエストを開く
```

すべてのキー操作、settings.jsonの項目、文字コードの扱いは [docs/reference.md](docs/reference.md) にあります。

## 機能概要

- Editor: シンタックスハイライト、折りたたみ、長い行の折り返し、複数カーソルと矩形選択、分割ペイン、ほかのプログラムが変更したファイルの自動更新。IME対応。UTF8(BOMあり、BOMなし）、ShiftJISに対応。
- キー操作: VS Codeの既定のキーに合わせています。端末から届かないキーには、`Ctrl+K` で始まる代わりのキーがあります。macOSのGhosttyでは、既定の `Cmd+←` が「すべて選択」になります。行頭への移動に変える設定は [docs/reference.md](docs/reference.md#端末から届くキー) にあります。変更は `Ctrl+K` `Ctrl+S` の画面か、keybindings.jsonで行います。
- ファイルエクスプローラー: サイドバーからファイルを閲覧、フィルタリング、管理できます。ファイルやフォルダは `Ctrl+C`、`Ctrl+X`、`Ctrl+V` でコピーと移動ができます。
- 検索: 正規表現とファイルフィルターを使用して、複数のファイル間でテキストを検索および置換します。
- Git統合: 差分表示でファイルを編集し、変更をステージングし、競合を解決し、GitHubのプルリクエストを確認します。カーソルのある行を最後に変えた人と時期も表示できます。
- 統合ターミナル: シェルは下部のパネル、またはコードの横にあるタブで実行できます。パネルは右側にも置けます。
- LSP: 補完、型と引数の説明の表示、定義やシンボルへの移動、参照の検索、名前の変更、クイックフィックス、整形、エラーと警告の表示ができます。
- クイックオープン: `Ctrl+P` でファイルを名前から探して開けます。
- 最近のフォルダ: フォルダを開く画面で、前に開いたフォルダを選べます。
- コマンドパレット: `F1` か `Ctrl+Shift+P` で操作を名前から探して実行できます。
- 外観: tttの23のカラーテーマを内蔵しています。`Ctrl+K` `Ctrl+T` で見本を見ながら選べます。枠線、アイコン、タブバー、行番号なども設定で変えられ、`Ctrl+K` `Z` で本文だけの表示になります。
- Markdownプレビュー: 編集中の内容を、整形した形で横に並べて確認できます。`Ctrl+K` `Shift+B` で、[tmv](https://github.com/Keito654/tmv) などの外部のコマンドを使ってブラウザで開くこともできます。tmvでは、ファイルを保存すると自動で表示が変わります。
- 設定: `Ctrl+K` `,` の画面か「オプション」メニューで変えると、すぐに反映されます。設定はsettings.jsonに保存されるので、ファイルで共有できます。

### 対応予定

- UTF8, ShiftJIS以外の文字コードへの対応

### 対応予定なし

- デバッグ
- プラグイン

