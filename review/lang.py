# -*- coding: utf-8 -*-
"""言葉の変換 2026-12-28
- 記録: AI Coach は「使う・取る」などの言葉を17言語で書く(words.txt、jkomiyama/sts2_coaching、MIT。.json にすると、ゲームがMODの設定と間違えて読むので .txt)。中の処理は日本語の言葉だけを見るので、最初に日本語の言葉にそろえる(canon)。カードなどの名前は、遊んだ時の言語のまま
- 名前: ゲームの言葉の表(MODが loc/<言語>.json に書き出す)で、見る人の言語の名前に変える(Names)
- 画面: 見る人の言語が日本語なら日本語、ほかは英語の文にする(L・E・FX)"""
import functools, json, pathlib, re
HERE = pathlib.Path(__file__).resolve().parent
LANG = "jpn"                                                                # 画面の言語(ゲームの表示言語)
EN = False


def use(lang):
    global LANG, EN
    LANG = lang or "jpn"; EN = LANG != "jpn"


def current(home):
    """今のゲームの表示言語(MODが lang.txt に書く)。無ければ日本語"""
    p = pathlib.Path(home) / "lang.txt"
    return (p.read_text(encoding="utf-8").strip() if p.exists() else "") or "jpn"


def L(ja, en):
    return en if EN else ja


@functools.lru_cache(None)
def words(lang):
    D = json.loads((HERE / "words.txt").read_text(encoding="utf-8")); return D.get(lang) or D["eng"]


# ---- 記録の言葉 → 日本語の言葉 ----
FIX = dict(Combat=["end_turn"], CardSelect=["confirm", "cancel", "skip"], Reward=["leave_rewards", "proceed", "card_pack", "card_removal", "card_upgrade"], CardReward=["skip", "reroll"], Rest=["leave", "heal", "smith", "proceed"],
           Shop=["leave_shop"], Treasure=["open_chest", "skip", "proceed", "leave"], Event=["proceed"], Confirm=["yes", "no", "confirm", "cancel"], Bundle=["confirm", "cancel", "skip"])
PART = dict(Combat=["discard"], CardSelect=["pick", "upgrade", "remove", "transform_card", "enchant", "discard"], Reward=["take", "gold"], CardReward=["take"], Treasure=["take"], Shop=["buy"], Confirm=["pick"], Bundle=[])
ANY = ["use", "throw_away"]                                                 # ポーションは、どの画面でも使える
NODES = ["node_unknown", "node_shop", "node_treasure", "node_rest", "node_enemy", "node_elite", "node_boss", "node_ancient"]


def rx(t):
    return re.compile("^" + re.sub(r"\\\{(\d)\\\}", lambda m: f"(?P<a{m[1]}>.+?)", re.escape(t)) + "$")


@functools.lru_cache(None)
def rules(lang, kind):
    a, b = words(lang), words("jpn")
    return {a[k]: b[k] for k in FIX.get(kind, []) + ["proceed"] if k in a}, [(rx(a[k]), b[k]) for k in PART.get(kind, []) + ANY]


def canon(label, kind, lang):
    """1つの手の言葉を、日本語の言葉にする(名前はそのまま)"""
    if lang == "jpn" or not label:
        return label
    a, b = words(lang), words("jpn")
    if kind == "Map" and " · " in label:
        n, _, s = label.partition(" · "); n = next((b[k] for k in NODES if a[k] == n), n)
        for k in ("left", "middle", "right", "only"):
            if s == a[k]:
                return f"{n} · {b[k]}"
        m = rx(a["nth"]).match(s); return f"{n} · " + (b["nth"].format(m["a0"]) if m else s)
    fix, part = rules(lang, kind); head, sep, to = label.partition(" → "); to = b["self"] if to == a["self"] else to
    if label in fix:
        return fix[label]
    if head == a.get("removal_service"):
        head = b["removal_service"]
    for r, t in part:
        m = r.match(head)
        if m:
            x = [m.groupdict().get(f"a{i}") for i in (0, 1)]; x[0] = b["removal_service"] if x[0] == a.get("removal_service") else x[0]
            return t.format(*x) + sep + to
    return head + sep + to


# ---- 日本語の言葉の中の、名前の所だけを取りかえる ----
TAIL = r"(を使う|を捨てる|を選ぶ|を取る|を買う（\d+ゴールド）|をアップグレード|を削除|を変化|にエンチャント|を捨て札にする)"
STILL = {v for k, v in words("jpn").items() if "{" not in v}


def names(label, f):
    """「名前＋言葉」の名前だけに f をかける"""
    if label in STILL or " · " in label:
        return label
    m = re.match(r"^(\d+\. )(.*)$", label)
    if m:
        return m[1] + ", ".join(f(x) for x in m[2].split(", ")) if ", " in m[2] and f(m[2]) == m[2] else m[1] + f(m[2])
    head, sep, to = label.partition(" → "); m = re.match(r"^(#\d+ )?(.*)$", to); to = to if to in STILL else (m[1] or "") + f(m[2]) if to else to
    m = re.match(rf"^(.+?)( ×\d+)?{TAIL}$", head)
    return (f(m[1]) + (m[2] or "") + m[3] if m else head if head in STILL else f(head)) + sep + to


PLUS = re.compile(r"^(.*?)(\+\d*)$")
TABLE = {"relics": "relics", "potions": "potions", "powers": "powers", "enemies": "monsters", "allies": "monsters", "deck_detail": "cards", "hand": "cards"}      # 盤面の欄 → ゲームの言葉の表


class Names:
    """ゲームの名前を、言語 a から b へ。同じ名前が2つの表にある時(Strength など)のために、表ごとにも引けるようにする"""
    def __init__(self, home, a, b):
        self.d = {}; self.t = {}; self.k = {}; self.c = {}; self.h = []
        p, q = (pathlib.Path(home) / "loc" / f"{x}.json" for x in (a, b))
        if a == b or not p.exists() or not q.exists():
            return
        A, B = (json.loads(x.read_text(encoding="utf-8")) for x in (p, q)); self.k = B
        for k, v in A.items():
            if k in B:
                v = " ".join(v.split()); self.d.setdefault(v, B[k]); self.t.setdefault(k.split(":")[0], {}).setdefault(v, B[k])
                if "{" in v and not re.fullmatch(r"\{[^{}]*\}", v):           # 「実験体 #C{Count}」のように、数字などが入る名前
                    self.h.append((re.compile("^" + re.sub(r"\\\{(\w+).*?\\\}", "(.+?)", re.escape(v)) + "$"), re.findall(r"\{(\w+)[^{}]*\}", v), B[k]))

    def __call__(self, s, table=""):
        if not self.d or not s:
            return s
        if (s, table) not in self.c:
            self.c[s, table] = self.find(s, table)
        return self.c[s, table]

    def find(self, s, table):
        m = PLUS.match(s)
        for d in (self.t.get(table) or {}, self.d):
            t = d.get(s) or d.get(" ".join(s.split())) or (d[m[1]] + m[2] if m and m[1] in d else "")
            if t:
                return t
        for x, H, b in self.h:
            q = x.match(s)
            if q:
                G = dict(zip(H, q.groups())); return re.sub(r"\{(\w+)[^{}]*\}", lambda k: self(G.get(k[1], "")), b)
        return s

    def walk(self, x, table=""):
        if isinstance(x, str):
            return self(x, table)
        if isinstance(x, list):
            return [self.walk(y, table) for y in x]
        if not isinstance(x, dict):
            return x
        o = {k: self.walk(v, TABLE.get(k, table)) if k not in ("id", "type", "rarity", "character_id", "room_type", "boss", "map", "nodes", "select_kind") else v for k, v in x.items()}
        for k in ("title", "name"):                                         # 番号が分かる物は、番号で引く(一番たしか)
            t = self.k.get(f"{table}:{x.get('id')}.{k}") if x.get("id") and k in x else None
            if t and "{" not in t:
                m = PLUS.match(x[k]) if table == "cards" else None; o[k] = t + (m[2] if m else "")
        return o

    def record(self, r):
        """記録の1行"""
        if not self.d:
            return r
        r = dict(r)
        if r["kind"] == "deck":
            r["names"] = {k: self(v, "cards") for k, v in (r.get("names") or {}).items()}; return r
        f = lambda x: self(x, dict(Event="events", Rest="rest_site_ui").get(r["kind"], "")); r["pick"] = names(r["pick"], f); r["options"] = [dict(o, move=names(o["move"], f)) for o in r["options"] or []]; r["state"] = self.walk(r["state"]); return r

    def line(self, w):
        """AIの手順の1手(選んだ札は、すき間なしの( )に入っている。「Bowlbug (Rock)」は名前)"""
        m = re.match(r"^(.*?\S)((?:\([^()]*\))*)$", w) if self.d else None
        return w if not m else names(m[1], self) + re.sub(r"\(([^()]*)\)", lambda k: "(" + self(k[1], "cards") + ")", m[2])


# ---- 日本語の言葉 → 画面の言語 ----
SAY = {"を使う": "Use {}", "を捨てる": "Throw away {}", "を選ぶ": "Choose {}", "を取る": "Take {}", "をアップグレード": "Upgrade {}", "を削除": "Remove {}", "を変化": "Transform {}", "にエンチャント": "Enchant {}", "をエンチャント": "Enchant {}", "を捨て札にする": "Discard {}"}
PLAIN = {"ターン終了": "End turn", "スキップ": "Skip", "次へ": "Proceed", "立ち去る": "Leave", "決定": "Confirm", "キャンセル": "Cancel", "休憩": "Rest", "鍛冶": "Smith", "リロール": "Reroll", "宝箱を開ける": "Open the chest", "ショップを出る": "Leave the shop", "報酬をスキップ": "Skip the rewards", "デッキにカードを追加": "Add a card to the deck",
         "デッキからカードを削除": "Remove a card from the deck", "カードを1枚アップグレード": "Upgrade a card", "カード削除サービス": "Card removal", "自分": "yourself", "ここに着いた": "Arrived here", "宝箱に着いて開けた": "Reached and opened the chest", "取らない": "Take nothing", "戦闘終了": "Fight over", "はい": "Yes", "いいえ": "No",
         "不明": "Unknown", "商人": "Shop", "宝箱": "Treasure", "敵": "Enemy", "エリート": "Elite", "ボス": "Boss", "エンシェント": "Ancient", "一本道": "only path", "左": "left", "中央": "middle", "右": "right", "?": "?", "普通の敵": "Enemy", "ポーション": "Potion"}


def E(s):
    """手の言葉を画面の言語に。日本語の時はそのまま"""
    if not EN or not s:
        return s
    if s in PLAIN:
        return PLAIN[s]
    if " · " in s:
        return " · ".join(E(x) for x in s.split(" · "))
    m = re.match(r"^左から(\d+)番目$", s)
    if m:
        return f"no. {m[1]} from the left"
    m = re.match(r"^(\d+)ゴールド$", s)
    if m:
        return f"{m[1]} gold"
    m = re.match(r"^(.+?)((?:\([^()]*(?:\([^()]*\)[^()]*)*\))+)$", s)
    if m and (re.search(r"[ぁ-んァ-ヶ一-龠]", s) or "・" in s):
        return E(m[1]) + re.sub(r"^\((.*)\)$", lambda k: " (" + E(k[1]) + ")", m[2])
    if "・" in s:
        return ", ".join(E(x) for x in s.split("・"))
    m = re.match(r"^(\d+\. )(.+)$", s)
    if m:
        return m[1] + E(m[2])
    head, sep, to = s.partition(" → ")
    if sep:
        return E(head) + sep + (re.match(r"^#\d+ ", to)[0] if to.startswith("#") and re.match(r"^#\d+ ", to) else "") + E(re.sub(r"^#\d+ ", "", to))
    m = re.match(r"^(.+?)を買う（(\d+)ゴールド）$", s)
    if m:
        return f"Buy {E(m[1])} ({m[2]} gold)"
    m = re.match(r"^(.+?)を買う$", s)
    if m:
        return f"Buy {E(m[1])}"
    m = re.match(r"^(.+?)を(\d+)枚(削除|選ぶ|アップグレード|変化|エンチャント|捨て札にする)$", s)
    if m:
        return SAY[("を" if m[3] != "エンチャント" else "に") + m[3]].format(f"{m[2]}x {E(m[1])}")
    for k, v in SAY.items():
        if s.endswith(k):
            return v.format(E(s[:-len(k)]))
    return s


FXS = [(r"^(.+)に (\d+)ダメージ(?:\(ブロック(\d+)\))?$", lambda m: f"{m[2]} damage to {m[1]}" + (f" ({m[3]} blocked)" if m[3] else "")), (r"^(\d+)ダメージ(?:\(ブロック(\d+)\))?$", lambda m: f"{m[1]} damage" + (f" ({m[2]} blocked)" if m[2] else "")),
       (r"^(.+)を倒した$", lambda m: f"Killed {m[1].replace('・', ', ')}"), (r"^(.+)が出てきた$", lambda m: f"{m[1]} appeared"), (r"^自分のHP (.+)$", lambda m: f"Your HP {m[1]}"), (r"^ブロック (\+\d+)$", lambda m: f"Block {m[1]}"),
       (r"^(.+)のHP ([+-]\d+)$", lambda m: f"{m[1]} HP {m[2]}"), (r"^残りHP (\d+) で評価し直し$", lambda m: f"Re-rated at {m[1]} HP left")]


def FX(s):
    if EN:
        for r, f in FXS:
            m = re.match(r, s)
            if m:
                return f(m)
    return s


def LINE(x):
    """AIの手順の1手。手順も「→」でつなぐので、狙う相手は on にする"""
    return re.sub(r"(?<=\S)\((?=[^()]*(\(|\)))", " (", E(x).replace(" → #", " on #").replace(" → yourself", "")) if EN else x


def many(n, one):
    return f"{n} {one}" + ("" if n == 1 else "s")
