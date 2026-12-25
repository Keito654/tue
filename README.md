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

macOS用のバイナリはアドホック署名だけで、公証を受けていないため、`spctl --assess` は拒否します。`install.sh` や `gh release download` で取得したファイルには `com.apple.quarantine` 属性が残らないため、そのまま起動できます。ブラウザでダウンロードすると属性が付くので、展開したフォルダで外してください。

```sh
xattr -d com.apple.quarantine tue libporta_pty.dylib
```

### 依存ソフト

- git: Git統合に必要
- **ripgrep (rg): 検索に必要**
- gh: GitHubのプルリクエストの確認に必要。先に `gh auth login` を実行してください。
- gio: Linuxでファイルをゴミ箱に移すために必要。ない環境では、設定 `explorer.useTrash` を `false` にすると完全に削除できます。
- xdg-open: Linuxでエクスプローラーの項目をファイルマネージャーで開くために必要。
- macOS 15以降: macOSでファイルをゴミ箱に移すために必要。それより古いmacOSでも、上の設定で完全に削除できます。
- カーネル 5.3以降: Linuxで統合ターミナルに必要。WSLではWSL 2を使ってください。
- 言語サーバー: 補完や定義への移動などに必要。使う言語のものだけを入れてください。対応する言語と入れ方は [docs/reference.md](docs/reference.md) にあります。

Windowsでファイルをゴミ箱に移すのに追加ソフトは不要です。ネットワークドライブなどゴミ箱を使えない場所では、設定 `explorer.useTrash` を `false` にすると完全に削除できます。

### ビルド

.NET SDK 11とC/C++のリンカが必要です。WindowsはVisual Studio Build Toolsの「C++ によるデスクトップ開発」 (MSVCリンカとWindows SDK)、macOSはXcode Command Line Tools、Linuxはclangとzlib1g-devを用意してください。

```sh
dotnet publish src/Tue -c Release -o out
```

macOSではMicrosoft公式の.NET SDKを使ってください。
HomebrewのSDKはリンクに失敗します。ライブラリの場所を指定してリンクしても、できたバイナリはHomebrewのOpenSSL、Brotli、Zstandardを必要とし、それらがないMacでは起動しません。

#### リリース

`v1.4.0` のようなタグをpushすると、GitHub ActionsがWindows、Linux、macOS用のアーカイブと `.sha256` ファイルを作り、GitHub Releaseの下書きに追加します。`v1.4.0-rc.1` のように `-` を含むタグはプレリリースになります。

```sh
git tag v1.4.0 && git push origin v1.4.0
gh release download v1.4.0   # Actionsの完了後に、下書きから取得
```

下書きを取得できるのは、リポジトリに書き込めるアカウントで `gh auth login` を済ませた人だけです。

手元でビルドするときは、PowerShell 7で `scripts/release.ps1` を実行します。対象RIDは `win-x64`、`linux-x64`、`osx-arm64` です。省略すると実行環境のRIDを使います。

```sh
pwsh -File scripts/release.ps1 -Version 1.4.0 -DryRun      # 実行内容のみ確認
pwsh -File scripts/release.ps1 -Version 1.4.0 -LocalOnly   # テスト、ビルド、アーカイブと.sha256の生成
```

出力先は `artifacts/release/<タグ>/` です。`-LocalOnly` を付けないと、GitHub Releaseへのアップロードも行います。リリースがなければ公開状態で作るので、下書きにするには `-Draft` を付けてください。

### テスト

```sh
dotnet test tests/Tue.Tests                     # 単体テスト (Windows)
dotnet build tests/Tue.Tests && tests/unit.sh   # 単体テスト (macOS / Linux)
tests/e2e/linux.sh                                # Linuxでの全テスト (Dockerを使用)
```

macOSのe2eテストは、`tests/e2e/requirements.txt` を入れたPythonで `tests/e2e/run.py <バイナリ>` を実行します。
tttとのメモリの比較は、同じPythonで `tests/e2e/memory.py <tueのバイナリ> <tttのバイナリ>` を実行します。

## 使い方

```sh
tue                    # 現在のフォルダを開く
tue ~/src/app          # フォルダを開く
tue main.cs:10:5       # ファイルの10行目、5文字目を開く
tue --config team.json # 設定ファイルを指定する
tue https://github.com/<所有者>/<リポジトリ>/pull/<番号>  # プルリクエストを開く
```

キー操作、settings.jsonの項目、文字コードの扱いは [docs/reference.md](docs/reference.md) にあります。

## 機能概要

- Editor: シンタックスハイライト、折りたたみ、長い行の折り返し、分割ペイン、ほかのプログラムが変更したファイルの自動更新。IME対応。UTF8(BOMあり、BOMなし）、ShiftJISに対応。
- ファイルエクスプローラー: サイドバーからファイルを閲覧、フィルタリング、管理できます。
- 検索: 正規表現とファイルフィルターを使用して、複数のファイル間でテキストを検索および置換します。
- Git統合: 差分表示でファイルを編集し、変更をステージングし、競合を解決し、GitHubのプルリクエストを確認します。
- 統合ターミナル: シェルは下部のパネル、またはコードの横にあるタブで実行できます。
- LSP: 補完、型と説明の表示、定義への移動、参照の検索、名前の変更、整形、エラーと警告の表示ができます。
- コマンドパレット: `Ctrl+P` で操作を名前から探して実行できます。
- Markdownプレビュー: 編集中の内容を、整形した形で横に並べて確認できます。
- 設定ファイル: settings.jsonに設定を記載し共有。

### 対応予定

- カラーテーマ
- VSCode相当のキーバインディング
- UTF8, ShiftJIS以外の文字コードへの対応

### 対応予定なし

- デバッグ
- プラグイン

