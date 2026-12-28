# AGENTS.md

[ttt](https://github.com/eugenioenko/ttt)を.NETで書き直したTUI Editor



- npxの代わりに pnpx(pnpm dlx)を利用してください。

## 確認とpush

1. pushする前に `tests/check.sh` を実行し、終了コード0を確認する。実行環境で動かせるテストを、コミットしていない変更も含めた今のファイルで実行する。macOSではCIで止めているmacOSのテストもここで実行する。5分ほどかかるので、コマンドの制限時間は10分にする。
2. 失敗したら、表示されたログを読んで直し、1に戻る。
3. すべてコミットしてpushする。確認した後にファイルを変えたら、1に戻る。

| ルール | 守らせる仕組み |
| --- | --- |
| `tests/check.sh` に通った内容だけをpushする | `.githooks/pre-push` |
| macOSのテストとリリースビルドは手元のMacで確認する。GitHub ActionsのmacOSジョブはコメントアウトしている | macOSで `tests/check.sh` を実行し、`.githooks/pre-push` で未確認のpushを止める |
| キー入力とアプリの出力がそれぞれ150ミリ秒遅れて届いても、e2eテストが通る | `tests/e2e/linux.sh` と `tests/e2e/macos.sh` の `LAG=0.15` |
| gitや非同期処理が遅くても、単体テストが通る | `tests/unit.sh` と `tests/unit.ps1` の `TUE_SLOW_WORK` |
| テストでは、画面に出るはずの変化を待ってから、次のキー入力や検証に進む。決まった時間だけ待つ方法は使わない | 上の2行の仕組み。ただし、見つかるのは待ち時間が足りないテストだけ |
| 修正をすべて集めてマージし、1回のCIで確認する | `ci.yml` の `concurrency`。mainへの新しいpushが、実行中の古いCIを止める |
| CIが失敗したら、再実行の前に手元で再現する。`CPUS=2 LAG=0.5 tests/e2e/linux.sh` のように、CPUを減らすか遅れを増やす | なし。各自で判断する |
| `git push --no-verify` は、ユーザーが指示したときだけ使う | なし |
| 手元で確認できなかったOSがあるときは、PRに未確認のOSを書く。macOSで確認したときは「Windowsは未確認」と書く。WindowsのテストはCIが確認する。macOS以外で確認したときは「macOSは未確認」と書く。macOSのテストはCIで実行しないため、Macで確認する | なし |
