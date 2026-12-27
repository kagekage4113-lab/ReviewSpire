# -*- coding: utf-8 -*-
"""ふり返りの文章を、決まった形の文に数字をはめて作る(LLMは使わない) 2026-12-27
- 書くのは記録とAIの数字から数えた事実だけ。言い切れない理由は書かない
- 印: [[8.6|8階6ターン目]] = その場面へ飛ぶ / **太字**
view_replay.data() が作った D と、元の記録 R から: D["auto"](まとめの文章)と、各階の steps の最後に一言を足す"""
import re
base = lambda s: s.rstrip("+")
pt = lambda v: f"{round(v * 100):+d}"
pc = lambda v: f"{round(v * 100)}%"
card_of = lambda p: base(re.sub(r"^#\d+ ", "", p.split(" → ")[0]))
sure = lambda v: "ほぼ100%" if v > .99 else f"{round(v * 100)}%"
AT = lambda f: f"[[{f['n']}|{f['n']}階]]"


def drops(D):
    """階ごとの勝率の動き"""
    F = D["floors"]
    return {f["n"]: f["win"] - F[i - 1]["win"] for i, f in enumerate(F) if i and f["win"] is not None and F[i - 1]["win"] is not None}


def held(D, name):
    """その札を持って入った戦闘の階"""
    return [f for f in D["floors"] if f["table"] and f["kit"] and any(base(c[0]) == name for c in f["kit"]["deck"])]


def worth(R, name):
    """その1枚を抜いたら勝率が何点下がるか(持っていた間の平均)と、デッキの中での順番"""
    Q = [r for r in R if r["kind"] == "deck" and "base" in r["win"] and any(base(v) == name and "-" + k in r["win"] for k, v in r["names"].items())]
    if not Q:
        return None
    S = {}
    for r in Q:
        for k, v in r["names"].items():
            if "-" + k in r["win"]:
                S.setdefault(base(v), []).append(r["win"]["base"] - r["win"]["-" + k])
    A = {k: sum(v) / len(v) for k, v in S.items() if len(v) * 2 >= len(Q) or k == name}
    return A[name], sorted(A, key=lambda k: -A[k]).index(name) + 1


def usage(D, name):
    """実際に使えたか: 打った回数・効いていたターン・与えたダメージとブロック・打った時の評価の動き"""
    F = held(D, name); u = dict(fights=len(F), turns=0, plays=0, on=0, dmg=0, blk=0, hand=0, move=[])
    for f in F:
        for t in f["turns"]:
            u["turns"] += 1; u["on"] += any(p[0] == name for p in t["s"].get("powers") or []); u["hand"] += any(base(c[0]) == name for c in t["s"].get("hand") or [])
        for t in f["table"]:
            w = t["w"]
            for r in t["rows"]:
                if not r["end"] and not r.get("fin") and "を使う" not in r["p"] and card_of(r["p"]) == name:
                    u["plays"] += 1; x = " ".join(r["fx"]); u["dmg"] += sum(map(int, re.findall(r"(\d+)ダメージ", x))); u["blk"] += sum(map(int, re.findall(r"ブロック \+(\d+)", x)))
                    if r["w"] is not None and w is not None:
                        u["move"].append(r["w"] - w)
                w = r["w"] if r["w"] is not None else w
    return u


def card_note(D, R, name, rank=True):
    """札の一言。取った時の点は別の欄に出ているので、ここは その後どうだったか"""
    w, u, o = worth(R, name), usage(D, name), []
    if w and abs(w[0]) >= .015:
        o.append(f"抜いたら{pt(-w[0])}" + (f"(デッキで{w[1]}番目に大事)" if rank and w[0] > 0 and w[1] <= 5 else ""))
    if u["fights"]:
        if u["on"]:
            o.append(f"{u['fights']}戦の{u['turns']}ターンのうち{u['on']}ターン効いていた")
        elif u["plays"]:
            o.append(f"{u['fights']}戦で{u['plays']}回打った" + (f"({u['dmg']}ダメージ以上)" if u["dmg"] >= 10 and u["dmg"] >= u["blk"] else f"({u['blk']}ブロック)" if u["blk"] >= 10 else ""))
        else:
            o.append(f"{u['fights']}戦で1回も打っていない")
        if len(u["move"]) >= 5 and abs(sum(u["move"]) / len(u["move"])) >= .01:
            o.append(f"打った時の評価は平均{pt(sum(u['move']) / len(u['move']))}")
    return "・".join(o)


def curse_note(D, R, name):
    """呪いの一言: 何回手札に来て、何回じゃまをしたか"""
    F = held(D, name); w = worth(R, name); o = []
    if w and w[0] <= -.015:
        o.append(f"抜いたら{pt(-w[0])}")
    if not F:
        return "・".join(o)
    T = [(f, t, next((x for x in f["table"] if x["t"] == t["t"]), None)) for f in F for t in f["turns"]]; H = [x for x in T if any(base(c[0]) == name for c in x[1]["s"].get("hand") or [])]
    o.append(f"手札にあったのは{len(T)}ターン中{len(H)}ターン")
    if name == "凡庸":                                                     # 手札にある間、1ターンに3枚までしか打てない
        n = lambda x: sum(not r["end"] and not r.get("fin") and "を使う" not in r["p"] for r in x[2]["rows"]) if x[2] else 0
        if H:
            full = sum(n(x) == 3 for x in H); o[-1] += f"(うち{full}ターンは上限の3枚で止まった)" if full else "(3枚の上限には当たっていない)"
    gone = sum(name in [base(q) for q in r["sub"]] for f in F for t in f["table"] for r in t["rows"])
    if gone:
        o.append(f"選んで片付けたのが{gone}回")
    return "・".join(o)


def first(X, kind):
    return next((r for r in X if r["kind"] == kind and r["options"]), None)


def road(X):
    """道の選び方が、AIとはっきり違った時だけ返す: (自分, AI, AIの割合, その時のゴールド, ポーション)"""
    r = next((r for r in reversed(X) if r["kind"] == "Map" and r["options"]), None)
    if not r or r["options"][0]["prob"] < .9 or r["options"][0]["move"] == r["pick"]:
        return None
    a, b = r["pick"].split(" · ")[0], r["options"][0]["move"].split(" · ")[0]; q = r["state"].get("run") or {}
    return None if a == b else (a, b, r["options"][0]["prob"], q.get("gold") or 0, q.get("potions") or [])


def rest(X):
    r = first(X, "Rest")
    if not r or r["options"][0]["prob"] < .9 or r["options"][0]["move"] == r["pick"]:
        return None
    s = r["state"]["run"] or {}; p = r["state"].get("player") or {}
    return r["pick"], r["options"][0]["move"], r["options"][0]["prob"], p.get("hp", s.get("hp")), p.get("max_hp", s.get("max_hp"))


def culprits(f):
    """戦闘で、残りHPか勝てる見込みを大きく減らした手。[減った分, ターン, 行, エンジンで確かめたか, 文]。大きい順
    エンジンの採点があればそれで決める。無い時は、打った後に残りHPの見込みが5以上落ちた手だけ(それより小さい差は、9割が無関係だった)"""
    o = []; h = f["table"][0]["h"]; w0 = f["table"][0]["w"]
    if any(t.get("eng") for t in f["table"]):                               # AIが打ち直した結果があれば、それだけで決める
        for t in f["table"]:
            e = t.get("eng")
            if e and e["v"] == "bad":
                w = e["a"][0] - e["y"][0]; mine = " → ".join(re.sub(r" → (?!#).*$", "", did(q)) for q in t["rows"] if not q["end"] and not q.get("fin"))
                o.append([w / e["n"] * 100 if w / e["n"] >= .2 else (e["a"][1] - e["y"][1]) * 3, t["t"], dict(turn=True, p=mine, end=False, ai=" → ".join(e["line"]) or "ターン終了"), True,
                          (f"AIが同じ手札から打ち直すと、{e['n']}回中{e['a'][0]}回勝ち。あなたの打ち方の後は{e['y'][0]}回。" if w / e["n"] >= .2 else f"AIが同じ手札から打ち直すと、残りHPが平均{e['a'][1] - e['y'][1]}多かった。") + ("(ポーションを使う手順)" if "を使う" in " ".join(e["line"]) and "を使う" not in mine else "")])
        return sorted(o, key=lambda x: -x[0])
    for t in f["table"]:
        for q in t["rows"]:
            a, h = h, q["h"] if q["h"] is not None else h; v, w0 = w0, q["w"] if q["w"] is not None else w0
            if q["mk"] != "no" or not q["ai"]:
                continue
            if q["ej"]:
                k = -q["ej"]["d"]; w = q["ej"]["a"][1] - q["ej"]["y"][1]
                if k >= 3:
                    o.append([k, t["t"], q, True, f"AIの手なら、残りHPが平均{round(k)}多かった。"])
                elif w >= 4:
                    o.append([w / q["ej"]["n"] * 40, t["t"], q, True, f"AIの手なら、{q['ej']['n']}回のうち{w}回多く勝っていた。"])
            elif q.get("sharp") and v is not None and q["w"] is not None:
                o.append([(v - q["w"]) * 100, t["t"], q, False, f"この手の直後に、勝てる見込みが{pc(v)}→{pc(q['w'])}に落ちた。" + ("AIの手も同じターンの後で打っているので、**順番**の違い。" if q.get("late") else "")])
            elif a is not None and q["h"] is not None and a - q["h"] >= 5:
                o.append([a - q["h"], t["t"], q, False, f"この手の後、残りHPの見込みが{a}→{q['h']}に落ちた(見込みなので、外れることもある)。"])
    return sorted(o, key=lambda x: -x[0])


PLACE = {"不明": "?", "敵": "普通の敵"}
way = lambda x: PLACE.get(x, x)


def twin(X):
    """道の選び方が、AIと同じだったか(一本道も)。記録が無ければ None"""
    r = next((r for r in reversed(X) if r["kind"] == "Map"), None)
    return None if r is None else "一本道" in (r["pick"] or "") or bool(r["options"]) and r["options"][0]["move"] == r["pick"]


def fell(F, f):
    """その戦闘に入った時点の、勝てる見込みの動き: (前, 入った時)。大きく落ちた時だけ"""
    a, b = F[f["n"] - 2]["win"] if f["n"] > 1 else None, f["table"][0]["w"]
    return (a, b) if a is not None and b is not None and a - b >= .1 else None


def apart(f):
    """戦闘でAIと手が分かれた所(見込みの差は小さい): [ターン, 自分, AI]"""
    return [] if fair(f) else [(t["t"], did(q), q["alt"]) for t in f["table"] for q in t["rows"] if q.get("alt") and not q.get("late")]


def fair(f):
    """AIが打ち直しても、結果が変わるターンが1つも無かった(全部のターンを調べた時だけ)"""
    E = [t.get("eng") for t in f["table"]]
    return bool(E) and all(E) and not any(e["v"] == "bad" for e in E)


def chance(f):
    """戦闘に入った時点で、AIが初めから全部打ったら何回勝つか: (勝ち, 回数)"""
    e = f["table"][0].get("eng")
    return (e["a"][0], e["n"]) if e else None


def splits(R, skip):
    """戦闘の外で、AIがほぼ迷わず別の物を選んでいた所: [階, 種類, 自分, AI, 割合]。大事な種類から8つまで、階の順"""
    o = []; NAME = {"Map": "道", "Rest": "休憩所", "Shop": "店", "Event": "イベント", "CardSelect": "カード選び", "CardReward": "カード報酬"}; bare = lambda s: re.sub(r"(（\d+ゴールド）)?(を取る|を買う|を選ぶ)?(（\d+ゴールド）)?$", "", re.sub(r"^\d+\. ", "", s))
    for r in R:
        if r["kind"] not in NAME or not r["options"] or r.get("by") not in (None, "you") or r["state"].get("in_combat"):
            continue
        t = r["options"][0]; me = next((x["prob"] for x in r["options"] if x["move"] == r["pick"]), 0)
        if t["move"] == r["pick"] or t["prob"] < .9 or me >= .1 or "捨てる" in t["move"] or "を使う" in t["move"] or "決定" in (t["move"], r["pick"]) or "キャンセル" in (t["move"], r["pick"]):
            continue
        a, b = bare(r["pick"]), bare(t["move"]); rank = dict(Rest=4, Shop=3, Event=3, CardSelect=2, CardReward=2, Map=1)[r["kind"]]
        if (r["floor"], r["kind"] == "Map") in skip:                       # 上の分岐点に出ている物は、くり返さない
            continue
        if r["kind"] == "Map":
            (p, x), (q, y) = [s.partition(" · ")[::2] for s in (a, b)]; rank = 5 if p != q else 1; a, b = (way(p), way(q)) if p != q else (f"{way(p)}({x})", f"{way(q)}({y})")
        if not any(x[2:] == [r["floor"], NAME[r["kind"]], a, b] for x in o):
            o.append([rank, t["prob"], r["floor"], NAME[r["kind"]], a, b])
    S = sorted(o, key=lambda x: (-x[0], -x[1]))[:8]
    return [[n, k, a, b, round(p, 2)] for _, p, n, k, a, b in sorted(S, key=lambda x: x[2])], len(o)


def did(q):
    return "ターン終了" if q["end"] else q["p"]


def why_fight(D, X, f, tips):
    """戦闘のある階で勝率が落ちた理由"""
    F = D["floors"]; o = []; lost = f["hp0"] - (f["fight"] or {}).get("hp", f["hp"]); h0 = f["table"][0]["h"]; end = (f["fight"] or {}).get("hp", f["hp"])
    if lost < 6:                                                            # HPがほとんど減っていないのに落ちた時は、理由を作らない
        return [f"HPはほとんど減っていません({f['hp0']}→{end})。戦闘のどこが悪かったとは、記録からは言えません。"]
    o.append(f"HP {f['hp0']}→{end}({-lost:+d})。" + ("" if h0 is None else f"戦う前のAIの見込みは残り{h0}で、" + ("だいたい見込み通り。" + ("" if culprits(f) else "**打ち方より、入る前のHPや道の選び方の問題が大きい**。") if end >= h0 - 7 else f"それより{h0 - end}少ない。")))
    k = f["n"] - 1
    while k >= 1 and not F[k - 1]["table"]:                                # この戦闘の前の休憩所
        r = rest(X[k])
        if r and "休憩" in r[1]:
            o.append(f"[[{k}|{k}階の休憩所]]では HP {r[3]}/{r[4]} で「{r[0]}」。AIは{sure(r[2])}「{r[1]}」。"); tips.setdefault("休む", "エリートやボスの前でHPが減っている時は、鍛冶より休憩")
        k -= 1
    r = road(X[f["n"] - 1]) if f["n"] > 1 else None
    if r:
        g = fell(F, f); o.append(f"ここへ来る道は、AIは{sure(r[2])}「{way(r[1])}」、あなたは「{way(r[0])}」。" + (f"入った時点で、勝率は{pc(g[0])}→{pc(g[1])}に落ちていた。" if g else "")); tips.setdefault("道", "強い敵へ行く前に、休憩所や店を通る道が無いか見る") if r[1] in ("休憩", "商人") else None
    C = culprits(f)
    for k, t, q, sure_, say in C[:3]:
        o.append(f"[[{f['n']}.{t}|{t}ターン目]]の「{did(q)}」。AIなら「{q['ai']}」。{say}")
        if "を使う" in q["ai"]:
            tips.setdefault("薬", "エリートとボスでは、持っているポーションを早めに使う")
    if not C and h0 is not None and end < h0 - 7:
        o.append("見込みより多く減ったけれど、どの手のせいかは、記録からは言えません(引きの運かもしれません)。")
    c = chance(f)
    if c and (c[0] >= c[1] * .7 or (f["table"][0]["w"] or 0) < .6):         # 長いボス戦は、軽い計算だとAIが弱く出るので、もう1つのAIの見込みと合う時だけ書く
        o.append(f"入った時点で、AIが初めから全部打っても{c[1]}回中{c[0]}回勝ち。" + ("**打ち方は、AIと同じくらい良かった**。" if fair(f) else ""))
    if not C and (A := apart(f)):
        o.append("AIと手が分かれた所(見込みの差は小さい): " + "、".join(f"[[{f['n']}.{t}|{t}ターン目]]「{a}」→AI「{b}」" for t, a, b in A[:4]) + (f" ほか{len(A) - 4}か所" if len(A) > 4 else "") + "。")
    return o


LUCK = "AIも同じ選択(ほぼ100%)で、ほかの選択肢はもっと低く見ていた。選び方より、出た選択肢の運。"


def agreed(s):
    """AIも、ほぼ迷わず同じ物を選ぶ場面だったか"""
    return bool(s[6]) and (s[7] or 0) >= .9


def why_room(D, R, X, f, tips, up, said):
    """戦闘の無い階(と、戦闘の後の選択)で勝率が動いた理由"""
    o = []; S = sorted(f["steps"], key=lambda s: (s[1] - s[2]) if up else (s[2] - s[1]))
    for s in S[:2]:
        d = s[2] - s[1]
        if (d < .03) if up else (d > -.03):
            continue
        if s[0] == "ここに着いた":
            r = road(X[f["n"] - 1]) if f["n"] > 1 else None
            if r:
                o.append(f"[[{f['n'] - 1}|前の階]]の道の選び方({pt(d)})。AIは{sure(r[2])}「{r[1]}」、あなたは「{r[0]}」。" + (f"その時 {r[3]}ゴールド・ポーション{len(r[4])}本。" if r[1] == "商人" else ""))
                if r[1] == "商人" and r[3] >= 75:
                    tips.setdefault("店", "ゴールドが余っていてポーションが無い時は、ボスの前に店へ寄る")
            elif not up:
                o.append(f"着いた時点で{pt(d)}。")
            continue
        o.append(f"「{s[0]}」で{pt(d)}。" + (f"AIなら「{s[4]}」。" if s[3] and s[4] else LUCK if agreed(s) and not up else "") + (f"({s[5]})" if len(s) > 5 and s[5] and s[5] not in said else "")); said.add(s[5] if len(s) > 5 else "")
    return o


def notes(D, R):
    X = {}
    for r in R:
        if r["kind"] != "deck":
            X.setdefault(r["floor"], []).append(r)
    F = D["floors"]
    for f in F:
        X.setdefault(f["n"], [])
    for f in F[1:]:                                                         # 戦闘の表の一番上に出す: 入る前と入った時の勝率・AIの道
        if f["table"]:
            r, s = road(X[f["n"] - 1]), twin(X[f["n"] - 1]); f["came"] = [F[f["n"] - 2]["win"], f["table"][0]["w"], f"「{way(r[1])}」の道へ" if r else "同じ道" if s else ""]
    CURSE = {base(c["title"]) for r in R if r["kind"] != "deck" for c in (r["state"].get("run") or {}).get("deck_detail") or [] if c["type"] == "Curse"}
    ALL = {base(c[0]) for f in F if f["kit"] for c in f["kit"]["deck"]}
    for f in F:                                                             # 選択の横に、その札がその後どうだったかを一言
        for s in f["steps"]:
            m = re.match(r"(.+?)(を取る|を買う|をアップグレード)", re.sub(r"^.*\(", "", s[0]) if "アップグレード" in s[0] else s[0]); d = re.match(r"(.+)を削除$", s[0]); n = base(m[1]) if m else base(d[1]) if d else ""
            s[5] = "" if n not in ALL else curse_note(D, R, n) if n in CURSE else card_note(D, R, n) if m else ""
        new = [n for n in CURSE if any(base(c[0]) == n for g in F[f["n"]:f["n"] + 1] if g["kit"] for c in g["kit"]["deck"]) and not (f["kit"] and any(base(c[0]) == n for c in f["kit"]["deck"]))]
        for n in new:                                                       # この階で付いた呪い
            f.setdefault("got", []).append([n, curse_note(D, R, n)])
    W = drops(D); o = []; tips = {}; said = set(); end = F[-1]; pre = F[-2]["win"] if len(F) > 1 else None; shown = []

    def scene(f, up):
        shown.append(f["n"]); head = f"{AT(f)} {f['room']}{' ' + f['foe'] if f['foe'] else ''}: 勝率 {pc(F[f['n'] - 2]['win'])}→{pc(f['win'])} ({pt(W[f['n']])})"; b = []
        if f["table"] and not up:
            b += why_fight(D, X, f, tips)
        elif f["table"] and f["room"] == "ボス":
            b.append(f"ボスを倒した。残りHP {(f['fight'] or {}).get('hp', f['hp'])}。" + (f"初めの見込みは{f['table'][0]['h']}だった。" if f["table"][0]["h"] is not None else ""))
        b += why_room(D, R, X, f, tips, up, said)
        for n, t in f.get("got", []):
            b.append(f"ここで呪い「{n}」が付いた。" + (f"({t})" if t not in said else "その後は、上に書いた通り。")); said.add(t)
        if not b:
            b.append("この動きを説明できる記録はありません。")
        o.append(f"**{head}**"); o.extend("　" + x for x in b); o.append("")

    neg = sorted([f for f in F[:-1] if W.get(f["n"], 0) <= -.08], key=lambda f: W[f["n"]]); pos = sorted([f for f in F[:-1] if W.get(f["n"], 0) >= .08], key=lambda f: -W[f["n"]])
    if D["win"]:
        o += ["**なんで勝てたのか**", f"最後のボスに入る前の勝率は{pc(pre)}。一番低かったのは[[{min(F, key=lambda f: f['win'])['n']}|{min(F, key=lambda f: f['win'])['n']}階]]の{pc(min(f['win'] for f in F))}でした。", ""]
    elif D["open"]:
        o += ["**途中までの記録**", ""]
    else:
        q = end["kit"] or {}; g = next((r["state"]["run"].get("gold") for r in X[end["n"]] if r["state"].get("run")), None)
        o += ["**なんで負けたのか**", f"{AT(end)}の{end['foe'] or end['room']}で負け。" + ("" if pre is None else f"入る前の勝率は{pc(pre)}で、" + ("**戦う前にほぼ決まっていました**。" if pre < .15 else "苦しいけれど、まだ勝てる形でした。" if pre < .5 else "**この戦闘で負けたのが一番大きい**です。")),
              f"入った時は HP {end['hp0']}/{end['max']}・ポーション{len(q.get('potions') or [])}本" + (f"・{g}ゴールド余り" if g and g >= 50 else "") + "。", ""]
        if pre is not None and pre >= .15 and end["table"]:
            o.append(f"**{AT(end)} {end['foe']}**"); o.extend("　" + x for x in why_fight(D, X, end, tips)); o.append("")
    B = [(n, worth(R, n), usage(D, n)) for n in ALL if n not in CURSE]; B = sorted([b for b in B if b[1] and b[1][0] >= .04 and b[2]["fights"] >= 2], key=lambda b: -b[1][0])[:3]
    if B and (D["win"] or D["open"]):
        o.append("**支えていた札**"); o.extend(f"　{n}: {card_note(D, R, n, False)}" for n, _, _ in B); o.append("")
    if pos and D["win"]:
        o.append("**勝率が大きく上がった所**"); o.append("")
        for f in pos[:3]:
            scene(f, True)
    if neg:
        o.append("**勝率が大きく落ちた所**"); o.append("")
        for f in neg[:2 if D["win"] else 4]:
            scene(f, False)
    if tips and not D["win"]:
        o.append("**次のランで試すこと**"); o.extend("・" + t for t in tips.values()); o.append("")
    if any("抜いたら" in x for x in o):
        o.append("「抜いたら-28」は、その1枚がデッキに無いと、クリアできる見込みが28ポイント下がるという意味です。")
    D["auto"] = "\n".join(o).strip(); D["easy"] = easy(D, R, X, W, neg, B, CURSE)
    return D


TIP = {"rest": "強い敵の前でHPが減っていたら、鍛冶より休憩", "shop": "ゴールドが余っていたら、ボスの前に店でポーションに替える", "potion": "エリートとボスでは、ポーションを早めに使う",
       "elite": "HPが減っている時は、エリートを避ける道が無いか先に見る", "road": "強い敵へ行く前に、休憩所を通る道が無いか見る", "move": "敵の攻撃が大きい番は、先に防御の札を見る", "curse": "呪いが付くイベントは、消す当てがあるか考えてから選ぶ"}


def easy(D, R, X, W, neg, B, CURSE):
    """かんたんな画面: ひとことの結論・分岐点3つまで(何をした/AIなら/なぜ)・次に試すこと。分岐点は、勝率が落ちた階ではなく、原因になった選択をした階"""
    F = D["floors"]; end = F[-1]; pre = F[-2]["win"] if len(F) > 1 else None; P = []; used = set(); most = 4 if D["win"] else 3

    def add(kind, n, d, did, ai, why, t=0, card="", up=False, at=0):
        if (n, t) not in used and len(P) < most:
            used.add((n, t)); P.append(dict(kind=kind, n=n, t=t, d=round(d * 100), did=did, ai=ai, why=why, card=card, up=up, at=at or n, room=F[n - 1]["room"], foe=F[n - 1]["foe"]))

    def fight(f, d):
        """戦闘で落ちた時の、一番の原因を1つ"""
        out = (f["fight"] or {}).get("hp", f["hp"]); lost = f["hp0"] - out; h0 = f["table"][0]["h"]; foe = f["foe"] or f["room"]
        if lost < 6:
            return
        entry = h0 is not None and out >= h0 - 7; k = f["n"] - 1; rs = rd = None
        while k >= 1 and not F[k - 1]["table"]:
            q = rest(X[k])
            if q and "休憩" in q[1] and rs is None and q[3] < q[4] * .7:
                rs = (k, q)
            k -= 1
        q = road(X[f["n"] - 1]) if f["n"] > 1 else None
        g = fell(F, f); c = chance(f); hard = f"AIが初めから全部打っても、{c[1]}回中{c[0]}回しか勝てない戦い。" if c and c[0] < c[1] * .7 and (f["table"][0]["w"] or 0) < .6 else ""
        C = culprits(f); top = C[0] if C else None
        if rs and (entry or not top):
            heal = min(int(rs[1][4] * .3), rs[1][4] - rs[1][3])
            add("rest", rs[0], d, f"HP {rs[1][3]}/{rs[1][4]} で「{rs[1][0]}」", rs[1][1], f"次の{foe}({f['n']}階)で" + (f"{lost}減って、残り{out}に。" if out else f"{lost}減って負けた。") + (f"戦い方はAIの見込み通り(残り{h0})だったので、入る時のHPが足りなかった。" if entry else "") + f"休憩していれば、約{heal}多いHPで入れた。", at=f["n"])
        elif top and top[2].get("turn") and (not q or not hard or top[0] >= 50 or not out):      # AIでも勝ちにくい戦いだった時は、打ち方より道を先に書く
            add("move", f["n"], d, f"{top[1]}ターン目: {top[2]['p']}", top[2]["ai"], (f"HP {f['hp0']} で入った、もともと苦しい戦い。" if h0 is not None and h0 < 10 else "") + top[4], top[1])
        elif top and not top[2].get("turn"):
            use = re.match(r"(.+)を使う", top[2]["ai"])
            late = top[2].get("late") and not use; add("potion" if use else "move", f["n"], d, (f"「{use[1]}」を使わずに" if use else "") + f"「{did(top[2])}」" + ("を先に" if late else "") + f"({top[1]}ターン目)", f"「{top[2]['ai']}」" + ("を先に" if late else ""), (f"HP {f['hp0']} で入った、もともと苦しい戦い。" if entry and h0 is not None and h0 < 10 else f"{foe}でHPが{lost}減った" + (f"(戦う前の見込みは残り{h0}、実際は{out})。" if h0 is not None else "。")) + top[4].replace("**", ""), top[1])
        elif q:
            add("elite" if q[0] == "エリート" else "road" if q[1] == "休憩" else "way", f["n"] - 1, d, f"HP {f['hp0']}/{f['max']} で「{way(q[0])}」の道へ", f"「{way(q[1])}」の道({sure(q[2])})", (f"入った時点で、勝率は{pc(g[0])}→{pc(g[1])}に落ちていた。" if g else "") + f"{foe}でHPが{lost}減" + (f"って、残り{out}に。" if out else "って負けた。") + (hard + ("打ち方はAIと同じくらい良かったので、道の問題。" if fair(f) else "") if hard else f"戦う前の見込みも残り{h0}で、打ち方より道の問題。" if entry and not C else ""), at=f["n"])
        elif twin(X[f["n"] - 1] if f["n"] > 1 else []) and (entry or fair(f)) and not apart(f):
            add("fight", f["n"], d, f"HP {f['hp0']}/{f['max']} で{foe}と戦った", "同じ道・ほぼ同じ手", f"HPが{lost}減って" + (f"残り{out}に。" if out else "負けた。") + (hard or f"戦う前の見込みは残り{h0}" + ("で、その通りになった。" if entry else "。")) + ("AIが打ち直しても、結果はほとんど同じ。" if fair(f) else "") + "ここでは、仕方なかった面が大きい。")
        else:
            A = apart(f)
            add("fight", f["n"], d, f"HP {f['hp0']}/{f['max']} で{foe}と戦った", "、".join(f"{t}ターン目「{b}」" for t, _, b in A[:3]), (f"HPが{lost}減って、残り{out}に。" if out else f"HPが{lost}減って負けた。") + (f"戦う前の見込みは残り{h0}。" if h0 is not None else "") + ("AIと違う手はあるが、見込みの差は小さい。どれのせいかは、記録からは言えません。" if A else "打ち方は、AIとほとんど同じ。" + ("入る時のHPで、ほぼ決まっていた。" if entry else "")))

    def choice(f, up):
        """戦闘の外の選択を1つ(上がった/下がった)"""
        S = [s for s in f["steps"] if s[0] not in ("ここに着いた", "宝箱に着いて開けた")]
        if not S:
            return
        s = (max if up else min)(S, key=lambda s: s[2] - s[1]); d = s[2] - s[1]; two = [x for x in S if (x[2] - x[1] >= .05 if up else x[2] - x[1] <= -.05)]; got = f.get("got") or []
        name = re.sub(r"（\d+ゴールド）", "", "・".join(x[0] for x in two[:2]) if len(two) > 1 else s[0]); d = sum(x[2] - x[1] for x in two) if len(two) > 1 else d; n = base(re.sub(r"(を取る|を買う|を削除).*$", "", s[0])); why = ""
        if up:
            for x in (two[:2] if len(two) > 1 else [s]):
                m = base(re.sub(r"(（.*)?(を取る|を買う|を削除).*$", "", x[0]))
                if m in CURSE:
                    T = [t for g in held(D, m) for t in g["turns"]]; h = sum(any(base(c[0]) == m for c in t["s"].get("hand") or []) for t in T); why += f"「{m}」は、AIが重く見ていた呪い。" + (f"それまで手札にあったのは{len(T)}ターン中{h}ターン。" if T else "")
                elif re.search("を取る|を買う", x[0]):
                    n = m; w, u = worth(R, m), usage(D, m)
                    why += (f"デッキで{w[1]}番目に大事な札になった(無いと勝率が{round(w[0] * 100)}下がる)。" if w and w[0] >= .03 and w[1] <= 5 else "") + (f"{u['turns']}ターン中{u['on']}ターン効いていた。" if u["on"] else f"{u['fights']}戦で{u['plays']}回打った。" if u["plays"] else "")
        elif got:
            why = f"呪い「{got[0][0]}」が付いた。持っていると勝率が大きく下がる札。"
        elif "鍛冶" in s[0] and "休憩" in (s[4] or ""):
            why = f"HPは {f['hp0']}/{f['max']}。AIは、強化より回復が大事と見ていた。"
        elif s[4]:
            why = "AIは、こちらの方が勝ちやすいと見ていた。"
        elif agreed(s):
            why = LUCK
        add("curse" if got and not up else "pick", f["n"], d, re.sub(r"\(.*\)$", "", re.sub(r"^\d+\. ", "", name)) if re.match(r"^\d+\. ", name) else name, "" if up else re.sub(r"^\d+\. ", "", s[4] or ""), why or "理由は記録からは言えません。", card=n if up and n not in CURSE else "", up=up)

    if D["win"] or D["open"]:
        gain = lambda f: sum(s[2] - s[1] for s in f["steps"] if s[0] not in ("ここに着いた", "宝箱に着いて開けた"))
        for f in sorted([f for f in F if gain(f) >= .08], key=lambda f: -gain(f))[:3 if D["win"] else 1]:
            choice(f, True)
    for f in ([end] if not D["win"] and not D["open"] and pre is not None and pre >= .15 and end["table"] else []) + neg:
        if len(P) >= most:
            break
        d = W.get(f["n"], 0); a = min([s[2] - s[1] for s in f["steps"]] or [0]); q = road(X[f["n"] - 1]) if f["n"] > 1 else None; come = next((s[2] - s[1] for s in f["steps"] if s[0] == "ここに着いた"), 0)
        if f["table"]:
            fight(f, d)
        elif q and come <= -.05 and come <= a + 1e-9:
            add("shop" if q[1] == "商人" else "road" if q[1] == "休憩" else "way", f["n"] - 1, come, f"「{way(q[0])}」の道へ", f"「{way(q[1])}」の道" + ("(店)" if q[1] == "商人" else ""), f"{q[3]}ゴールド・ポーション{len(q[4])}本。" + ("店に寄れば、ボスの前に薬を買えた。" if q[1] == "商人" and q[3] >= 50 else ""), at=f["n"])
        elif a <= -.05:
            choice(f, False)
    P.sort(key=lambda p: (p["n"], p["t"])); q = end["kit"] or {}; low = min((f for f in F if f["win"] is not None), key=lambda f: f["win"], default=None); names = [b[0] for b in B[:2]]
    if D["win"]:
        head = "と".join(names) + "で勝ったラン" if names else "クリア"; sub = f"一番あぶなかったのは{low['n']}階の{pc(low['win'])}。最後のボスに入る前は{pc(pre)}。"
    elif D["open"]:
        head, sub = f"{end['n']}階まで(途中)", "" if end["win"] is None else f"今の勝率は{pc(end['win'])}。"
    else:
        g = next((r["state"]["run"].get("gold") for r in X[end["n"]] if r["state"].get("run")), 0) or 0; foe = end["foe"] or end["room"]
        head = f"{foe}の前に、もう決まっていた" if pre is not None and pre < .15 else f"{foe}戦の{P[-1]['t']}ターン目が、最後の分かれ目" if P and P[-1]["n"] == end["n"] and P[-1]["t"] and pre is not None and pre >= .15 else f"{foe}に入る時点で、苦しかった" if pre is not None and pre < .5 else f"{foe}との戦いで負けた"
        sub = f"{end['n']}階に入る前の勝率は{'–' if pre is None else pc(pre)}。HP {end['hp0']}/{end['max']}・ポーション{len(q.get('potions') or [])}本" + (f"・{g}ゴールド余り" if g >= 50 else "") + "。"
    good = []
    if not D["win"]:                                                       # 負けたランでも、良かった選択を1つ
        S = sorted([(s[2] - s[1], f["n"], s[0]) for f in F for s in f["steps"] if s[0].endswith("を取る") or "を買う" in s[0]], key=lambda x: -x[0])
        good = [dict(n=n, d=round(d * 100), what=re.sub(r"（\d+ゴールド）", "", w)) for d, n, w in S[:1] if d >= .03]
    T = [t for f in F for t in f["table"]]; bad = sum(any(r["mk"] == "no" for r in t["rows"]) for t in T)
    sp, many = splits(R, {(p["n"], p["kind"] in ("elite", "road", "way", "shop")) for p in P if p["kind"] not in ("fight", "move", "potion")})
    return dict(split=sp, many=many, head=head, sub=sub, points=P, good=good, cards=[[n, round(w[0] * 100)] for n, w, _ in B], tips=[TIP[k] for k in dict.fromkeys(p["kind"] for p in P if p["kind"] != "move" or "防御" in p["ai"]) if k in TIP], turns=len(T), bad=bad)
