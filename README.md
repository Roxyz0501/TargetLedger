# Target Ledger

**Roxyz0501** · Dalamud API 15 · Windows x64 · [MIT](LICENSE) · [Releases](https://github.com/Roxyz0501/TargetLedger/releases)

自分が他のプレイヤーからターゲットされた時間と場所を、PC内に記録します。追加のプラグインは不要です。

## 導入と使い方

1. `/xlsettings` の試験的機能で、カスタムプラグインリポジトリに次のURLを追加します。既に登録済みなら省略できます。

   `https://raw.githubusercontent.com/Roxyz0501/DalamudPluginRepo/main/repo.json`

2. `/xlplugins` で **Target Ledger** を検索してインストールします。初期設定では記録が有効です。
3. `/targetledger` で画面を開閉します。閉じていても記録は続きます。

| タブ | 操作 |
| --- | --- |
| ターゲット中 | 相手と自分の名前・ホームワールド、開始日時、経過時間、開始時のマップと双方のX・Y座標を確認できます。複数人は別々に表示します。 |
| 履歴 | 1回のターゲットを1行にまとめ、終了日時、継続時間、終了地点、終了理由も表示します。開始日で絞り込むか、名前・ワールド・マップの一部を入力してEnterまたは「検索」を押します。「更新」で保存先を再確認できます。 |
| 設定 | 記録・チャット通知・撮影・Discord通知を切り替えます。記録を停止すると進行中の記録を「記録停止」で閉じます。 |
| 言語設定 | 日本語、English、Deutsch、Français、한국어、简体中文、繁體中文に切り替えられます。 |

時刻は記録したPCの現地時刻です。日時にカーソルを合わせるとUTCとの時差、マップ名に合わせるとエリアIDとマップIDが分かります。継続時間は端末の時刻調整とは独立して計測します。

## 戦闘コンテンツ中の自動停止

`/targetledger` →「設定」で **「戦闘コンテンツ中は記録を一時停止する」** をオンにします。初期状態はオフです。

- ダンジョン、討伐・討滅戦、レイド、PvP、ディープダンジョン、エウレカやボズヤなどで、入場から退出まで記録・チャット通知・Discordの自動通知・撮影を止めます。戦闘開始前や全滅後も停止を維持し、画面上部に停止中と表示します。
- 通常フィールドでの戦闘、街、ウルヴズジェイル係船場、オーシャンフィッシングやドマ式麻雀などでは止まりません。
- 一時停止時に進行中の記録は「戦闘コンテンツ」で閉じます。送信待ちの通知や未完了の撮影を取り消します。履歴や保存済み画像は引き続き閲覧できます。
- 退出するか、この設定をオフにすると、次にターゲットされたときから記録します。記録自体を手動でオフにしている場合はオフのままです。

## チャット通知と地図フラッグ

ターゲットの開始と終了を自分のチャット欄に1回ずつ表示します。終了通知には継続時間（時・分・秒・ミリ秒）と終了理由が入ります。初期状態はオンです。

> [Target Ledger] Sample Player@World があなたをターゲットしました。  リムサ・ロミンサ  相手 X 10.1 Y 12.3  自分 X 11.2 Y 12.8
>
> [Target Ledger] Sample Player@World からのターゲット終了　継続時間 00:01:23.456（解除）  リムサ・ロミンサ  相手 X 10.4 Y 12.2  自分 X 11.2 Y 12.8

**「相手」「自分」の座標をクリック**すると、開始通知なら開始地点、終了通知なら終了地点に地図フラッグを置けます。位置が取得できなかった側のリンクは表示しません。自動で地図を開いたり、フラッグを移動したりすることはありません。

継続中に通知を繰り返すことはありません。チャット表示だけを止めるには `/targetledger` →「設定」で「ターゲットの開始・終了をチャット欄で通知する」をオフにしてください。

## スクリーンショット（任意）

1. `/targetledger` →「設定」で「ターゲットされたときにスクリーンショットを保存する」をオンにします。初期状態ではオフです。
2. 新たにターゲットされると、検出直後のゲーム画面を1枚保存します。「ターゲット中」または「履歴」で相手の名前の下にある「画像を見る」を押すと、プラグイン内で拡大・縮小して確認できます。プレビューの端をドラッグして大きさを調整できます。
3. 「保存先を開く」でプラグイン専用の保存先を開けます。画像は設定フォルダーの `screenshots/yyyy-MM-dd/` 以下に開始日ごとに保存します。FFXIV標準のスクリーンショットフォルダーは使いません。

**撮影とDiscord通知が両方オンの場合、開始通知に画像を自動添付します。チャットやキャラクター名など、画面に写る情報も共有されます。** PC内だけで画像を確認したい場合はDiscord通知をオフにしてください。

JPEGの長辺は最大2560ピクセルです。同時に複数人にターゲットされた場合、同じフレームの画像を各記録から開けます。撮影をオフにしても保存済みの画像は残ります。自動削除はしないため、必要に応じて保存先で整理してください。削除後も履歴の文字情報は残ります。

処理が集中したときやエリア移動・終了時には撮影できない場合があります。画像がない場合も観測の記録は続きます。保存が3回連続で失敗した場合は、保存先の空き容量などを確認し、設定から撮影を再開してください。

## Discordへの通知（任意）

初期状態はオフです。自分と相手のキャラクター名とホームワールド、開始・終了日時、継続時間、終了理由、マップと双方の座標を投稿します。宛先チャンネルの閲覧権限を確認してから有効にしてください。

1. Discordで通知先のチャンネル用にWebhookを作成し、URLをコピーします。
2. `/targetledger` →「設定」→「Discord」でURLを貼り付け、「URL を設定」を押します。
3. 「サンプルでテスト送信」を押して宛先を確認します。テストでは接続確認のメッセージだけを送ります。
4. 「ターゲットの開始・終了を Discord に通知する」をオンにします。同じ設定フォルダーを使う全キャラクターに適用されます。

有効にしてから始まる観測が対象です。開始時には名前・ワールド・開始日時・地点を送ります。撮影も有効なら画像を添付します。画像の取得失敗や容量超過時は本文だけ送ります。終了時には履歴の保存後に継続時間・終了理由・開始と終了の日時と地点を送り、画像は再添付しません。

短時間に重なった場合は開始・終了別に最大5件を1通にまとめます。以前の履歴や画像は送りません。Discord通知をオフにするかURLを変更・削除すると送信待ちの分は取り消されます。送信済みのメッセージや画像はDiscordに残ります。URLを変更した場合は、もう一度オンにしてください。

URLは伏せ字で入力し、Windowsのユーザー単位で暗号化して設定に保存します。変更前の暗号化済み設定がバックアップに最大3世代残ります。バックアップからの自動復元時にはDiscord通知と撮影がオフになります。URLを無効にするにはDiscord側でWebhookを削除してください。

通信障害・送信待ちの上限・終了処理で通知が届かないことがあります。結果不明の投稿は自動で再送しません。送信が一時停止したら、Webhookと接続を確認し、設定から再開してください。PC内の履歴は引き続き記録されます。

## 観測範囲と保存

- ゲームが通知した他プレイヤーの通常ターゲットの変更が対象です。導入・再開前から続くターゲット、視線やフォーカスターゲット、NPC、クライアントに届かない操作は記録できません。記録時刻には通信や処理の遅れが含まれます。
- 対象が自分から外れたことを確認した場合は「解除」です。「見失い」「エリア移動」「ログアウト」などは観測を終えた時刻です。相手が実際に解除した時刻は不明です。取得できない座標は「—」で示します。相手の座標も自分がいる階層の地図に投影します。
- 開始・終了時にだけ位置を読み取ります。移動経路の保存や周囲全員の定期走査は行いません。記録中の相手に限り、画面内のオブジェクトがまだ存在するかを毎秒1回確認します。
- 終了した記録はプラグイン設定フォルダーの `history/yyyy-MM-dd.sqlite` に開始日ごとに保存します。同じPCの同じ設定フォルダーを使うキャラクター間で履歴を共有します。キャラクター名や地点を含む平文のローカルデータです。自動削除はありません。アカウントIDやコンテンツIDは保存しません。
- 設定は変更があれば60秒ごととログアウト・正常終了時に保存します。強制終了すると、進行中や書き込み待ちの記録と未保存の設定は失われる場合があります。
- 初回の表示言語はゲーム、Dalamud、英語の順で決まります。保存済みの選択を優先します。マップ名は記録時のゲームデータの言語のままです。

## English

Open **/targetledger** to review players who targeted you. Install **Target Ledger** from the shared repository above using `/xlsettings` and `/xlplugins`. Recording starts enabled. **Targeting you** shows current observations. **History** shows one row per completed observation with both names and home worlds, local timestamps, elapsed time, end reason and map coordinates at both ends. Filter by start date or press Enter to search by name, world or map. Use **Settings** to pause.

Only hard target changes seen by this client can be recorded. Existing targets at startup and changes outside client visibility can be missed. Lost sight and zoning mark the end of observation. Unknown positions show a dash. Both positions use your current map. Local unencrypted history is shared by characters using the same configuration folder and retained until removed. Movement between endpoints is never recorded.

**Pause recording in combat duties** is off by default in Settings. Enable it to suspend recording, chat notices, automatic Discord posts and screenshots throughout dungeons, trials, raids, PvP and other combat duties, including downtime between fights. Entering closes open observations and cancels pending notifications and captures. History stays available. Leaving automatically resumes observation of new targets if recording is enabled. Outdoor combat, gathering activities and Gold Saucer games are unaffected.

**Local chat notices are on by default.** Each observation produces a start and end notice. The latter includes elapsed time and the end reason. Click the coordinates marked **Player** or **You** to flag that position at the time of the notice. Missing positions are omitted. Disable chat notices under Settings independently of recording and Discord.

**Screenshots are off by default.** Enable **Save a screenshot when someone targets you** in Settings. Click **View image** under a player's name in either list and resize the preview window to inspect the start frame. JPEGs are stored in the plugin configuration directory under `screenshots/yyyy-MM-dd/`, up to 2560 pixels on the long edge. Simultaneous observations can share a frame. Files remain until removed. A missing or skipped image does not prevent text logging.

**Discord notifications are off by default.** Paste a webhook URL under **Settings → Discord**, apply it and send a sample message. The test contains no character data or images. Enable **Send targeting start and end notices to Discord** to post both names and home worlds, times, maps and coordinates at the start of new observations. After local history is saved, the end notice includes duration and reason.

**Enabling both settings automatically shares the start screenshot, including visible in-game chat, with the Discord channel.** The image is attached only to the start notice. Previous history and images are never uploaded. Settings apply to all characters using this configuration folder. The URL uses Windows user-scoped encryption, including in up to three backup generations. Restoring a backup turns off screenshots and Discord. Changing the URL requires enabling notifications again. Revoke a URL in Discord to invalidate it. Delivery is best effort.

**Language settings** offers Japanese, English, German, French, Korean, Simplified Chinese and Traditional Chinese. First launch checks the game, then Dalamud, then English. Saved choices persist. Map names retain the game language used at capture.

## Build

Use the .NET 10 SDK, the Dalamud API 15 development files and PowerShell. Run `./package.ps1` to restore locked dependencies, rebuild Release and verify the ZIP. See [validation notes](VALIDATION.md) for tests and limitations.

Optional support for Roxyz0501 is available on [Ko-fi](https://ko-fi.com/roxyz0501).
