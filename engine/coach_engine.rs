//! 自作(ふり返りMOD用)。1ターンごとに「実際の打ち方の後」と「AIが同じ手札から打ち直した場合」を、同じ引き運の組で戦闘の最後まで打って比べる。
//! coach_engine <in.jsonl> <sims> <lucks> [threads]
//! 1行: {floor, turn, start:盤面(ターンの初め), end:盤面(ターン終了を押す直前。戦闘が終わったターンは無し), took:戦闘が終わったターンの残りHP(勝った時だけ)}
//! 出力: {floor, turn, n, ai:{win,hp}, you:{win,hp}|null, line:[手…], same:その手順になった割合}
//! 山札の並びは見ない(先読みは BeliefDraw、並びは引き運ごとに混ぜ直す)
use serde_json::{json, Value};
use std::collections::HashMap;
use std::io::{BufRead, Write};
use std::sync::{atomic::{AtomicUsize, Ordering}, Mutex};
use sts2_core::{apply, is_terminal, legal_actions, Action, CombatState};
use sts2_mcts::{HiddenInfoMode, Mcts, MctsConfig};

fn load(b: &Value) -> Result<CombatState, String> {
    let name = b["run_state"]["character"].as_str().map(str::to_lowercase);
    let name = name.map(|n| { let n = n.rsplit('.').next().unwrap().to_string(); n[..1].to_uppercase() + &n[1..] });
    let asc = sts2_advisor::board::run_ascension(&b["run_state"], 0);
    let (w, _) = sts2_advisor::board::combat_wire(b, name.as_deref(), asc, 1, 1).map_err(|e| e.to_string())?;
    let mut s = sts2_advisor::combat_mirror::build_state(&w).map_err(|e| format!("{e:?}"))?.state;
    if let Some(n) = b["player"]["ethereal_played_this_combat"].as_i64() { s.combat_log.ethereal_cards_played_this_combat = n.try_into().unwrap_or(0); }
    Ok(s)
}

fn luck(s: &mut CombatState, seed: u64) {
    s.run_rng = sts2_core::run_rng_set::RunRngSet::new_for(s.game_version, seed);
    let mut o: Vec<_> = s.player.draw.iter().copied().collect();
    let mut x = seed.wrapping_mul(0x9E37_79B9_7F4A_7C15) | 1;
    for i in (1..o.len()).rev() { x ^= x << 13; x ^= x >> 7; x ^= x << 17; o.swap(i, (x % (i as u64 + 1)) as usize); }
    s.player.draw.clear();
    s.player.draw.extend(o);
}

/// 手の名前: PLAY|札の番号|+か空|敵の番号(1から、無ければ0) / POTION|番号||敵 / PICK|札の番号|+か空|0 / END
fn label(s: &CombatState, a: &Action) -> String {
    let t = |t: &Option<u8>| t.map_or(0, |x| i32::from(x) + 1);
    let card = |u| s.cards.iter().find(|c| c.uid == u).map_or("?|".into(), |c| format!("{}|{}", c.card_id.to_python_name(), if c.upgraded { "+" } else { "" }));
    match a {
        Action::EndTurn => "END".into(),
        Action::PlayCard { hand_index, target } => format!("PLAY|{}|{}", s.player.hand.get(*hand_index as usize).map_or("?|".into(), |u| card(*u)), t(target)),
        Action::DrinkPotion { potion_slot, target } | Action::UsePotion { slot: potion_slot, target } => format!("POTION|{potion_slot}||{}", t(target)),
        Action::ResolveChoice { selection } => match (&s.pending_choice, selection.first()) {
            (Some(p), Some(i)) => p.options.get(*i as usize).map_or("PICK|?||0".into(), |o| format!("PICK|{}|{}|0", o.card_id.to_python_name(), if o.upgraded { "+" } else { "" })),
            _ => "SKIP".into(),
        },
        _ => "?".into(),
    }
}

/// 戦闘の最後まで打つ。log があれば、最初のターンの手を書く
fn finish(mut s: CombatState, sims: u32, seed: u64, mut log: Option<&mut Vec<String>>) -> (bool, i32) {
    let mut n = 0u64;
    while !is_terminal(&s) && n < 800 {
        let a = legal_actions(&s);
        let act = if a.is_empty() { Action::EndTurn } else if a.len() == 1 { a[0].clone() } else {
            let mut c = MctsConfig { max_simulations: if log.is_some() { sims * 4 } else { sims }, seed: seed.wrapping_add(n * 7919), hidden_info: HiddenInfoMode::BeliefDraw, max_rollout_depth: 20, ..MctsConfig::default() };
            c.apply_mode_dialect();
            Mcts::new(s.clone(), c).search()
        };
        if let Some(l) = log.as_deref_mut() { l.push(label(&s, &act)); }
        if matches!(act, Action::EndTurn) { log = None; }
        let _ = apply(&mut s, act);
        n += 1;
    }
    (is_terminal(&s) && s.player.current_hp > 0, s.player.current_hp.max(0))
}

fn main() {
    let a: Vec<String> = std::env::args().collect();
    std::panic::set_hook(Box::new(|_| {}));
    sts2_content::cards::dispatch::ensure_installed(); sts2_content::relics::dispatch::ensure_installed(); sts2_content::potions::dispatch::ensure_installed();
    let rows: Vec<Value> = std::io::BufReader::new(std::fs::File::open(&a[1]).unwrap()).lines().map_while(Result::ok).filter_map(|l| serde_json::from_str(&l).ok()).collect();
    let (sims, n): (u32, usize) = (a[2].parse().unwrap(), a[3].parse().unwrap());
    let th = a.get(4).and_then(|x| x.parse().ok()).unwrap_or_else(|| std::thread::available_parallelism().map_or(2, |x| x.get()));
    type Side = (bool, i32);
    for j in &rows {
        let clock = std::time::Instant::now();
        let build = |k: &str| std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| load(&j[k]))).unwrap_or_else(|_| Err("盤面を作れない".into()));
        let s = match build("start") { Ok(s) => s, Err(e) => { println!("{}", json!({"floor": j["floor"], "turn": j["turn"], "err": e})); continue; } };
        let e = if j["end"].is_object() { match build("end") { Ok(s) => Some(s), Err(e) => { println!("{}", json!({"floor": j["floor"], "turn": j["turn"], "err": e})); continue; } } } else { None };
        let (next, out) = (AtomicUsize::new(0), Mutex::new(Vec::<(Side, Option<Side>, Vec<String>)>::new()));
        std::thread::scope(|sc| for _ in 0..th { sc.spawn(|| loop {
            let k = next.fetch_add(1, Ordering::SeqCst);
            if k >= n { break; }
            let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                let mut line = Vec::new();
                let mut q = s.clone(); luck(&mut q, k as u64 + 1);
                let ai = finish(q, sims, k as u64 * 104_729, Some(&mut line));
                let you = e.as_ref().map(|e| { let mut q = e.clone(); luck(&mut q, k as u64 + 1); let _ = apply(&mut q, Action::EndTurn); finish(q, sims, k as u64 * 104_729, None) });
                (ai, you, line)
            }));
            if let Ok(r) = r { out.lock().unwrap().push(r); }
        }); });
        let o = out.into_inner().unwrap();
        if o.is_empty() { println!("{}", json!({"floor": j["floor"], "turn": j["turn"], "err": "打てない"})); continue; }
        let m = o.len() as f64;
        // 勝った回(無ければ全部)の中で、一番多かった手順
        let won: Vec<&(Side, Option<Side>, Vec<String>)> = if o.iter().any(|x| x.0 .0) { o.iter().filter(|x| x.0 .0).collect() } else { o.iter().collect() };
        let mut c: HashMap<&Vec<String>, (usize, i64)> = HashMap::new();
        for x in &won { let v = c.entry(&x.2).or_default(); v.0 += 1; v.1 += i64::from(x.0 .1); }
        let best = c.iter().max_by_key(|(l, v)| (v.0, v.1, std::cmp::Reverse(l.len()), std::cmp::Reverse((*l).clone()))).unwrap();
        let sum = |f: &dyn Fn(&(Side, Option<Side>, Vec<String>)) -> Side| { let w = o.iter().filter(|x| f(x).0).count(); json!({"win": w, "hp": (o.iter().map(|x| f64::from(f(x).1)).sum::<f64>() / m * 10.0).round() / 10.0}) };
        let d: Vec<f64> = o.iter().filter_map(|x| x.1.map(|y| f64::from(y.1 - x.0 .1))).collect();
        let (mean, se) = if d.is_empty() { (0.0, 0.0) } else { let q = d.iter().sum::<f64>() / d.len() as f64; (q, (d.iter().map(|x| (x - q).powi(2)).sum::<f64>()).sqrt() / d.len() as f64) };
        println!("{}", json!({"floor": j["floor"], "turn": j["turn"], "n": o.len(), "ai": sum(&|x| x.0), "you": if e.is_some() { sum(&|x| x.1.unwrap()) } else { Value::Null }, "diff": mean, "se": se, "line": best.0, "same": best.1 .0 as f64 / won.len() as f64, "sec": clock.elapsed().as_secs_f64()}));
        let _ = std::io::stdout().flush();
    }
}
