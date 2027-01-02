# -*- coding: utf-8 -*-
"""なぞり直した記録(out_replay/<番号>/replay.jsonl)から、勝率の折れ線とターンごとの盤面を見る画面のデータ view.json を作る 2026-12-26
  python view_replay.py <out_replay/番号 のフォルダ>
- 数字は全部AIが出した物。文章は、数字と記録から決まった形で組み立てる(感想は書かない)"""
import json, os, pathlib, re, sys
import lang
from lang import E, FX
HERE = pathlib.Path(__file__).resolve().parent
CH = {"IRONCLAD": "アイアンクラッド", "SILENT": "サイレント", "DEFECT": "ディフェクト", "REGENT": "リージェント", "NECROBINDER": "ネクロバインダー", "FOOL": "フール"}
CHE = {"IRONCLAD": "Ironclad", "SILENT": "Silent", "DEFECT": "Defect", "REGENT": "Regent", "NECROBINDER": "Necrobinder"}
ROOM = {"monster": "敵", "elite": "エリート", "boss": "ボス", "shop": "店", "event": "イベント", "treasure": "宝箱", "rest_site": "休憩所"}
KIND = {"Map": "道", "Event": "イベント", "Shop": "店", "Rest": "休憩所", "Treasure": "宝箱", "Reward": "報酬", "CardReward": "カード報酬", "CardSelect": "札を選ぶ", "Combat": "戦闘"}
short = lambda s: (s or "").split(".")[-1]


def lines(p):
    return [json.loads(l) for l in open(p, encoding="utf-8") if l.strip()] if pathlib.Path(p).exists() else []


def slim(s):
    """画面に出す分だけ"""
    r, p = s.get("run") or {}, s.get("player") or {}
    o = dict(hp=p.get("hp", r.get("hp")), max=p.get("max_hp", r.get("max_hp")), gold=r.get("gold"), potions=r.get("potions") or [])
    if s.get("in_combat") and s.get("enemies") is not None:
        T = {}
        for c in r.get("deck_detail") or []:
            T[c["title"]] = c["type"]
        pw = lambda x: [[q["title"], q["amount"]] for q in x.get("powers") or []]
        o.update(block=p.get("block", 0), powers=pw(p), energy=s.get("energy"), hand=[[c["title"], c["cost"], T.get(c["title"].rstrip("+"), T.get(c["title"], ""))] for c in s.get("hand") or []],
                 foes=[dict(name=e["name"], hp=e["hp"], max=e["max_hp"], block=e.get("block", 0), powers=pw(e), intents=e.get("intents") or []) for e in s["enemies"]],
                 allies=s.get("allies") or [], piles=[s.get("draw_n"), s.get("discard_n"), s.get("exhaust_n")])
    return o


same = lambda m: re.sub(r"#\d+ ", "", m)                                  # 敵の番号は、倒すとずれる


def mark(r, rest):
    """AIと比べる。rest = 同じターンでこの後に打った手"""
    if not r.get("ask") or not r["options"]:
        return None, None
    o = r["options"]; me = next((x["prob"] for x in o if x["move"] == r["pick"]), 0.0)
    if o[0]["move"] == r["pick"] or me >= .3:
        return me, "same"
    if r["kind"] == "Combat" and same(o[0]["move"]) in [same(x["pick"]) for x in rest]:
        return me, "order"                                                 # AIの手も同じターンのうちに打っている = 順番だけの違い
    if r["kind"] in ("Reward", "Treasure"):
        return me, "order"                                                 # 報酬を拾う順番
    return me, ("no" if me < .01 or (me < .05 and o[0]["prob"] >= .6) else "rare")


def effect(a, b):
    """手の前(a)と後(b)の盤面の差。b が無い = その手で戦闘が終わった"""
    o = []
    if not a.get("foes") and a.get("foes") != []:
        return o
    if b is None or b.get("foes") is None:
        return [["kill", "・".join(dict.fromkeys(e["name"] for e in a["foes"])) + "を倒した"]]
    left = list(b["foes"])
    for e in a["foes"]:
        k = next((i for i, x in enumerate(left) if x["name"] == e["name"] and x["max"] == e["max"] and x["hp"] <= e["hp"]), None)
        x = left.pop(k) if k is not None else None; dmg = e["hp"] - (x["hp"] if x else 0); blk = e["block"] - x["block"] if x else 0
        who = e["name"] if len(a["foes"]) > 1 else ""
        if x is None:
            o.append(["kill", e["name"] + "を倒した"])
        elif dmg > 0 or blk > 0:
            o.append(["dmg", (who + "に " if who else "") + f"{dmg}ダメージ" + (f"(ブロック{blk})" if blk > 0 else "")])
        if x:
            o += [["foe", f"{q[0]} {q[1]:+d}" + (f"({who})" if who else "")] for q in diff(e["powers"], x["powers"])]
    o += [["foe", x["name"] + "が出てきた"] for x in left]
    if b["hp"] != a["hp"]:
        o.append(["hurt" if b["hp"] < a["hp"] else "me", f"自分のHP {b['hp'] - a['hp']:+d}"])
    if b["block"] > a["block"]:
        o.append(["me", f"ブロック +{b['block'] - a['block']}"])
    for x, y in zip(a["allies"], b["allies"]):
        if x["name"] == y["name"] and x["hp"] != y["hp"]:
            o.append(["me", f"{x['name']}のHP {y['hp'] - x['hp']:+d}"])
    return o + [["me", f"{q[0]} {q[1]:+d}"] for q in diff(a["powers"], b["powers"]) if q[1] > 0]


def diff(p, q):
    A, B = {}, {}
    for x, y in ((p, A), (q, B)):
        for t, n in x:
            y[t] = y.get(t, 0) + (n or 0)
    return [[t, B.get(t, 0) - A.get(t, 0)] for t in dict.fromkeys([*B, *A]) if B.get(t, 0) != A.get(t, 0)]


def turns(M, alive):
    """戦闘の手を、ターンごとにまとめる"""
    C = [i for i, m in enumerate(M) if m["t"]]; T = []
    for n, i in enumerate(C):
        m = M[i]; nx = M[C[n + 1]] if n + 1 < len(C) else None
        if not T or T[-1]["t"] != m["t"]:
            T.append(dict(t=m["t"], s=m["s"], moves=[], enemy=[], after=None, hpp=None if m["hp"] is None else max(0, round(m["hp"] * m["s"]["max"]))))   # AIの出す値は最大HPに対する割合
        end = m["pick"] == "ターン終了"
        if end:
            T[-1]["enemy"] = [[e["name"], e["intents"]] for e in m["s"].get("foes") or []]; T[-1]["block"] = m["s"].get("block", 0); T[-1]["after"] = nx["s"]["hp"] if nx else (None if alive else 0)
        else:
            T[-1]["moves"].append(dict(pick=m["pick"], me=m["me"], mk=m["mk"], ai=m["ai"][:3], win=m["win"], hpp=m["hp"], ej=m["ej"], fx=[] if m["k"] == "CardSelect" else effect(m["s"], nx["s"]) if nx else effect(m["s"], None) if alive else []))
        if end and m["mk"] in ("no", "rare"):
            T[-1]["moves"].append(dict(pick="ターン終了", me=m["me"], mk=m["mk"], ai=m["ai"][:3], win=m["win"], hpp=m["hp"], ej=m["ej"], fx=[]))
    for k, t in enumerate(T):
        a = sum(e["hp"] for e in t["s"].get("foes") or []); same = lambda e, x: e["name"] == x["name"] and e["max"] == x["max"]
        if k + 1 < len(T):
            b = T[k + 1]["s"]["foes"]; left = list(b); d = 0
            for e in t["s"]["foes"]:
                j = next((i for i, x in enumerate(left) if same(e, x)), None); x = left.pop(j) if j is not None else None; d += max(0, e["hp"] - (x["hp"] if x else 0))
            t["dealt"] = d
        else:
            t["dealt"] = a if alive else None
        t["took"] = max(0, t["s"]["hp"] - t["after"]) if t["after"] is not None else 0
    return T


QUIET = re.compile(r"^(次へ|立ち去る|決定|ショップを出る|宝箱を開ける|\d+ゴールド|デッキにカードを追加|報酬をスキップ)$")


def squash(sub):
    """「ストライク ×4を削除・ストライク ×3を削除…」のように同じ札を続けて選んだ分を「ストライクを4枚削除」にまとめる"""
    n = {}
    for x in sub:
        m = re.match(r"^(.+?)(?: ×\d+)?(を(?:削除|選ぶ|アップグレード|変化|エンチャント).*)$", x); k = (m[1], m[2]) if m else (x, ""); n[k] = n.get(k, 0) + 1
    return [a + (f"を{c}枚{b[1:]}" if c > 1 and b else b) for (a, b), c in n.items()]


def steps(X, before):
    """戦闘の外で、どの選択が勝率を何点動かしたか。同じ種類の画面どうしを比べる。[言葉, 前, 後, AIと違うか, AIの手]"""
    A = [i for i, r in enumerate(X) if r["kind"] not in ("Combat", "CardSelect", "CardReward") and r.get("win") is not None and not (r["kind"] == "CardSelect")]
    last = max((i for i, r in enumerate(X) if r["kind"] == "Combat"), default=-1); A = [i for i in A if i > last]; o = []
    if not A:
        return o
    if last < 0 and before is not None and X[A[0]]["kind"] != "Map":
        o.append(["ここに着いた", before, X[A[0]]["win"], False, "", "", [], None])
    for a, b in zip(A, A[1:]):
        m = X[a]
        if m["pick"] in ("立ち去る", "次へ", "ショップを出る") and o:              # 画面が変わるだけの分は、前の選択に含める
            o[-1][2] = X[b]["win"]; continue
        if m["pick"] == "宝箱を開ける" and o and len(o) == 1:
            o[-1][0] = "宝箱に着いて開けた"; o[-1][2] = X[b]["win"]; continue
        sub = [x["pick"] for x in X[a + 1:b] if x["kind"] in ("CardSelect", "CardReward") and x["pick"] not in ("決定", "スキップ")]; name = m["pick"]
        if "キャンセル" in sub:
            continue
        if sub and all(x.endswith("をアップグレード") for x in sub):
            sub = sub[-1:]
        if sub:
            sub = squash(sub); name = "・".join(sub) if QUIET.match(name) or name.startswith("カード削除") else f"{name}({'・'.join(sub)})"
        elif QUIET.match(name) and abs(X[b]["win"] - m["win"]) < .02:
            continue
        me = next((x["prob"] for x in m["options"] if x["move"] == m["pick"]), 0); top = m["options"][0]["move"] if m["options"] else ""; sel = next((x for x in X[a + 1:b] if x["kind"] in ("CardSelect", "CardReward") and x["options"] and x["options"][0]["move"] != x["pick"] and next((y["prob"] for y in x["options"] if y["move"] == x["pick"]), 0) < .05), None)
        diff = m["kind"] not in ("Reward", "Treasure") and me < .05 and top != m["pick"]
        o.append([name, m["win"], X[b]["win"], bool(diff or sel), top if diff else sel["options"][0]["move"] if sel else "", "", choices(m), me])
    return o


def data(d):
    d = pathlib.Path(d); R = lines(d / "replay.jsonl"); run = json.loads((d / "src" / "run.json").read_text(encoding="utf-8")); H = [m for a in run["map_point_history"] for m in a]
    home = d.resolve().parent.parent; lang.use(lang.current(home)); NM = {}; AT = {}                  # 記録の言語 → 画面の言語。AT = 階ごとの記録の言語
    for i, r in enumerate(R):
        a = r.get("lang") or "jpn"; NM[a] = NM.get(a) or lang.Names(home, a, lang.LANG); R[i] = NM[a].record(r); AT[r["floor"]] = NM[a]
    F = []; PILE = piles(d); IDS, POW = {}, {}                                               # 札・効果の名前 → 番号(ゲームの画像を出すため)
    for r in R:
        if r["kind"] != "deck":
            for c in (r["state"].get("run") or {}).get("deck_detail") or []:
                IDS[c["title"].rstrip("+")] = c["id"]
            for x in [r["state"].get("player") or {}, *(r["state"].get("enemies") or [])]:
                POW.update({q["title"]: q["id"] for q in x.get("powers") or []})
    for i, h in enumerate(H):
        s = h["player_stats"][0]; rooms = [r["room_type"] for r in h["rooms"]]; q = h["map_point_type"] == "unknown"
        prev_win = F[-1]["win"] if F else None; X = [r for r in R if r["floor"] == i + 1 and r["kind"] != "deck"]; deck = next((r for r in R if r["floor"] == i + 1 and r["kind"] == "deck"), None); M = []; turn = 0; J = {(j["floor"], j["step"]): j for j in lines(d / "judge.jsonl") if "err" not in j}   # 高速エンジンの採点(あれば)
        for k, r in enumerate(X):
            turn = r["turn"] or turn; me, mk = mark(r, [x for x in X[k + 1:] if x["turn"] == r["turn"]])
            M.append(dict(k=r["kind"], kj=KIND.get(r["kind"], r["kind"]), t=turn if r["kind"] in ("Combat", "CardSelect") and any(x["kind"] == "Combat" for x in X[k:]) else 0, pick=r["pick"], me=me, mk=mk, win=r.get("win"), hp=r.get("hp") if r["kind"] == "Combat" else None,
                          ej=(lambda j: dict(n=j["n"], y=[round(j["you"]["hp"], 1), j["you"]["win"]], a=[round(j["ai"]["hp"], 1), j["ai"]["win"]], d=round(j["diff"], 1), se=round(j["se"], 2)) if j else None)(J.get((i + 1, r.get("step")))),
                          ai=[[o["move"], o["prob"]] for o in r["options"][:5]], s=slim(r["state"])))
        judge_marks(M); bars = [[m["t"], round(r["win"], 4), None if r.get("hp") is None else max(0, round(r["hp"] * r["state"]["player"]["max_hp"])), m["pick"], r["state"]["player"]["hp"], m["mk"] == "no"] for m, r in zip(M, X) if m["k"] == "Combat" and r.get("win") is not None]
        alt = []
        for q2 in [r for r in R if r["kind"] == "deck"]:                    # ボスの報酬は、次の層の地図で聞いているので、取った階に付け直す
            for o in [o for o in q2["offers"] if o["floor"] == i + 1]:
                w = [[q2["names"].get(c, c), q2["win"].get("base") if c == o["took"] else q2["win"].get(f"alt:{o['floor']}:{c}"), c == o["took"]] for c in o["cards"]] + [["取らない", q2["win"].get("base") if not o["took"] else q2["win"].get(f"alt:{o['floor']}:SKIP"), not o["took"]]]
                alt.append(sorted([x for x in w if x[1] is not None], key=lambda x: -x[1]))
        one = sorted([[deck["names"].get(k[1:], k[1:]), round(v - deck["win"]["base"], 4)] for k, v in deck["win"].items() if k[0] == "-"], key=lambda x: x[1]) if deck and "base" in deck["win"] else []   # 1枚抜いたら勝率がどう動くか
        ms = [m for m in M if m["k"] == "Map" and m["win"] is not None]; last = [m for m in M if m["win"] is not None]
        name = short(next((r.get("model_id") for r in h["rooms"] if r.get("model_id")), "")); foe = next((m["s"]["foes"] for m in M if m["s"].get("foes")), [])
        alive = s["current_hp"] > 0; last_c = max((k for k, m in enumerate(M) if m["k"] == "Combat"), default=-1); w1 = next((m for m in M[last_c + 1:] if m["win"] is not None), None) if last_c >= 0 else None
        F.append(dict(n=i + 1, room=ROOM.get(rooms[0], rooms[0]) if h["map_point_type"] != "ancient" else "はじまり", q=q, foe="・".join(dict.fromkeys(e["name"] for e in foe)), hp0=M[0]["s"]["hp"] if M else None, hp=s["current_hp"], max=s["max_hp"],
                      win=(ms[-1]["win"] if ms else None), first=last[0]["win"] if last else None, moves=M, bars=bars, steps=steps(X, prev_win), alt=alt, one=[x for x in one if abs(x[1]) >= .02], turns=turns(M, alive), kit=kit(X), mt=h["map_point_type"], enc=next((r.get("model_id") for r in h["rooms"] if r.get("model_id")), ""), table=table(M, (w1["win"], w1["s"]["hp"], True) if w1 else (1.0 if alive and run["win"] else 0.0 if not alive else None, s["current_hp"], alive), IDS), fight=dict(hp=w1["s"]["hp"], win=w1["win"]) if w1 else dict(hp=0, win=0.0) if last_c >= 0 and not alive else None))
    ENG = retry(d)
    for f in F:
        for t in f["turns"]:
            q = PILE.get((f["n"], t["t"])); n = AT.get(f["n"]); t["pile"] = [sorted([[n(c[0]), *c[1:]] for c in p], key=lambda c: (KEEP.get(c[3], 5), c[0], c[1])) for p in q] if q and n and n.d else q
        for t in f["table"]:
            t["eng"] = e = ENG.get((f["n"], t["t"]))
            if e:
                import lines as again
                e["line"] = [AT[f["n"]].line(w) for w in e["line"]] if f["n"] in AT else e["line"]
                e["v"] = again.verdict(e.pop("x"), " ".join(r["p"] for r in t["rows"]))
    for i, f in enumerate(F):
        if f["win"] is None:
            f["win"] = (1.0 if run["win"] else (f["moves"][-1]["win"] if f["moves"] else None) or F[i - 1]["win"] if run.get("unfinished") else 0.0) if i == len(F) - 1 else (F[i + 1]["first"] if F[i + 1]["first"] is not None else F[i - 1]["win"])
    IF, AL, L = {}, {}, {}
    for x in [x for p in d.glob("if/w*/results.jsonl") for x in lines(p)]:
        if x["outcome"] in ("passed", "win", "death"):
            IF.setdefault(int(x["tag"].split("_")[0][1:]), []).append([x["outcome"] != "death", x["floor"], x["hp"], x["max_hp"]])
    for x in [x for p in d.glob("alt/w*/results.jsonl") for x in lines(p)]:
        if x["outcome"] in ("reached", "win", "death", "passed"):
            AL[x["tag"]] = dict(hp=x["hp"], win=0.0 if x["outcome"] == "death" else max(0, x["win_estimate"]))
    for x in [x for p in d.glob("alt/w*/if_log.jsonl") for x in lines(p)]:
        if x["by"] == "ai":
            L.setdefault(x["tag"], []).append(x)
    for t, a in AL.items():                                                 # AIが実際に打った手(そのターンの分)と、その後のHP
        n, k = t[1:].split("_"); X = L.get(t, [])
        if t[0] == "t":
            a["moves"] = [x["pick"] for x in X if x["floor"] == int(n) and (x["turn"] == int(k) or (x["turn"] == 0 and x["kind"] == "CardSelect")) and x["pick"] != "ターン終了"]
            a["next"] = next((x["my_hp"] for x in X if x["floor"] == int(n) and (x["turn"] > int(k) or x["kind"] == "Reward")), a["hp"])
        else:
            a["moves"] = [x["pick"] for x in X if x["kind"] == k and x["ask"]][:6]
    c = run["players"][0]; cards = [short(x["id"]) for x in c.get("deck") or []]
    names = next((r["state"]["run"]["relics"] for r in reversed(R) if r["kind"] != "deck" and (r["state"].get("run") or {}).get("relics")), []); rel = [[short(x["id"]), x.get("floor_added_to_deck") or 1] for x in c.get("relics") or []]
    D = dict(maps=maps(d, R, run), cid=short(c["character"]), pow=POW, relics=[[a, names[k] if len(names) == len(rel) else a, n] for k, (a, n) in enumerate(rel)], ch=(CHE if lang.EN else CH).get(short(c["character"]), short(c["character"]).title()), asc=run["ascension"], dread=run["game_mode"].lower() == "dread", seed=run["seed"], win=run["win"], open=bool(run.get("unfinished")), floors=F, iff=IF, al=AL, has_hp=any(m["hp"] is not None for f in F for m in f["moves"]), n=len(cards))
    try:
        import reasons
        reasons.notes(D, R)
    except Exception as e:                                                  # 文章が作れなくても、画面は出す
        D["auto"] = ""; print("自動の文章は作れませんでした:", repr(e))
    return say(D)


def say(D):
    """手の言葉を、画面の言語にする(日本語なら何もしない)。階の種類(room)は、ビューアが絵と言葉に使うので日本語のまま"""
    for f in D["floors"]:                                                   # nm = 札・ポーションの名前だけ(絵を探すため)
        for t in f["table"]:
            for q in t["rows"]:
                q["nm"] = re.sub(r"(を使う|を捨てる)$", "", same(q["p"]).split(" → ")[0])
    D["lang"] = lang.LANG
    if not lang.EN:
        return D
    D["al"] = {}
    for f in D["floors"]:
        f["foe"] = f["foe"].replace("・", ", ")
        for m in [*f["moves"], *[m for t in f["turns"] for m in t["moves"]]]:
            m.pop("kj", None); m["pick"] = E(m["pick"]); m["ai"] = [[E(a), p] for a, p in m["ai"]]; m["fx"] = [[a, FX(b)] for a, b in m.get("fx") or []]
        for q in f["steps"]:
            q[0], q[4], q[6] = E(q[0]), E(q[4]), [[E(a), p, me] for a, p, me in q[6]]
        for a in f["alt"]:
            for c in a:
                c[0] = E(c[0])
        for b in f["bars"]:
            b[3] = E(b[3])
        for t in f["table"]:
            for q in t["rows"]:
                q.update(p=E(q["p"]), ai=E(q["ai"]), alt=E(q["alt"]) if q.get("alt") else "", sub=[E(x) for x in q["sub"]], fx=[FX(x) for x in q["fx"]])
            if t["eng"]:
                t["eng"]["line"] = [lang.LINE(x) for x in t["eng"]["line"]]
    return D


def choices(m):
    """その場の選択肢と、AIが選ぶ割合。[言葉, 割合, 自分が選んだか]。ポーションを使う・捨てるなど、どの画面でもできる事は除く"""
    if m["kind"] not in ("Event", "Rest", "Shop") or len(m["options"]) < 2:
        return []
    O = [[re.sub(r"^\d+\. ", "", o["move"]), round(o["prob"], 3), o["move"] == m["pick"]] for o in m["options"] if not re.search(r"(を使う|を捨てる)( → .+)?$", o["move"]) or o["move"] == m["pick"]]
    return O[:6] if len(O) > 1 else []


def light(D):
    for f in D["floors"]:
        f["moves"] = [dict(m, s=None) for m in f["moves"] if not m["t"]]
        for t in f["turns"]:
            t["s"] = {k: v for k, v in t["s"].items() if k not in ("gold",)}
    return D


def table(M, end, ids):
    """ロビーの表用。1手を1行にする(札を選んだ分は、その手にまとめる)。w・h は、その手を打った後のAIの評価と、戦闘後HPの見込み"""
    T = []; cur = None; C = [m for m in M if m["t"]]
    for n, m in enumerate(C):
        if m["k"] == "CardSelect":
            if cur is not None:
                if m["pick"] not in ("決定", "スキップ", "キャンセル"):
                    cur["sub"].append(re.sub(r"を選ぶ$", "", m["pick"]))
                if m["mk"] in ("no", "good"):
                    cur["mk"] = cur["mk"] or m["mk"]; cur["ai"] = "・".join([x for x in [cur["ai"], m["ai"][0][0]] if x])
            continue
        if not T or T[-1]["t"] != m["t"]:
            T.append(dict(t=m["t"], w=m["win"], h=hp_of(m), rows=[]))
        nx = next((x for x in C[n + 1:] if x["k"] == "Combat"), None); fin = m["pick"] == "ターン終了"; name = same(m["pick"].split(" → ")[0])
        cur = dict(p=m["pick"], id=ids.get(name.rstrip("+")), end=fin, sub=[], mk=m["mk"] if m["mk"] in ("no", "good") else None, ai=m["ai"][0][0] if m["mk"] in ("no", "good") and m["ai"] else "", ej=m["ej"], sharp=m.get("sharp", False), late=m.get("late", False), same=bool(m["ai"]) and m["ai"][0][0] == m["pick"], alt=m["ai"][0][0] if m["ai"] and m["ai"][0][0] != m["pick"] else "",
                   w=nx["win"] if nx else end[0], h=hp_of(nx) if nx else end[1], fx=[] if fin or (nx is None and not end[2]) else [x[1] for x in effect(m["s"], nx["s"] if nx else None)])
        T[-1]["rows"].append(cur)
        if nx is None and end[2]:                                           # 戦闘が終わると、AIは残りHPを重く見て評価し直す。最後の1手のせいに見えないよう、別の行にする
            cur["w"] = None; T[-1]["rows"].append(dict(p="戦闘終了", id=None, end=False, fin=True, sub=[], mk=None, ai="", ej=None, w=end[0], h=end[1], fx=[f"残りHP {end[1]} で評価し直し"]))
    return T


KEEP = {"Attack": 0, "Skill": 1, "Power": 2, "Status": 3, "Curse": 4}


def pack(cards):
    """同じ札をまとめる。[名前, 番号, 枚数]。並びは種類→名前(山札の本当の順番は出さない)"""
    n = {}
    for name, cid, kind in cards:
        n.setdefault((KEEP.get(kind, 5), name, cid), []).append(1)
    return [[k[1], k[2], len(n[k]), next((t for t, v in KEEP.items() if v == k[0]), "")] for k in sorted(n)]


def piles(d):
    """細かい盤面(engine.jsonl)があれば、ターンの初めの山札・捨て札・廃棄の中身"""
    o = {}; keep = d / "piles.json"; old = d / "view.json"
    if not (d / "engine.jsonl").exists() and not keep.exists() and old.exists():        # 1.0.x の記録は、作った画面の中にだけ残っている
        o = {(f["n"], t["t"]): t["pile"] for f in json.loads(old.read_text(encoding="utf-8"))["floors"] for t in f["turns"] if t.get("pile")}
        keep.write_text(json.dumps([[*k, v] for k, v in o.items()], ensure_ascii=False), encoding="utf-8")
    elif keep.exists():
        o = {(a, b): v for a, b, v in json.loads(keep.read_text(encoding="utf-8"))}
    old = set(o)
    for e in lines(d / "engine.jsonl"):
        k = (e["floor"], e["turn"])
        if k not in o:
            o[k] = [pack([[c["name"] + ("+" if c.get("upgrade_level") and not c["name"].endswith("+") else ""), c["id"], c.get("type", "")] for c in e["state"][p]["cards"]]) for p in ("draw_pile", "discard_pile", "exhaust_pile")]
    if set(o) != old:                                                       # 盤面の記録(大きい)は後で消すので、ここに残しておく
        keep.write_text(json.dumps([[*k, v] for k, v in o.items()], ensure_ascii=False), encoding="utf-8")
    return o


def kit(X):
    """その階の初めの持ち物"""
    r = next((x["state"].get("run") for x in X if (x["state"].get("run") or {}).get("deck_detail")), None)
    return None if r is None else dict(deck=pack([[c["title"], c["id"], c["type"]] for c in r["deck_detail"]]), n=len(r["deck_detail"]), relics=r.get("relics") or [], potions=r.get("potions") or [])


FORM = 2      # view.json の作り方の版。上げると、次にゲームを起動した時に、前のランの view.json も作り直す(Review.cs の Form と同じ数にする)。2 = 地図が次の層の物になるのを直した
NODE = {"Monster": "敵", "Elite": "エリート", "RestSite": "休憩", "Shop": "商人", "Treasure": "宝箱", "Unknown": "不明", "Boss": "ボス", "Ancient": "エンシェント"}


def maps(d, R, run):
    """層ごとの地図と、通った道・AIのおすすめ。地図の形は記録(map)から。無い昔のランは、種から作り直した map.jsonl があればそれを使う"""
    old = {m["act"]: m for m in lines(d / "map.jsonl")}; Q = {r["floor"]: r for r in R if r["kind"] == "Map"}; out = []; f0 = 0
    for ai, act in enumerate(run["map_point_history"]):
        # ボスを倒して次の層に入った直後にも、階の数が進む前に地図が記録されることがある(今いる所 at が無い)。これは次の層の地図なので、次の層の方で使う (#3、yysaki さん)
        rec = [q for n in ([f0] if f0 else []) + list(range(f0 + 1, f0 + len(act) + 1)) if (q := Q.get(n)) and (q.get("map") or {}).get("pts") and (not q["map"].get("at")) == (n == f0)]; pts = rec[-1]["map"]["pts"] if rec else (old.get(ai + 1) or {}).get("pts")
        boss = [b for b in ((rec[-1]["map"].get("boss") if rec else None) or (old.get(ai + 1) or {}).get("boss") or []) if b]   # 地図の上に出ているボス(A10の最後の層は2体)
        if pts:
            P = {(c, r): (t, [tuple(x) for x in ch]) for c, r, t, ch in pts if ch or t == "Boss"}
            top = [k for k in P if P[k][0] == "Boss"]
            if len(boss) == 2 and len(top) == 1:                          # 種から作り直した地図には、2体目の点が無い
                (c, r), = top; P[c, r] = ("Boss", [(c, r + 1)]); P[c, r + 1] = ("Boss", [])
            at = next((k for k in P if k[1] == 0), None) or next((q["map"]["at"] for q in rec if q["map"].get("at")), None); go, best = {}, {}
            if at:
                go[f0 + 1] = list(at)
            for i in range(1, len(act)):
                q = Q.get(f0 + i); at = tuple(q["map"]["at"]) if q and (q.get("map") or {}).get("at") else at
                if not at or at not in P:
                    break
                near = sorted(k for k in P[at][1] if k in P); L = {}
                for O in (near, sorted(k for k in P if k[1] == at[1] + 1)):   # ふつうの道。合わなければ、離れた所へ飛べる時(空飛ぶ靴など)
                    c = len(O); L = {f"{NODE.get(P[k][0], '')} · " + ("一本道" if c <= 1 else f"左から{n + 1}番目" if c > 3 else "左" if n == 0 else "右" if n == c - 1 else "中央"): k for n, k in enumerate(O)}
                    if not q or (q["pick"] in L and all(o["move"] in L for o in q["options"] if " · " in o["move"])):
                        break
                to = L.get(q["pick"]) if q else (near[0] if len(near) == 1 else None)
                if to is None:
                    break
                top = q["options"][0] if q and q["options"] else None
                if top and top["move"] != q["pick"] and top["move"] in L:
                    best[f0 + i] = [*L[top["move"]], round(top["prob"], 2)]
                at = to; go[f0 + i + 1] = list(at)
            out.append(dict(act=ai + 1, theme=short((run.get("acts") or [""] * 9)[ai] if ai < len(run.get("acts") or []) else "").lower(), pts=[[c, r, t, [list(x) for x in ch if x in P]] for (c, r), (t, ch) in P.items()], boss=boss, go=go, ai=best, f0=f0 + 1, f1=f0 + len(act)))
        f0 += len(act)
    return out


def hp_of(m):
    return None if m["hp"] is None else max(0, round(m["hp"] * m["s"]["max"]))


def retry(d):
    """AIが同じ手札から打ち直した結果(turns.jsonl、高速エンジン)。[階, ターン] → 比べた答え"""
    o = {}
    for x in lines(d / "turns.jsonl"):
        if "err" not in x:                                                  # 調べ直した分は後ろにあるので、後の方を使う
            a, y = x["ai"], x["you"]; o[x["floor"], x["turn"]] = dict(n=x["n"], a=[a["win"], round(a["hp"])], y=[y["win"], round(y["hp"])] if y else None, line=x["words"], x=x)
    return o


def judge_marks(M):
    """高速エンジンで結果を確かめた手は、差がはっきり出た物だけを「違う手」にする。順番だけの違いも同じ"""
    C = [m for m in M if m["t"] and m["win"] is not None]; after = {id(a): b for a, b in zip(C, C[1:])}
    for m in M:
        j = m["ej"]
        b = after.get(id(m)); m["sharp"] = bool(not j and m["k"] == "Combat" and m["mk"] in ("no", "rare", "order") and m["ai"] and m["ai"][0][1] >= .9 and b and b["k"] == "Combat" and b["t"] == m["t"] and m["win"] - b["win"] >= .15)
        m["late"] = m["mk"] == "order"                                      # AIの手も、同じターンの後で打っている
        if m["sharp"]:                                                      # 同じターンの中で、打った直後に勝てる見込みが15以上落ちた手。333手をエンジンで確かめた時は1つだけで、一番重いミスだった(残りHPが少ない戦闘は、HPの見込みでは見つからない)
            m["mk"] = "no"; continue
        if not j and m["t"] and m["mk"] in ("no", "rare"):                  # エンジンで確かめていない手は、打った後にAIの評価が落ちた時だけ「違う手」にする
            b = after.get(id(m)); hurt = b and m["hp"] is not None and b["hp"] is not None and (b["hp"] - m["hp"]) * m["s"]["max"] <= -5   # 175手をエンジンで確かめると、残りHPの見込みが5以上落ちた手は58%が本当に悪く、それ以外は9%だった(勝率の落ちは当てにならない)
            m["mk"] = "no" if hurt and m["mk"] == "no" else "even"
        if j:
            real = (abs(j["d"]) >= 1 and abs(j["d"]) > 2 * j["se"]) or abs(j["y"][1] - j["a"][1]) >= max(3, .1 * j["n"])
            m["mk"] = ("no" if real else "even") if m["mk"] in ("no", "rare") else ("no" if real else "order")
            if not real:
                m["ej"] = None
            elif j["y"][1] - j["a"][1] >= max(3, .1 * j["n"]) or (j["d"] > 0 and j["a"][1] - j["y"][1] < max(3, .1 * j["n"])):
                m["mk"] = "good"                                           # AIと違うが、あなたの手の方が結果が良い


def build(d):
    d = pathlib.Path(d); D = light(data(d)); p = d / "view.json"; t = d / f"view.{os.getpid()}.tmp"      # ゲームのロビーのビューア用
    t.write_text(json.dumps(D, ensure_ascii=False, separators=(",", ":")), encoding="utf-8"); t.replace(p); (d / "lang.txt").write_text(f"{D['lang']} {FORM}", encoding="utf-8"); return p


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace"); print(build(sys.argv[1]))
