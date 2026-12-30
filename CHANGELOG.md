# 変更の記録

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
