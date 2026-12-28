# -*- coding: utf-8 -*-
"""記録(watch・engine・decisions)から、1ラン分のふり返りを作る。finish.py から使う"""
import json, pathlib, shutil, sys, time
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE)); sys.dont_write_bytecode = True
import lang                                                                 # noqa: E402


def lines(p):
    o = []
    try:
        for l in open(p, encoding="utf-8"):
            try:
                o.append(json.loads(l))
            except ValueError:
                pass                                                        # 書いている途中の行
    except OSError:
        pass
    return o


def convert(watch, decisions, engine, seed):
    """遊びながらの記録を、ふり返り画面の形にする。途中でやめて再開した時は、やり直した階から後を新しいほうで置きかえる"""
    you = {(d["run"], d["step"]): d["you"] for d in decisions if d.get("you")}; runs = [w for w in watch if w["what"] == "run" and w.get("seed") == seed]; out = []; eng = {(e["run"], e["serial"]): e for e in engine}; E = []; n = lost = 0
    for r in runs:
        X = [w for w in watch if w.get("run") == r["run"] and w["what"] in ("ask", "auto", "deck")]
        if not X:
            continue
        a = r.get("coach") or "jpn"; c = lambda s, k: lang.canon(s, k, a)       # AI Coach の言葉の言語。中の処理は日本語の言葉にそろえる
        f0 = min(x["floor"] for x in X); out = [o for o in out if o["floor"] < f0]; E = [e for e in E if e["floor"] < f0]; seen = set()
        for x in X:
            if x["what"] == "deck":
                out.append(dict(x, kind="deck", lang=r.get("lang") or "jpn")); continue
            if x["what"] == "ask":
                if x["step"] in seen:
                    continue                                                # 地図を見て戻っただけ
                n += 1; p = you.get((x["run"], x["step"]))
                if p is None:
                    lost += 1; continue                                     # 打つ前に場面が変わった・読み取れなかった
                seen.add(x["step"]); y = dict(x, pick=c(p, x["kind"]), ask=True, by="you", options=[dict(o, move=c(o["move"], x["kind"])) for o in x["options"]])
            else:
                y = dict(x, pick=c(x["pick"], x["kind"]), ask=False, by="you", win=None, options=[])
            y["order"] = x["serial"]; y["lang"] = r.get("lang") or "jpn"; out.append(y)
            if (x["run"], x["serial"]) in eng:
                E.append(dict(eng[(x["run"], x["serial"])], pick=y["pick"], options=y["options"][:1]))
    return out, E, n, lost


def half(watch, R, seed):
    """対戦履歴がまだ無いラン(途中)の代わり。記録だけから、画面に要る分を組み立てる"""
    head = next(w for w in watch if w["what"] == "run" and w.get("seed") == seed); F = {}; T = {"RestSite": "rest_site"}; before = None
    for r in R:
        if r["kind"] == "deck":
            continue
        s = r["state"]; q = F.setdefault(r["floor"], dict(type="ancient" if r["floor"] == 1 else "unknown" if before and before.startswith("不明") else "x", rooms=[], act=s.get("act") or 1)); t = T.get(s.get("room_type"), (s.get("room_type") or "").lower())
        if t and t not in q["rooms"]:
            q["rooms"].append(t)
        q.update(hp=s["player"]["hp"], max=s["player"]["max_hp"], deck=(s.get("run") or {}).get("deck_detail") or []); before = r["pick"] if r["kind"] == "Map" else before
    acts = {}
    for n in range(1, max(F) + 1):
        q = F.get(n) or dict(type="x", rooms=["event"], act=1, hp=0, max=1); acts.setdefault(q["act"], []).append(dict(map_point_type=q["type"], rooms=[dict(room_type=t, model_id=None) for t in q["rooms"] or ["event"]], player_stats=[dict(current_hp=q["hp"], max_hp=q["max"])]))
    return dict(seed=seed, ascension=head["ascension"], game_mode=head["mode"], win=False, unfinished=True, map_point_history=[acts[a] for a in sorted(acts)], players=[dict(character=head["character"], deck=F[max(F)].get("deck") or [])])


def build(W, eng, dec, seed, H, runs):
    """記録 W・盤面 eng・自分の手 dec から、1ラン分のふり返りを runs の下に作る。H = 対戦履歴(.run)か None"""
    R, E, n, lost = convert(W, dec, eng, seed)
    if not any(r["kind"] != "deck" for r in R):
        return None
    d = runs / (H.stem if H else f"途中_{seed}"); (d / "src").mkdir(parents=True, exist_ok=True)
    shutil.copy2(H, d / "src" / "run.json") if H else (d / "src" / "run.json").write_text(json.dumps(half(W, R, seed), ensure_ascii=False), encoding="utf-8")
    for name, X in (("replay.jsonl", R), ("engine.jsonl", E)):
        (d / name).write_text("".join(json.dumps(x, ensure_ascii=False) + "\n" for x in X), encoding="utf-8")
    import view_replay
    t = time.time(); v = view_replay.build(d); print(f"採点できました({len(R)}件、{time.time() - t:.1f}秒。読み取れなかった手 {lost}/{n})。ロビーの右上「ふり返り」から見られます", flush=True)
    old = runs / f"途中_{seed}"
    if H and old.exists():                                                  # 最後まで遊んだら、途中の記録は一覧から外す(消さずに移す)
        (runs / "_古い").mkdir(exist_ok=True); old.rename(runs / "_古い" / f"{old.name}_{time.strftime('%Y%m%d_%H%M%S')}")
    return d
