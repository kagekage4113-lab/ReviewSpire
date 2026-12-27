# -*- coding: utf-8 -*-
"""1ターンごとに、AIが同じ手札から打ち直したらどうなるかを、高速エンジン(coach_engine)で調べる 2026-12-27
盤面(engine.jsonl)と記録(replay.jsonl)から入力を作り、答えを turns.jsonl に足していく。途中で止めても、続きから始められる"""
import json, os, pathlib, subprocess, sys
HERE = pathlib.Path(__file__).resolve().parent


def lines(p):
    o = []
    if pathlib.Path(p).exists():
        for l in open(p, encoding="utf-8"):
            try:
                o.append(json.loads(l))
            except ValueError:
                pass
    return o


def rows(d):
    """ターンの初めと終わりの盤面の組。戦闘が終わったターンは、終わりの盤面が無い"""
    d = pathlib.Path(d); E = {}; A = {}; o = []
    for r in lines(d / "replay.jsonl"):
        if r["kind"] == "Combat":
            A[(r["run"], r["serial"])] = r
    for e in lines(d / "engine.jsonl"):
        E.setdefault((int(e["floor"]), int(e["turn"])), []).append(e)
    for (f, t), L in sorted(E.items()):
        pick = [A.get((e["run"], e["serial"]), {}).get("pick") for e in L]; end = L[-1]["state"] if pick[-1] == "ターン終了" or (f, t + 1) in E else None
        o.append(dict(floor=f, turn=t, start=L[0]["state"], end=end))
    return o


def names(d):
    """札・ポーションの番号 → 名前(このランの盤面に出てきた物)"""
    C = {}
    for e in lines(pathlib.Path(d) / "engine.jsonl"):
        for k in ("hand", "draw_pile", "discard_pile", "exhaust_pile"):
            v = e["state"].get(k) or []
            for c in v if isinstance(v, list) else v.get("cards") or []:
                if isinstance(c, dict) and c.get("id") and c.get("name"):
                    C.setdefault(c["id"], c["name"].rstrip("+"))
    for q in (pathlib.Path(d) / "names.json", pathlib.Path(d).parent.parent / "names.json"):   # ゲームの札の名前の一覧(MODが書く)
        if q.exists():
            for k, v in json.loads(q.read_text(encoding="utf-8")).items():
                C.setdefault(k, v)
    return C


def words(line, st, C):
    """エンジンの手 → 日本語。同じ手札から選んだ札は、前の手に( )で付ける"""
    C = {**C, **{k + "_CARD": v for k, v in C.items()}}; o = []; foe = [e for e in st["enemies"]]; many = sum(e["is_alive"] for e in foe) > 1; P = [p for p in st.get("potions") or []]
    for x in line:
        q = x.split("|")
        if q[0] in ("PLAY", "POTION"):
            t = int(q[3]); at = f" → #{t} {foe[t - 1]['name']}" if many and 0 < t <= len(foe) else ""
            if q[0] == "PLAY":
                o.append(C.get(q[1], q[1]) + q[2] + at)
            else:
                k = int(q[1]); o.append((P[k].get("name") if k < len(P) and P[k].get("name") else "ポーション") + "を使う" + at)
        elif q[0] == "PICK" and o:
            o[-1] += f"({C.get(q[1], q[1])}{q[2]})"
    return o


def verdict(x, mine=""):
    """bad = 打ち方で差が出た / good = AIに負けない / even / end(戦闘が終わったターン)。mine = 自分の手順(薬を使ったか)"""
    a, y, n = x["ai"], x["you"], x["n"]
    if not y:
        return "end"
    w = (y["win"] - a["win"]) / n; h = x["diff"] if abs(x["diff"]) >= 3 and abs(x["diff"]) > 2.5 * x["se"] else 0
    if h < 0 and w > -.2 and x["diff"] > -8 and sum("を使う" in q for q in x["words"]) > mine.count("を使う"):
        h = 0                                                               # 薬を使った分だけHPが多いのは、ミスに数えない(薬は残る)
    return "bad" if w <= -.2 or (h < 0 and w < .1) else "good" if w >= .2 or (h > 0 and w > -.1) else "even"


def run(d, exe, sims=200, lucks=40, threads=0, only=None, tell=lambda n, m: None):
    """全ターンを調べて、差が出たターンだけ4倍深く調べ直す(軽い計算の早とちりを消す)"""
    n = scan(d, exe, sims, lucks, threads, only, tell); L = {(x["floor"], x["turn"]): x for x in lines(pathlib.Path(d) / "turns.jsonl")}; M = {}
    for r in lines(pathlib.Path(d) / "replay.jsonl"):
        if r["kind"] == "Combat":
            M[r["floor"], r["turn"]] = M.get((r["floor"], r["turn"]), "") + " " + (r["pick"] or "")
    deep = {k for k, x in L.items() if "err" not in x and not x.get("deep") and verdict(x, M.get(k, "")) == "bad"}
    return n + (scan(d, exe, sims * 4, lucks, threads, None, tell, deep) if deep else 0)


def scan(d, exe, sims, lucks, threads, only, tell, deep=None):
    d = pathlib.Path(d); done = {(x["floor"], x["turn"]) for x in lines(d / "turns.jsonl")}; R = [r for r in rows(d) if ((r["floor"], r["turn"]) in deep if deep else (r["floor"], r["turn"]) not in done) and (only is None or r["floor"] in only)]
    if not R:
        return 0
    R.sort(key=lambda r: (-r["floor"], r["turn"])); C = names(d); S = {(r["floor"], r["turn"]): r["start"] for r in R}; tmp = d / "turns.in.jsonl"      # 負けた戦闘から先に
    tmp.write_text("".join(json.dumps(r, ensure_ascii=False) + "\n" for r in R), encoding="utf-8")
    (d / "turns.jsonl").write_text("".join(json.dumps(x, ensure_ascii=False) + "\n" for x in lines(d / "turns.jsonl")), encoding="utf-8")      # 途中で止まった時の、書きかけの行を消す
    kw = dict(creationflags=0x08000000 | 0x00004000) if os.name == "nt" else {}                                         # 窓を出さない・ゲームのじゃまをしない
    p = subprocess.Popen([str(exe), str(tmp), str(sims), str(lucks), str(threads or max(1, (os.cpu_count() or 2) // 2))], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, encoding="utf-8", **kw); n = 0
    with open(d / "turns.jsonl", "a", encoding="utf-8") as g:
        for l in p.stdout:
            x = json.loads(l); x["words"] = words(x.pop("line"), S[(x["floor"], x["turn"])], C) if "line" in x else []
            if deep:
                x["deep"] = 1
            g.write(json.dumps(x, ensure_ascii=False) + "\n"); g.flush(); n += 1; tell(n, len(R))
    p.wait(); return n


if __name__ == "__main__":
    print(run(sys.argv[1], sys.argv[2], *(int(x) for x in sys.argv[3:5]), only={int(x) for x in sys.argv[5].split(",")} if len(sys.argv) > 5 else None))
