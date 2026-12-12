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
| 設定 | 記録を停止・再開できます。停止時は進行中の記録を「記録停止」で閉じます。 |
| 言語設定 | 日本語、English、Deutsch、Français、한국어、简体中文、繁體中文に切り替えられます。 |

時刻は記録したPCの現地時刻です。日時にカーソルを合わせるとUTCとの時差、マップ名に合わせるとエリアIDとマップIDが分かります。継続時間は端末の時刻調整とは独立して計測します。

## チャット通知と地図フラッグ

他のプレイヤーが自分をターゲットした瞬間に、自分のチャット欄へ1回表示します。初期状態はオンです。

> [Target Ledger] Sample Player@World があなたをターゲットしました。  リムサ・ロミンサ  相手 X 10.1 Y 12.3  自分 X 11.2 Y 12.8

**「相手」の座標をクリック**すると、ターゲットされた時点で相手がいた場所に地図フラッグを置けます。「自分」の座標も個別にクリックできます。位置が取得できなかった側のリンクは表示しません。自動で地図を開いたり、フラッグを移動したりすることはありません。

継続中や終了時にはチャット通知を出しません。解除後に再度ターゲットされると、改めて通知します。チャット表示だけを止めるには `/targetledger` →「設定」で「ターゲットされたときにチャット欄で通知する」をオフにしてください。履歴とDiscord通知の設定は変わりません。

## Discordへの通知（任意）

初期状態はオフです。自分と相手のキャラクター名とホームワールド、開始・終了日時、継続時間、終了理由、マップと双方の座標を投稿します。宛先チャンネルの閲覧権限を確認してから有効にしてください。

1. Discordで通知先のチャンネル用にWebhookを作成し、URLをコピーします。
2. `/targetledger` →「設定」→「Discord」でURLを貼り付け、「URL を設定」を押します。
3. 「サンプルでテスト送信」を押して宛先を確認します。テストでは接続確認のメッセージだけを送ります。
4. 「新しい記録を Discord に送る」をオンにします。同じ設定フォルダーを使う全キャラクターに適用されます。

オンにした後に開始した観測が終了し、PC内への保存が成功すると送信します。短時間に重なった場合は最大5件を1通にまとめます。以前の履歴は送りません。オフにするかURLを変更・削除すると送信待ちの分は取り消されます。送信済みのメッセージはDiscordに残ります。URLを変更した場合は、もう一度オンにしてください。

URLは伏せ字で入力し、Windowsのユーザー単位で暗号化して設定に保存します。変更前の暗号化済み設定がバックアップに最大3世代残ります。バックアップからの自動復元時には通知がオフになります。URLを無効にするにはDiscord側でWebhookを削除してください。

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

**Discord notifications are optional and off by default.** Paste a Discord webhook URL under **Settings → Discord**, apply it and send a sample message to confirm the destination. The test contains no character data. Enable **Send new entries to Discord** to post both names and home worlds, times, duration, end reason, maps and coordinates for new observations after local storage succeeds. Anyone with channel access may see those details. This setting applies to all characters using the same configuration folder. Previous history is never uploaded. The URL is protected with Windows user-scoped encryption, including in up to three backup generations. Changing the URL requires enabling notifications again. Revoke a URL in Discord to invalidate it. Delivery is best effort. A connection failure can leave a local entry without a Discord post.

**Local chat notices are on by default.** When another player targets you, click the coordinates marked **Player** or **You** to place a flag on the map at that starting position. Missing positions are omitted. Only the start is announced, once per player per observation. This message is local. Disable it in Settings independently of recording and Discord.

**Language settings** offers Japanese, English, German, French, Korean, Simplified Chinese and Traditional Chinese. First launch checks the game, then Dalamud, then English. Saved choices persist. Map names retain the game language used at capture.

## Build

Use the .NET 10 SDK, the Dalamud API 15 development files and PowerShell. Run `./package.ps1` to restore locked dependencies, rebuild Release and verify the ZIP. See [validation notes](VALIDATION.md) for tests and limitations.

Optional support for Roxyz0501 is available on [Ko-fi](https://ko-fi.com/roxyz0501).
