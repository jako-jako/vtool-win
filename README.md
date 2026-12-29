# vtool

Windows標準の機能だけで動く、画面録画・結合・分割・字幕焼き込みのCLIです。FFmpegは使いません。

## 必要なもの

- Windows 10 (2004以降) または Windows 11。N エディションは Media Feature Pack も必要
- インストールは不要です。`vtool.exe` 1個をコピーするだけで使えます (Windowsに入っている .NET Framework 4.8 で動きます)
- ダウンロードした `vtool.exe` を起動すると「発行元を確認できませんでした」と警告が出ることがあります。署名を付けていないためです。入手元を確かめたうえで、PowerShellで `Unblock-File vtool.exe` を1回実行すると出なくなります

## ビルド

.NET 10 SDK が必要です (中のC#コンパイラーだけを使います)。NuGetパッケージとWindows SDKは不要です。

```
build.cmd
dist\vtool.exe --help
```

`build.cmd` は、ビルドの後に単体テストも実行します。

## 使い方

オプションを覚えなくても、`vtool gui` で開く画面から選べばコマンドを作れます。コピーしてターミナルに貼り付けるか、そのまま実行できます。

```
vtool gui                                          画面で選んでコマンドを作る
vtool record out.mp4 --select                      範囲をドラッグで選んで録画 (Escで取消)
vtool record out.mp4 --region 100,200,1280,720     X,Y,幅,高さ (実ピクセル)
vtool record out.mp4 --monitor 2 --time 0:30       2番目の画面を30秒
vtool record out.mp4 --active                      3秒後にアクティブなウィンドウを録画
vtool record out.mp4 --active --delay 5            待ち時間を5秒にする
vtool record out.mp4 --click ripple                クリックした位置に波紋を描く (circle: 色付きの円、both: 両方)
vtool record out.mp4 --click both --click-color red
vtool pause                                        録画を一時停止 (別のターミナルから)
vtool resume                                       録画を再開
vtool stop                                         録画を停止し、保存が終わるまで待つ
vtool concat a.mp4 b.mp4 -o joined.mp4
vtool split in.mp4 --at 1:00,2:30
vtool split in.mp4 --every 5:00 --outdir parts
vtool cut in.mp4 out.mp4 --start 0:10 --end 0:45
vtool cut in.mp4 out.mp4 --region 100,200,640,360  映像の一部の領域だけを切り出す (--start / --end と併用可)
vtool subs in.mp4 ja.srt out.mp4 --size 5          文字サイズは動画の高さに対する%
```

録画中は `p` で一時停止と再開、`q` か `Ctrl+C` で停止します。一時停止していた時間は動画に入らず、`--time` にも数えません。同時に録画できるのは1つだけです。

PowerShell ISE で直接実行すると、メッセージが赤字になって文字化けし、`p` や `q` も効きません。次のように別のウィンドウで起動してください。`vtool gui` で「PowerShell ISE用」を選ぶと、この形のコマンドを作れます。

```
Start-Process 'C:\tools\vtool.exe' -ArgumentList 'record out.mp4 --time 0:30'
```

末尾に `-WindowStyle Hidden` を付けると、黒い画面を出さずに録画します (`vtool gui` では「黒い画面を隠す」)。`p` と `q` は使えないので、`vtool pause` / `resume` / `stop` で操作します。失敗しても何も表示されません。

`--click` の色は、省略すると左クリックが橙、右クリックが青です。`--click-color` には `red` `orange` `yellow` `green` `blue` `purple` `pink` `white` `black` か、`FF0000` のような値を指定します。録画にだけ描かれ、実際の画面には出ません。

`--active` では、ウィンドウを動かすと録画範囲も付いていきます。動画のサイズは開始時のままです。ウィンドウを閉じると録画が終わります。手前に別のウィンドウが重なると、それも映ります。既存ファイルの上書きには `-y` を付けます。

## 制限

- 録画に音声は入りません
- 出力はMP4 (H.264) のみで、結合・分割でも再エンコードします
- 字幕はSRTのみです。表示時間が重なる字幕は、重なって描画されます
- `cut --region` のX,Yが奇数だと、切り出す位置が1ピクセルほどずれます
- 著作権保護された映像は録画できません

## ライセンス

Apache License 2.0。`vtool.exe` に入っているのは、このプロジェクトのコードだけです。サードパーティのライブラリやMicrosoftのDLLは同梱していません。
画面の取得、動画の変換、字幕の描画には、Windowsに入っている機能を使います。
