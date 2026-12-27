# -*- coding: utf-8 -*-
"""ふり返りMOD: 終わったランの全ターンを、AIが打ち直したらどうなるかを裏で調べる(高速エンジン coach_engine.exe)。
途中でゲームを閉じても、次に起動した時に続きから調べる。1つだけ動く"""
import os, pathlib, socket, subprocess, sys, time
HERE = pathlib.Path(__file__).resolve().parent; sys.dont_write_bytecode = True; sys.path.insert(0, str(HERE)); EXE = HERE / "coach_engine.exe"


def start(home):
    kw = dict(creationflags=0x08000000 | 0x00004000) if os.name == "nt" else {}
    subprocess.Popen([sys.executable, "-B", str(HERE / "again.py"), str(home)], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=True, **kw)


def main(home):
    import lines, view_replay
    lk = socket.socket()
    try:
        lk.bind(("127.0.0.1", 47781))
    except OSError:
        return
    home = pathlib.Path(home)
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
        with open(home / "review.log", "a", encoding="utf-8") as g:
            g.write(f"{time.strftime('%Y-%m-%dT%H:%M:%S')} {d.name}: {say}\n")


if __name__ == "__main__":
    main(sys.argv[1])
