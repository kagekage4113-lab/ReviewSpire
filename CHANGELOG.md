# 変更の記録

## 1.4.0 (2027-01-02)
- **AIとの見比べ表**: ふり返りの「くわしく」で、その戦闘を「AIが1ターン目から打っていたら」どうなったかを見られるようにした。「このランの表を作る」を押すと、1ラン分をまとめて裏で作る。結果とHPの移り変わりが右に出て、「くわしく」でターンごとのHP・敵のHP・ポーション・パワー・使った札の順番を並べる。終わったばかりのランの分は自動で作る(リプレイMOD 1.2.0 以降が要る)
- 練習の窓でも、記録とAIを並べて比べられる(両方が2ターン目まで進むと出る)
- 直した: AIに打たせると「記録の観戦」がAIの手に変わってしまっていた。元の記録は、いつでもそのまま流せる
- 直した: もう過ぎたターンを「まで」に選ぶと、1ターン余分に進んでいた。行き先は「○ターン目の始まりまで」に変え、過ぎたターンなら最初に戻ってから進む
- 観戦の速さを覚える。「次 ▶」は、その先をまだ打っていなければ、AIがこのターンを打って進める
- AllInOne のリプレイMODを 1.2.0 にした
- New: **Compare with the AI**. In Details you can see how the fight would have gone if the AI had played it from turn 1. "Make the tables" makes them for the whole run in the background: the result and the HP over time at the right, and turn by turn HP, enemy HP, potions, powers and the cards played in order under Details. For a run you have just finished they are made automatically (needs ReplaySpire 1.2.0 or later)
- New: the practice window can also show the recording and the AI side by side
- Fixed: after the AI had played, "Watch replay" showed the AI's moves instead of yours. Your original recording is now always kept
- Fixed: choosing a turn that had already passed went one turn too far. The choices now read "To the start of turn N", and start over from turn 1 if that turn has passed
- The watch speed is remembered. If nothing has been played beyond this turn, "Next ▶" lets the AI play the turn
- AllInOne: ReplaySpire 1.2.0

## 1.3.1 (2027-01-02)
- 2層より先へ進んだランで、ふり返りの地図の「1層」「2層」に、1つ先の層の地図・ボス・道が出ることがあるのを直した。前に採点したランも、次にゲームを起動した時に自動で直る([#3](https://github.com/kagekage4113-lab/ReviewSpire/issues/3)、原因の調べと報告: yysaki さん)
- Fixed: in runs that went past act 1, the review could show the next act's map, boss and path for an earlier act. Runs you already have are fixed the next time you start the game (#3, found and reported by yysaki)

## 1.3.0 (2027-01-02)
- **AIの観戦**: 練習の窓で、AIが代わりに打つのを見られるようにした。1手ずつ・○ターン目まで・最後まで、速さは等倍・2倍・超高速。いつでも止めて、そこから自分で打てる。「くわしく」の「AIが打つ」にチェックを入れて練習を始めると、すぐにAIが打ち始める。シャッフルでも使える
- **記録の観戦**: 自分が打った手も、同じように1手ずつ・○ターン目まで流して見られるようにした(リプレイMOD 1.1.0 以降が要る)
- 練習の窓の中で、前のターン・次のターン・戦闘の最初へ移れるようにした(同じく 1.1.0 以降)
- AllInOne のリプレイMODを 1.1.0 にした
- New: **Watch the AI**. In the practice window the AI can play for you: one move, through a turn you choose, or to the end, at ×1, ×2 or instant speed. Stop it at any time and play on yourself. Tick "AI plays" in Details to have it start right away. Works with shuffled practice too
- New: **Watch replay**. Play back your own recorded moves the same way (needs ReplaySpire 1.1.0 or later)
- New: go to the previous turn, the next turn or the start of the fight without leaving the practice window (also needs 1.1.0)
- AllInOne: ReplaySpire 1.1.0

## 1.2.0 (2026-12-31)
- **過去のラン**: このMODを入れる前のランや、MODなしのセーブで遊んだランも、ゲームの対戦履歴から採点できるようにした(ふり返りの右上「過去のラン」)。見られるのは、階ごとの勝率・カード報酬・道。1手ごとの採点はできない。一覧をドラッグすると、まとめて採点できる
- AllInOne のリプレイMODを 1.0.5 にした(記録がたくさんあると、リプレイビューアを開いた時にゲームが固まることがあったのを直した)
- New: **Past Runs** (top right of the review). Rate runs you played before installing this mod, or on your non-modded save, from the game's run history: win rate by floor, card rewards and paths, but not each move. Drag over the list to rate several at once
- AllInOne: ReplaySpire 1.0.5 (the game no longer freezes when you open the Replay Viewer with many recordings)

## 1.1.2 (2026-12-30)
- 縦置きのモニターや、1920×1080 より小さい画面などで、ふり返りが画面の一部にしか出ないことがあるのを直した([#2](https://github.com/kagekage4113-lab/ReviewSpire/issues/2)、報告: minsleep さん)
- ふり返りから、引く順番を変えた練習も始められるようにした(「▶ シャッフル」。1ターン目から)
- AllInOne のリプレイMODを 1.0.4 にした(ビューアが画面いっぱいに出る。「閉じる」を右上に)
- Fixed: on some PCs, such as ones with a vertical monitor or a small screen, the review was cut to part of the screen (#2, reported by minsleep)
- New: "Shuffled" starts the same fight from turn 1 with different draws, right from the review

## 1.1.1 (2026-12-30)
- 日本などの時差がある地域で、「▶ ターン○から練習」のボタンが出なかったのを直した([#1](https://github.com/kagekage4113-lab/ReviewSpire/issues/1)、報告: setohima さん)
- AllInOne のリプレイMODを 1.0.3 にした
- 説明に、ゲームのベータ版(public-beta)が要ることを書いた
- Fixed: the "Practice from turn N" button did not appear in time zones ahead of UTC, such as Japan (#1, reported by setohima)

## 1.1.0 (2026-12-28)
- 英語に対応。ゲームの表示言語が日本語なら日本語、それ以外なら英語で出る(前に遊んだランも切り替わる)
- 日本語以外の表示で遊んだランも採点できる
- インストーラーの文も、Windows の言語に合わせて日本語か英語で出る
- English support: the review follows the language of the game (Japanese, or English for every other language), and runs played in any language can be reviewed

## 1.0.6 (2026-12-27)
最初の公開版。
- ランが終わると自動で採点し、最初の画面の「ふり返り」から見られる(かんたん / くわしく)
- 全部のターンを「AIが同じ手札から打ち直したら」と比べ、本当に差が出た手だけを赤くする
- リプレイMOD(SpireReplay)と一緒に入れると、ボタンが1つにまとまり、ふり返りのターンから練習を始められる
