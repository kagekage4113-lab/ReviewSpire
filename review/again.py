# -*- coding: utf-8 -*-
"""ふり返りMOD: 終わったランの全ターンを、AIが打ち直したらどうなるかを裏で調べる(高速エンジン coach_engine.exe)。
途中でゲームを閉じても、次に起動した時に続きから調べる。1つだけ動く。ゲームの表示言語が変わった時は、前のランの文も作り直す"""
import os, pathlib, socket, subprocess, sys, time
HERE = pathlib.Path(__file__).resolve().parent; sys.dont_write_bytecode = True; sys.path.insert(0, str(HERE)); EXE = HERE / "coach_engine.exe"


def start(home):
    kw = dict(creationflags=0x08000000 | 0x00004000) if os.name == "nt" else {}
    subprocess.Popen([sys.executable, "-B", str(HERE / "again.py"), str(home)], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=True, **kw)


def note(home, d, say):
    with open(home / "review.log", "a", encoding="utf-8") as g:
        g.write(f"{time.strftime('%Y-%m-%dT%H:%M:%S')} {d.name}: {say}\n")


def main(home):
    import lang, lines, view_replay
    home = pathlib.Path(home); now = lang.current(home)
    for d in sorted((home / "runs").glob("*"), key=lambda p: p.name, reverse=True):      # ゲームの表示言語か、view.json の作り方が変わったら、前のランの分も作り直す
        was = (d / "lang.txt").read_text(encoding="utf-8").strip() if (d / "lang.txt").exists() else "jpn"
        if was == f"{now} {view_replay.FORM}" or not (d / "replay.jsonl").exists() or not (d / "src" / "run.json").exists():
            continue
        try:
            view_replay.build(d)
        except Exception as e:
            note(home, d, f"作り直せません: {e!r}")
    lk = socket.socket()
    try:
        lk.bind(("127.0.0.1", 47781))
    except OSError:
        return
    for d in sorted((home / "runs").glob("[0-9]*"), key=lambda p: p.name, reverse=True):
        if not (d / "engine.jsonl").exists() or not (d / "replay.jsonl").exists():
            continue
        t = time.time(); say = ""
        try:
            n = lines.run(d, EXE) if EXE.exists() else 0; view_replay.build(d); say = f"{n}ターンを打ち直しました({time.time() - t:.0f}秒)"
            for q in ("engine.jsonl", "turns.in.jsonl"):                    # 大きいので、まとめた後は残さない
                (d / q).unlink(missing_ok=True)
        except Exception as e:                                              # 失敗しても、今までの画面は見られる
            say = f"打ち直しに失敗: {e!r}"
        note(home, d, say)


if __name__ == "__main__":
    main(sys.argv[1])
