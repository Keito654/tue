# リスク検証（使い捨て）

ttt を .NET へ移植する前に、失敗すると設計が変わる点だけを確かめた試作です。本体には流用しません。

## 結果

| リスク | 結果 | 本体での決定 |
|---|---|---|
| 内蔵ターミナルで実カーソルが入力位置を外れる | 対策なしは 881 フレーム中 40 でずれた。2 ms 待つと 843 中 0 | 端末の状態は UI スレッドだけで更新する。出力が 2 ms 途切れるまで描画を待つ（上限 12 ms）。子アプリがカーソルを隠しても位置は動かす |
| Windows で「𠮟」や絵文字が入らない | XenoAtom.Terminal 2.7.0 の既定経路で再現（合成したキーイベントを使用） | サロゲートの片割れをキーイベントから組み立て直す（`SurrogateInput.Repair`） |
| 大きいファイルで入力が遅い | キー入力から描画までの p50 は 2 千行で 0.7 ms、2 万行で約 1.9 ms、20 万行で約 14 ms。p95 は最大 19 ms | `CodeEditor` を使う。1 キーごとに `TextSnapshot` が全文をコピーするので、時間はファイルサイズに比例する |
| 端末の大量出力中に入力が遅い | 毎秒約 6.3 万行を流しても p95 は約 2 ms | 描画回数に上限を設ける（試作は毎秒約 350 回描き、CPU を 1 コア分使う） |
| 放置時の CPU | `Terminal.Run` に更新コールバックを渡すと 2.0 %、渡さないと 0.1 % 以下 | `TerminalApp` を直接起動し、`Post` で更新する |
| Linux での動作と配布 | Ubuntu 26.04 と Debian 12 で動作。26.04 でビルドすると Debian 12 と Ubuntu 22.04 では起動できない | 公式 SDK を使い、Ubuntu 22.04 上でビルドする |
| Windows 実機 | **未確認** | 下の手順で確認する |

計測環境は Apple M5、macOS、Native AOT、画面 120x40 です。Linux は arm64 のコンテナです。

## Windows での確認手順

1. `app/out-win/spike-win-x64.zip` を Windows へコピーして展開する。
2. Windows Terminal（PowerShell 7）で `test.cmd` を実行する。画面が 2 回開く。
3. 1 回目は、下の `IME>` の位置に「日本語」「𠮟」「👍」を IME で入力する。変換中の文字と候補の窓が、入力位置に出るかを見る。
4. F6 でエディタへ移り、同じ文字を入力する。Ctrl+Q で終了する。
5. 2 回目は PowerShell が開く。同じことを試し、可能なら `codex` か `claude` も起動して試す。
6. `log-child.txt` と `log-pwsh.txt`、それに窓の位置がずれた場合は画面の写真を保存する。

ログには入力した文字が残ります。パスワードなどは入力しないでください。

## 再実行

```sh
cd harness && python3 -m venv .venv && .venv/bin/pip install pyte
.venv/bin/python checks.py ../app/out-osx/spike editor_caret terminal_caret terminal_caret_negative_control kit idle flood latency_rounds
./linux.sh /tmp/spike-linux
dotnet run ../wininput/check.cs    # Windows のキー処理
dotnet run ../wininput/editor.cs   # CodeEditor までの経路
```

`terminal_caret_negative_control` は、わざと壊した動作を検出できることを示す対照実験です。

Homebrew 版 SDK で Native AOT ビルドをするには `LIBRARY_PATH` が要ります。

```sh
export LIBRARY_PATH=/opt/homebrew/lib:/opt/homebrew/opt/openssl@3/lib:/opt/homebrew/opt/brotli/lib:/opt/homebrew/opt/zstd/lib
```
