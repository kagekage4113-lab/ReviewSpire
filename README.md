# ReviewSpire(レビュースパイア / ふり返りMOD)

**Slay the Spire 2 のランが終わった後に、「なんで負けたのか」「どう打てばよかったのか」を日本語で見せるMODです。**

> MOD ID: **Sts2CoachReview**　／　対応: Slay the Spire 2 **v0.115.0**、ソロ、**日本語表示のみ**
>
> [English summary below](#english)

![かんたん: 負けた理由と分かれ目、AIならどうしたか](docs/easy.png)

**かんたん** — 負けた理由と、勝率が大きく下がった分かれ目を最大3つ。③では、AIが同じ手札から打ち直すと40回中10回勝ち、実際の打ち方の後は0回でした。

![くわしく: 1手ごとの評価と、AIが打ち直した結果](docs/detail.png)

**くわしく** — 1手ごとの評価と、AIが打ち直した手順。勝った戦いでも、4ターン目の打ち方で残りHPに10の差が出ていたことが分かります。

写真では [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire)(右上の「リプレイビューア」)も一緒に入れています。**なくても動きます。**

## できること

ふつうに遊ぶだけです。ランが終わると、最初の画面の右上「ふり返り」から見られます。

- **かんたん**: ひとことの結論、分かれ目(最大3つ)、AIならどうしたか、次に試すこと
- **くわしく**: 階ごとの勝率、1手ごとの評価、手札・山札・捨て札、地図(赤=通った道、青=AIのおすすめ)
- **AIが打ち直すなら**: 全部のターンを「AIが同じ手札から打ち直したら」と40回ずつ比べます。**赤い所は、打ち直すと結果が良くなった手だけ**です。AIでも勝てなかった戦いは「道の問題」「仕方なかった」と書きます
- 遊んでいる間は記録するだけです。**操作はしません。AIの意見も画面に出しません**

文章は、記録の数字を決まった文にはめて作っています(文章を作るAIは使っていません)。

## 入れ方

**`install.bat` を1回押すだけです。** 勝率を出すAI([AI Coach](https://github.com/jkomiyama/sts2_coaching)、jkomiyama さん作)もまとめて入ります。

1. [Releases](../../releases) から、どちらか1つをダウンロードして、全部展開します

   | ファイル | 中身 |
   |---|---|
   | `ReviewSpire-x.x.x.zip` | ふり返りMOD + AI |
   | `ReviewSpire-AllInOne-x.x.x.zip` | ふり返りMOD + AI + [リプレイMOD](https://github.com/kagekage4113-lab/ReplaySpire)(SpireReplay) |

2. ゲームを閉じて `install.bat` をダブルクリックします。**初めての時は約5GBをダウンロードするので、数分〜数十分かかります。** 途中で止まっても、もう一度押せば、終わった所は飛ばして続けます
3. ふつうにゲームを起動して遊びます(MODを読み込むか聞かれたら許可します)

必要な物: Windows、ゲーム v0.115.0、ゲームのあるドライブの空き 7GB。NVIDIAのGPUがあれば使い、無ければCPUで動きます。
もう AI Coach が入っている人は、それをそのまま使います(ダウンロードはありません)。

外す時は `uninstall.bat` です。記録は残ります。AIも消すかどうかを聞きます。

**リプレイMODをワークショップで入れている人は、`AllInOne` ではない方を使ってください。** 両方入れると、リプレイMODが2重に入ります。片方だけでも、別々に入れても、一緒に動きます。

### 両方入れると

- 最初の画面のボタンが「ふり返り・リプレイ」の1つにまとまります
- ふり返りで見ている戦闘を「▶ ターン○から練習」で、同じ引きのままやり直せます

## 勝率の読み方

- **60%** は「ここから先をAIが打つと、100回のうち60回くらい勝てそう」という見立てです。残りの40%には、引き・敵の動き・この先の報酬や道の運が入っています
- 上がり下がりには、**運の分と、自分の選び方の分**が混ざっています。「AIが打ち直すなら」は、同じ手札から比べて、打ち方の分だけを見せます
- **40回中40回** は「試した40通りの引きで全部勝った」という意味で、絶対に勝てるという意味ではありません
- 60%の手を選んで負けても、ほかの手が40%だったなら正解です。勝ち負けより「その場で勝ちやすい方を選べていたか」を見てください

## 知っておいてほしいこと

- **勝率は「ここから先をAIが打ったら、クリアできる見込み」です。** AIの見立てで、いつも正しいわけではありません
- AIの読み込みに1〜2分かかります。その前に打った手は採点されません
- 打ち直しの計算は、ランの後に裏で動きます(数分、CPUの半分まで)。終わる前でも、ふり返りは見られます
- 長いボス戦では、打ち直しの計算をするAIは実力より弱めに出ます
- ゲームや AI Coach が更新されると、動かなくなることがあります

## このMODがPCでしていること

- **遊んだ内容をインターネットに送ることはありません。** 通信するのは `install.bat` を押した時だけで、AIの部品(Python、PyTorch)とモデルを、AI Coach の公式のインストーラーがそれぞれの公開元から取ります。置き場所はゲームのフォルダの `Sts2Coach_AI` です
- 遊んでいる間に書き込むのは `%LOCALAPPDATA%\Sts2CoachReview` だけです(AI Coach は `%LOCALAPPDATA%\Sts2Coach`)(`runs` = 終わったラン、`log` = 遊んでいる時の記録)。**ゲームのセーブは読むだけです**
- ランが終わると、AI Coach と一緒に入った Python で `review/finish.py` を動かし、続けて `review/coach_engine.exe`(打ち直しの計算)を動かします
- 計算が2つ同時に動かないように、`127.0.0.1:47781` を印として使います(外からはつながりません)
- `coach_engine.exe` には発行元の署名がありません。気になる人は、消しても動きます(「AIが打ち直すなら」が出なくなるだけです)。作り方は [engine/BUILD.md](engine/BUILD.md)

設定: `%LOCALAPPDATA%\Sts2CoachReview\review.config.json` の `hide_advice` を `false` にすると、遊んでいる間も AI Coach の意見が出ます。

## ソースから作る

.NET SDK 8 以上と、ゲーム・AI Coach が要ります。

```powershell
dotnet build src\Sts2CoachReview.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2"
```

できた `Sts2CoachReview.dll` と `src/Sts2CoachReview.json`、`review`、`licenses` を `mods\Sts2CoachReview` に入れます。

## 使わせてもらった物

- 勝率を出すAIと、画面を読む仕組み: [jkomiyama/sts2_coaching](https://github.com/jkomiyama/sts2_coaching)(MIT)。zip の `AI_Coach` フォルダに、公式の配布物をそのまま入れています
- 打ち直しの計算と、細かい盤面の書き出し: [tfriedel/spire-mentor](https://github.com/tfriedel/spire-mentor)(MIT)
- 画面の作りと練習: [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire)(MIT)

絵・アイコン・カードの文は、遊んでいる人のゲームからその場で読みます。このリポジトリには入っていません。

ライセンスは MIT です([LICENSE](LICENSE)、[licenses](licenses))。Slay the Spire 2 は Mega Crit の作品です。このMODは非公式で、Mega Crit とは関係ありません。

---

## English

**A post-run review mod for Slay the Spire 2 (v0.115.0, solo). The review text is Japanese only for now, and the game must be set to Japanese.**

After each run it shows why you won or lost: a win-rate graph, up to three turning points, the map with the AI's suggested path, and a move-by-move table. Every turn is also replayed by a search engine from the same hand (40 times each), and only moves that really cost you something are marked red. While you play, it only records: it never clicks and never shows advice.

- **Includes** the unmodified release of [AI Coach (Sts2Coach) 1.1.0](https://github.com/jkomiyama/sts2_coaching) by jkomiyama. On the first install it downloads its runtime and model (about 5 GB); an existing AI Coach is used as it is.
- **Install:** download a zip from [Releases](../../releases), unzip it, close the game and run `install.bat`. The `AllInOne` zip also contains [ReplaySpire](https://github.com/kagekage4113-lab/ReplaySpire); do not use it if you already have the Workshop version.
- **Privacy:** your play data is never sent anywhere. While you play it writes only to `%LOCALAPPDATA%\Sts2CoachReview` and only reads your saves.
- **Credits:** jkomiyama/sts2_coaching (MIT), tfriedel/spire-mentor (MIT), ReplaySpire (MIT). Unofficial; not affiliated with Mega Crit.
