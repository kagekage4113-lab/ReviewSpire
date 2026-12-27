# coach_engine.exe の作り方

`coach_engine.exe` は、[tfriedel/spire-mentor](https://github.com/tfriedel/spire-mentor)(MIT)の `sts2-rs` に、このフォルダの `coach_engine.rs` を1つ足して作った物です。`sts2-rs` のほかの部分は変えていません。

- 元の版: `5ef4abfb6173f089ced47fa24728682773070fe8`
- 使った道具: Rust 1.100.1、x86_64-pc-windows-gnu、mingw-w64

```
git clone https://github.com/tfriedel/spire-mentor
cd spire-mentor && git checkout 5ef4abfb6173f089ced47fa24728682773070fe8
mkdir -p sts2-rs/crates/sts2-advisor/examples
cp <このリポジトリ>/engine/coach_engine.rs sts2-rs/crates/sts2-advisor/examples/
cd sts2-rs
cargo build --profile pyext --target x86_64-pc-windows-gnu --example coach_engine -p sts2-advisor
```

できた物を `mods\Sts2CoachReview\review\coach_engine.exe` に置きます。

使い方: `coach_engine.exe <入力.jsonl> <1手の読みの数> <引き運の数> [並べて動かす数]`(入力の形は `review/lines.py`)。山札の並びは見ません。
