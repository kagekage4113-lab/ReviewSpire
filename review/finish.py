# -*- coding: utf-8 -*-
"""ふり返りMOD: 終わったラン(または途中でやめたラン)の採点をまとめて、ロビーで見る形にする。MODが自動で呼ぶ
  python finish.py --home <Sts2CoachReview> --decisions <Sts2Coachの記録> --saves <ゲームのセーブ> --seed <種> --over 1 --now <今の記録の名前>
- ゲームのセーブは読むだけ(対戦履歴の .run を写す)"""
import argparse, glob, json, pathlib, shutil, sys, time
sys.dont_write_bytecode = True; sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import live                                                                 # noqa: E402

p = argparse.ArgumentParser(); [p.add_argument("--" + k, default="") for k in ("home", "decisions", "saves", "seed", "over", "now")]; a = p.parse_args(); home = pathlib.Path(a.home); runs = home / "runs"; over = a.over == "1"
logs = [d for d in sorted((home / "log").glob("*")) if (d / "watch.jsonl").exists() and a.seed in (d / "watch.jsonl").read_text(encoding="utf-8", errors="replace")]    # 途中でやめて、別の日に続きを遊んだ分も合わせる
W = [x for d in logs for x in live.lines(d / "watch.jsonl")]; E = [x for d in logs for x in live.lines(d / "engine.jsonl")]
Q = [x for f in sorted(glob.glob(str(pathlib.Path(a.decisions) / "decisions-*.jsonl"))) for x in live.lines(f)]
done = {d.name for d in [*runs.glob("*"), *(runs / "_消したラン").glob("*")]}


def history():
    H = [q for q in pathlib.Path(a.saves).glob("**/history/*.run") if q.stem not in done]
    for q in sorted(H, key=lambda q: q.stem, reverse=True)[:40]:
        try:
            if json.loads(q.read_text(encoding="utf-8"))["seed"] == a.seed:
                return q
        except (ValueError, KeyError, OSError):
            pass


H = None
for _ in range(20 if over else 1):
    H = history()
    if H or not over:
        break
    time.sleep(1)
d = live.build(W, E, Q, a.seed, H, runs)
if d and over and a.over == "1":                                            # AIが打ち直す計算は時間がかかるので、別の流れで続ける(終わると盤面の記録を消す)
    import again
    again.start(home)
elif d:
    (d / "engine.jsonl").unlink(missing_ok=True)
print("できました" if d else "記録がありません", d or "", "対戦履歴 " + (H.stem if H else "なし"))
if H:                                                                       # 終わったランだけの古い記録は片づける(今の分と、ほかの途中のランの分は残す)
    fin = {json.loads((r / "src" / "run.json").read_text(encoding="utf-8")).get("seed") for r in runs.glob("[0-9]*") if (r / "src" / "run.json").exists()}
    for q in (home / "log").glob("*"):
        S = {w.get("seed") for w in live.lines(q / "watch.jsonl") if w.get("what") == "run"}
        if q.name != a.now and q.name[:8].isdigit() and S <= fin and time.time() - q.stat().st_mtime > 7 * 86400:
            shutil.rmtree(q, ignore_errors=True)
