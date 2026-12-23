//! Танец персонажа: сначала слушаем (какая музыка и какой сейчас момент), потом двигаемся под это.
//! Никаких таблиц и сети: только полосы спектра, громкость и темп, которые и так уже посчитаны.

use crate::mascot::Pose;
use std::f32::consts::{PI, TAU};

pub const BANDS: usize = 64;

/// Момент песни.
pub const QUIET: i32 = 0;
pub const VERSE: i32 = 1;
pub const BUILD: i32 = 2;
pub const PEAK: i32 = 3;

/// Вид музыки.
pub const CALM: i32 = 0;
pub const POP: i32 = 1;
pub const ROCK: i32 = 2;
pub const CLUB: i32 = 3;
pub const HIPHOP: i32 = 4;
pub const JAZZ: i32 = 5;

/// Память слушателя; новая — для каждой песни.
pub struct Feel {
    pub t: f32,
    now: f32, mid: f32, mean: f32, dev: f32,
    bass: f32, bass_mean: f32, high: f32, high_mean: f32, flux: f32, flux_mean: f32, punch: f32,
    rise: f32, wait: f32, held: f32, known: f32, leap: f32,
    votes: [f32; 6],
    prev: [f32; BANDS],
    pub section: i32, pub style: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Mood { pub section: i32, pub style: i32, pub energy: f32, pub punch: f32, pub bright: f32, pub held: f32 }

impl Feel {
    pub fn new() -> Feel {
        Feel { t: 0.0, now: 0.0, mid: 0.0, mean: 0.0, dev: 0.0, bass: 0.0, bass_mean: 0.0, high: 0.0, high_mean: 0.0, flux: 0.0, flux_mean: 0.0, punch: 0.0,
            rise: 0.0, wait: 0.0, held: 0.0, known: 0.0, leap: 0.0, votes: [0.0; 6], prev: [0.0; BANDS], section: VERSE, style: POP }
    }
    pub fn full(&self) -> f32 { self.now.clamp(0.0, 1.0) }
}

fn near(cur: &mut f32, to: f32, dt: f32, tau: f32) { *cur += (to - *cur) * (1.0 - (-dt / tau).exp()); }
fn avg(b: &[f32]) -> f32 { b.iter().sum::<f32>() / b.len().max(1) as f32 }

/// Один шаг слуха. `hint` — что известно со стороны: −1 ничего, 0 точно не припев, 1 припев (строка в тексте повторяется);
/// `genre` — вид музыки из названия или каталога, −1 — неизвестен.
pub fn listen(f: &mut Feel, bands: &[f32; BANDS], level: f32, bpm: f32, dt: f32, hint: i32, genre: i32) -> Mood {
    let dt = if dt.is_finite() { dt.clamp(0.001, 0.25) } else { 0.03 };
    let bpm = if bpm.is_finite() { bpm } else { 0.0 };
    let level = if level.is_finite() { level.clamp(0.0, 1.0) } else { 0.0 };
    let mut b = [0f32; BANDS];
    for (to, from) in b.iter_mut().zip(bands) { *to = if from.is_finite() { from.clamp(0.0, 2.0) } else { 0.0 }; }
    let (low, midr, high) = (avg(&b[2..16]), avg(&b[20..40]), avg(&b[42..62]));
    let flux: f32 = b.iter().zip(&f.prev).map(|(a, p)| (a - p).max(0.0)).sum::<f32>() / BANDS as f32 / dt.max(0.012) * 0.05;
    f.prev = b;

    // насколько песня «полная» прямо сейчас: громкость, низ и верх вместе — у сведённой музыки одна громкость почти не меняется
    let full = level * 0.5 + low * 0.25 + high * 0.35 + flux.min(1.0) * 0.2;
    if f.t == 0.0 {
        f.now = full; f.mid = full; f.mean = full; f.dev = 0.05;
        f.bass = low; f.bass_mean = low; f.high = high; f.high_mean = high; f.flux = flux; f.flux_mean = flux;
        f.section = VERSE; f.style = if (0..6).contains(&genre) { genre } else { POP };
    }
    f.t += dt;
    f.held += dt;
    let was = f.mid;
    near(&mut f.now, full, dt, 0.30);
    near(&mut f.mid, full, dt, 1.6);
    // «обычная» громкость песни: тишину не запоминаем, иначе любой куплет после вступления покажется припевом
    if f.mid > f.mean * 1.35 && f.leap == 0.0 && f.t < 60.0 { f.leap = 1.0; f.known = 0.0; }
    if f.mid > f.mean * 0.8 { f.known += dt; }
    let slow = (f.known * 0.8).clamp(1.5, 26.0);
    let slow = if f.mid < f.mean * 0.75 { 80.0 } else { slow };
    near(&mut f.mean, full, dt, slow);
    let off = (f.mid - f.mean).abs();
    near(&mut f.dev, off, dt, slow);
    for (cur, mean, v) in [(&mut f.bass, &mut f.bass_mean, low), (&mut f.high, &mut f.high_mean, high), (&mut f.flux, &mut f.flux_mean, flux)] {
        near(cur, v, dt, 0.9);
        near(mean, v, dt, slow);
    }
    near(&mut f.rise, (f.mid - was) / dt, dt, 1.4);
    let hit = ((flux - f.flux_mean) * 1.6 + (low - f.bass) * 1.2).clamp(0.0, 1.0);
    f.punch = f.punch.max(hit) * (-dt * 6.0).exp();

    // отличие от среднего по самой песне: тихая запись и громкая ведут себя одинаково
    let step = (f.dev / f.mean.max(0.05) * 0.9).clamp(0.07, 0.16);
    let z = (f.mid / f.mean.max(0.05) - 1.0) / step;
    let gone = f.bass < f.bass_mean * 0.62 && f.high > f.high_mean * 0.92;   // бас убрали, верх остался — разгон перед припевом
    let jump = f.now > f.mid * 1.18 && f.bass > f.bass_mean * 0.95;
    let mut want = if full < 0.05 || f.mid < 0.13 || f.mid < f.mean * 0.72 { QUIET } else if z > 1.0 || (jump && f.known > 8.0) { PEAK } else { VERSE };
    if want != PEAK && f.t > 8.0 && gone && f.mid > f.mean * 0.5 && (f.section != BUILD || f.held < 16.0) { want = BUILD; }
    match hint {
        1 if want == VERSE || want == BUILD => want = PEAK,
        0 if want == PEAK && z < 2.0 => want = VERSE,
        _ => {}
    }
    // момент держится хотя бы пару секунд, а в припев входим сразу
    if want != f.section {
        f.wait += dt;
        let need = if want == PEAK { 0.18 } else if f.section == PEAK { 1.8 } else { 0.9 };
        let hold = if want == PEAK { 1.2 } else { 3.0 };
        if f.wait >= need && f.held >= hold { f.section = want; f.held = 0.0; f.wait = 0.0; }
    } else { f.wait = 0.0; }

    // вид музыки: каждый признак понемногу голосует, решение меняется редко
    let tempo = if bpm > 155.0 { bpm / 2.0 } else { bpm };
    let heavy = f.bass_mean / (f.bass_mean + midr.max(0.02) + f.high_mean + 0.02);
    let bright = f.high_mean / (f.bass_mean + f.high_mean + 0.02);
    let busy = f.flux_mean;
    let soft = f.mean < 0.30;
    let near_to = |x: f32, a: f32, b: f32| if x <= 0.0 { 0.3 } else if x >= a && x <= b { 1.0 } else { (1.0 - (a - x).max(x - b) / 18.0).max(0.0) };
    let score = [
        (if soft { 0.9 } else { 0.0 }) + (0.24 - busy).max(0.0) * 3.0 + near_to(tempo, 50.0, 88.0) * 0.3,
        0.75 + near_to(tempo, 92.0, 124.0) * 0.25,
        bright * 1.3 + (f.mean - 0.42).max(0.0) * 1.6 + (0.34 - heavy).max(0.0) * 1.2 + near_to(tempo, 104.0, 155.0) * 0.15 - 0.12,
        near_to(tempo, 118.0, 134.0) * 0.65 + (heavy - 0.34).max(0.0) * 1.4 + (busy - 0.18).max(0.0) * 0.6 - if soft { 0.4 } else { 0.0 },
        (heavy - 0.38).max(0.0) * 2.6 + near_to(tempo, 68.0, 104.0) * 0.55 - if soft { 0.3 } else { 0.0 },
        (if soft { 0.35 } else { 0.0 }) + (0.42 - bright).max(0.0) * 0.8 + near_to(tempo, 88.0, 150.0) * 0.2 + (0.30 - heavy).max(0.0),
    ];
    for (v, s) in f.votes.iter_mut().zip(score) { near(v, s, dt, 9.0); }
    if (0..6).contains(&genre) { f.style = genre; } else if f.t > 5.0 {
        let best = (0..6).max_by(|&a, &b| f.votes[a].total_cmp(&f.votes[b])).unwrap_or(1);
        if f.votes[best] > f.votes[f.style.clamp(0, 5) as usize] + 0.12 { f.style = best as i32; }
    }
    Mood { section: f.section, style: f.style, energy: (0.45 + z * 0.22).clamp(0.0, 1.0), punch: f.punch, bright, held: f.held }
}

// ------------------------------------------------------------------ движения

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Step { pub beat: f32, pub energy: f32, pub punch: f32, pub level: f32, pub held: f32, pub section: i32, pub style: i32, pub seed: u32, pub skin: i32, pub sing: i32 }

/// Движения: номер в списке — то, что возвращает `dance`.
#[cfg(test)]
pub const MOVES: [&str; 36] = [
    "sway", "lighter", "waltz", "selfhug", "drift", "snap", "jazzhands", "shimmy", "stepclap", "point", "twist", "floss",
    "armwave", "roll", "turn", "roof", "lean", "swing", "dab", "bodywave", "headbang", "guitar", "fists", "drums",
    "running", "pump", "robot", "boxes", "bigjump", "spinjump", "stomp", "star", "charge", "moonwalk", "kick", "nod",
];

/// Что танцуют: вид музыки × момент.
fn set(style: i32, section: i32) -> &'static [u8] {
    match (style, section) {
        (CALM, QUIET) => &[0, 1, 3, 4],
        (CALM, VERSE) => &[0, 2, 4, 1, 35],
        (CALM, _) => &[2, 1, 12, 14, 19],
        (ROCK, QUIET) => &[35, 0, 5, 16],
        (ROCK, VERSE) => &[20, 21, 35, 23, 34],
        (ROCK, _) => &[20, 21, 22, 23, 28, 31],
        (CLUB, QUIET) => &[4, 0, 12, 35],
        (CLUB, VERSE) => &[24, 13, 26, 27, 12, 33],
        (CLUB, _) => &[25, 28, 24, 29, 27, 15],
        (HIPHOP, QUIET) => &[16, 35, 5, 19],
        (HIPHOP, VERSE) => &[16, 17, 19, 33, 13, 26],
        (HIPHOP, _) => &[18, 17, 30, 11, 15, 28],
        (JAZZ, QUIET) => &[5, 7, 0, 35],
        (JAZZ, VERSE) => &[5, 6, 7, 2, 34],
        (JAZZ, _) => &[6, 14, 9, 10, 34],
        (_, QUIET) => &[0, 1, 12, 5],
        (_, VERSE) => &[8, 10, 5, 13, 12, 33, 34],
        _ => &[9, 11, 15, 14, 28, 25, 8],
    }
}

fn hash(a: u32) -> u32 { let x = (a ^ 0x9E37_79B9).wrapping_mul(0x85EB_CA6B); let x = (x ^ (x >> 15)).wrapping_mul(0xC2B2_AE35); x ^ (x >> 13) }

/// Какое движение идёт на этом ударе: фраза — восемь ударов, в припеве четыре; подряд одно и то же не повторяется.
pub fn choose(s: &Step) -> (usize, f32) {
    if s.section == BUILD && s.style != CALM { return (32, s.beat); }
    let long = match s.section { PEAK => 4.0, QUIET => 16.0, _ => 8.0 };
    let n = (s.beat / long).floor();
    let list = set(s.style, s.section);
    let len = list.len() as u32;
    // перетасовка на круг: за круг каждое движение встретится один раз
    let round = n as u32 / len;
    let order = |round: u32| -> Vec<u8> {
        let mut v = list.to_vec();
        for i in (1..v.len()).rev() { v.swap(i, hash(s.seed ^ round.wrapping_mul(977) ^ (i as u32) << 9) as usize % (i + 1)); }
        v
    };
    let mut v = order(round);
    if round > 0 && order(round - 1).last() == v.first() { v.swap(0, 1); }
    (v[(n as u32 % len) as usize] as usize, s.beat - n * long)
}

fn ease(x: f32) -> f32 { let x = x.clamp(0.0, 1.0); x * x * (3.0 - 2.0 * x) }
fn up(x: f32) -> f32 { x.max(0.0) }
/// Полный оборот, который заканчивается нулём: дальше не надо раскручиваться обратно.
fn whirl(u: f32) -> f32 { let a = ease(u) * TAU; if a > PI { a - TAU } else { a } }

fn hands(p: &mut Pose, lx: f32, ly: f32, lz: f32, rx: f32, ry: f32, rz: f32) { p.lx = lx; p.ly = ly; p.lz = lz; p.rx = rx; p.ry = ry; p.rz = rz; }
/// Одно и то же для любой руки: `left` — зеркально.
fn hand(p: &mut Pose, left: bool, out: f32, y: f32, z: f32) { if left { p.lx = -out; p.ly = y; p.lz = z } else { p.rx = out; p.ry = y; p.rz = z } }
fn face(p: &mut Pose, eyes: i32, w: f32, curve: f32, open: f32, tongue: f32) { p.eye_l = eyes; p.eye_r = eyes; p.mouth_w = w; p.mouth_c = curve; p.mouth_o = open; p.tongue = tongue; }

/// Поставить персонажа в позу танца. Возвращает номер движения: сменилось — хозяин смешает старую позу с новой.
pub fn dance(s: &Step, p: &mut Pose) -> i32 {
    let ok = |v: f32, d: f32| if v.is_finite() { v } else { d };
    let beat = ok(s.beat, 0.0).max(0.0);
    let s = &Step { beat, energy: ok(s.energy, 0.5).clamp(0.0, 1.0), punch: ok(s.punch, 0.0).clamp(0.0, 1.0), level: ok(s.level, 0.0).clamp(0.0, 1.0), held: ok(s.held, 0.0), ..*s };
    let (id, at) = choose(s);
    let i = beat.floor();
    let b = beat - i;
    let odd = i as i64 % 2 != 0;
    let sg = if odd { -1.0 } else { 1.0 };
    // «удар и пауза»: тело быстро приходит в новую точку и стоит в ней до следующего удара — так танцуют, а не качаются маятником
    let side = -sg + 2.0 * sg * ease(b / 0.42);
    let smooth = (beat * PI / 2.0).sin();              // а это — плавно, для тихих мест
    let land = ((-b * 7.0).exp() + ease((b - 0.82) / 0.18)).min(1.0);   // приседание в сам удар, чуть раньше начинается
    let tap = ease(b * 6.0) * (1.0 - ease((b - 0.45) / 0.55));          // короткий взмах: из покоя и обратно в покой
    let hop = 4.0 * b * (1.0 - b);                     // прыжок: приземляемся точно в удар
    let half = (beat * 2.0).fract();
    let amp = 0.65 + 0.55 * s.energy;
    // у каждого своя пластика: лягушка и кролик прыгают выше, капибара ленится, робот рубит, привидение парит
    use crate::mascot::skin as k;
    let (jump, tilt) = match s.skin {
        k::FROG | k::BUNNY | k::SHEEP => (1.35, 1.0),
        k::PENGUIN | k::CHICK => (0.8, 1.55),
        k::CAPYBARA | k::KOALA | k::PANDA | k::BEAR => (0.62, 1.1),
        k::GHOST | k::ALIEN => (0.9, 1.2),
        _ => (1.0, 1.0),
    };
    let quiet = s.section == QUIET || s.style == CALM;

    // --- основа: ноги и корпус держат ритм под любое движение рук
    if quiet {
        p.y = 0.02 + 0.02 * (beat * PI).cos();
        p.roll = smooth * 0.10 * tilt;
        p.x = smooth * 0.05;
        p.squash = 1.0 + 0.018 * (beat * PI).cos();
        p.tail = smooth;
        p.foot_l = up(smooth) * 0.05; p.foot_r = up(-smooth) * 0.05;
    } else {
        p.y = hop * 0.085 * amp * jump;
        p.squash = 1.0 - land * 0.085 * amp + hop * 0.03;
        p.roll = side * 0.085 * amp * tilt;
        p.foot_l = up(side) * hop * 0.15; p.foot_r = up(-side) * hop * 0.15;
        p.tail = side * 1.2;
    }
    p.wing = (beat * TAU).sin() * 0.7;
    p.ear_l += land * 0.10; p.ear_r += land * 0.10;

    match id {
        0 => { hands(p, -0.90, -0.24 + smooth * 0.10, 0.30, 0.90, -0.24 - smooth * 0.10, 0.30); p.yaw += smooth * 0.18; }
        1 => {   // огонёк над головой
            hand(p, false, 0.62 + smooth * 0.22, 0.66 - smooth.abs() * 0.05, 0.25); hand(p, true, 0.86, -0.36, 0.30); p.look_y = 0.5; p.roll += smooth * 0.05;
        }
        2 => {   // вальс: раз — шаг, два-три — на носках
            let w = beat / 3.0; let u = w.fract();
            p.y = 0.02 + 0.06 * (u * PI).sin(); p.yaw += (w * PI).sin() * 0.55; p.x = (w * PI).cos() * 0.13;
            hands(p, -0.66, 0.16 + smooth * 0.05, 0.60, 0.96, 0.24 - smooth * 0.05, 0.20);
        }
        3 => { hands(p, -0.26, -0.22, 0.86, 0.26, -0.29, 0.88); p.roll += smooth * 0.06; }
        4 => {   // парит
            let a = beat * PI / 4.0;
            p.y = 0.10 + 0.05 * a.sin(); p.roll = (a * 0.5).sin() * 0.14;
            hands(p, -0.95, 0.06 + 0.20 * a.sin(), 0.15, 0.95, 0.06 + 0.20 * (a + 1.2).sin(), 0.15);
        }
        5 => {   // щелчок пальцами на каждый удар, руки по очереди
            hand(p, odd, 0.80 + tap * 0.08, -0.22 + tap * 0.50, 0.42 + tap * 0.06); hand(p, !odd, 0.80, -0.22, 0.42); p.pitch += land * 0.07; p.yaw += side * 0.12;
        }
        6 => {   // джазовые ладони
            let q = (beat * TAU * 4.0).sin() * 0.030; let o = ease((at - 0.2) * 1.4).min(1.0);
            hands(p, -0.78 - 0.20 * o, 0.06 + 0.24 * o + q, 0.42, 0.78 + 0.20 * o, 0.06 + 0.24 * o - q, 0.42); p.yaw += side * 0.16;
        }
        7 => {   // плечами
            let q = (beat * TAU).sin();
            hands(p, -0.76, -0.16 + q * 0.09, 0.44 + q * 0.12, 0.76, -0.16 - q * 0.09, 0.44 - q * 0.12); p.yaw += q * 0.17; p.roll *= 0.5;
        }
        8 => {   // шаг в сторону, на чётный удар хлопок
            let c = if odd { (-(b * 5.0)).exp() } else { ease((b - 0.55) / 0.45) };
            p.x = (beat * PI / 2.0).sin() * 0.16;
            hands(p, -0.76 + 0.64 * c, -0.06 + 0.10 * c, 0.50 + 0.36 * c, 0.76 - 0.64 * c, -0.06 + 0.10 * c, 0.50 + 0.36 * c);
        }
        9 => {   // палец в потолок, другая рука на поясе; каждые два удара меняются
            let w = (beat / 2.0).floor() as i64 % 2 != 0; let v = (beat / 2.0).fract(); let u = ease(v * 3.0) * (1.0 - ease((v - 0.82) / 0.18));
            hand(p, w, 0.72 + 0.14 * u, -0.34 + 1.02 * u, 0.46 - 0.26 * u); hand(p, !w, 0.72, -0.34, 0.46);
            let d = if w { -1.0 } else { 1.0 }; p.yaw += d * 0.22 * u; p.look_x = d * 0.7; p.look_y = 0.7 * u; p.roll = -d * 0.10 * u;
        }
        10 => {  // твист
            let q = (beat * PI).sin(); p.yaw += q * 0.50; p.squash -= 0.05 * (beat * PI / 4.0).sin().abs(); p.roll *= 0.4;
            hands(p, -0.72 - q * 0.14, -0.10 + q * 0.12, 0.45, 0.72 - q * 0.14, -0.10 - q * 0.12, 0.45);
        }
        11 => {  // флосс
            let q = (beat * PI).sin();
            hands(p, -0.62 + q * 0.42, -0.42, 0.35 + 0.32 * q, 0.62 + q * 0.42, -0.42, 0.35 + 0.32 * q); p.x = -q * 0.12; p.roll = q * 0.07;
        }
        12 => {  // волна из руки в руку
            let a = beat * PI / 2.0;
            hands(p, -0.96, 0.06 + 0.32 * a.sin(), 0.25, 0.96, 0.06 + 0.32 * (a - 1.7).sin(), 0.25); p.roll = (a - 0.85).sin() * 0.14; p.squash += 0.02 * (a - 0.85).cos();
        }
        13 => {  // «моталка» перед собой
            let a = beat * TAU; let h = -0.10 + 0.16 * (beat * PI / 4.0).sin();
            hands(p, -0.24, h + 0.13 * a.sin(), 0.78 + 0.13 * a.cos(), 0.24, h - 0.13 * a.sin(), 0.78 - 0.13 * a.cos()); p.yaw += smooth * 0.22;
        }
        14 => {  // оборот на первые два удара фразы, потом поклон руками
            let u = at / 1.8; p.yaw += whirl(u.min(1.0)) * if hash(s.seed ^ i as u32 / 4) & 1 == 0 { 1.0 } else { -1.0 };
            let o = (u * PI).sin().max(0.0) * if u < 1.0 { 1.0 } else { 0.0 };
            hands(p, -0.86 - 0.12 * o, -0.10 + 0.34 * o, 0.30, 0.86 + 0.12 * o, -0.10 + 0.34 * o, 0.30);
        }
        15 => { let q = land * 0.20; hands(p, -0.70, 0.46 + q, 0.32, 0.70, 0.46 + q, 0.32); p.pitch -= 0.07; p.look_y = 0.4; }
        16 => {  // руки скрещены, корпус отклоняется на два удара
            let q = -(beat * PI / 2.0).cos(); p.roll = q * 0.15 * tilt; p.x = q * 0.07; p.y = 0.0; p.squash = 1.0 - land * 0.10;
            hands(p, -0.12, -0.20, 0.90, 0.12, -0.27, 0.93); p.pitch -= 0.06;
        }
        17 => {  // «йоу»: руки вперёд-вниз по очереди
            let q = tap; hand(p, odd, 0.84 - 0.36 * q, -0.30 + 0.34 * q, 0.34 + 0.52 * q); hand(p, !odd, 0.84, -0.30, 0.34); p.pitch += land * 0.10; p.y *= 0.5; p.yaw += -sg * 0.16 * q;
        }
        18 => {  // дэб на третий удар
            let q = at % 4.0; let u = ease((q - 1.8) / 0.25) * (1.0 - ease((q - 3.5) / 0.4));
            let d = if (at / 4.0) as i32 % 2 == 0 { 1.0 } else { -1.0 }; let left = d < 0.0;
            hand(p, left, 0.84 - 1.00 * u, -0.10 + 0.34 * u, 0.42 + 0.42 * u); hand(p, !left, 0.84 + 0.12 * u, -0.10 + 0.72 * u, 0.42 - 0.24 * u);
            p.pitch += 0.20 * u; p.roll = p.roll * (1.0 - u) - d * 0.17 * u; p.yaw -= d * 0.20 * u;
        }
        19 => {  // волна корпусом снизу вверх
            let a = beat * PI; p.pitch += a.sin() * 0.14; p.squash = 1.0 + 0.055 * (a + 0.9).sin(); p.y = 0.02; p.roll = smooth * 0.05;
            hands(p, -0.84, -0.18 + 0.14 * (a - 0.6).sin(), 0.38, 0.84, -0.18 + 0.14 * (a - 0.6).sin(), 0.38);
        }
        20 => {  // головой вниз точно в удар, «коза» вверх
            let q = (-(b * 4.5)).exp().max(ease((b - 0.72) / 0.28));
            p.pitch += 0.36 * q - 0.12; p.y *= 0.45; p.roll *= 0.5; let v = (beat / 4.0).fract(); let k = ease(v * 6.0); let l = if (beat / 4.0) as i64 % 2 != 0 { k } else { 1.0 - k };
            for (left, u) in [(true, l), (false, 1.0 - l)] { hand(p, left, 0.78, -0.30 + (0.86 + 0.10 * land) * u, 0.44 - 0.08 * u); } p.hat_y += 0.03 * land; p.ear_l += 0.18 * q; p.ear_r += 0.18 * q;
        }
        21 => {  // воображаемая гитара: левая на грифе, правая бьёт по струнам дважды за удар
            let q = if half < 0.5 { ease(half * 2.0) } else { 1.0 - ease(half * 2.0 - 1.0) };
            let neck = ((beat / 2.0).floor() as i64 % 3) as f32 * 0.07;
            hands(p, -0.86 + neck, 0.02 + neck * 0.6, 0.62, 0.20, -0.14 - 0.24 * q, 0.92); p.pitch -= 0.07 + 0.06 * (beat * PI / 4.0).sin(); p.roll = -0.10 + side * 0.04; p.yaw += 0.14;
        }
        22 => { let q = ease(b * 3.0) * (1.0 - ease((b - 0.7) * 3.0)); hand(p, odd, 0.72 - 0.08 * q, -0.18 + 0.90 * q, 0.50 - 0.10 * q); hand(p, !odd, 0.72, -0.18, 0.50); p.y = hop * 0.17 * amp * jump; }
        23 => {  // барабаны восьмыми, на четвёртый удар — тарелка
            let e = (beat * 2.0).floor() as i64; let q = ease(half * 4.0) * (1.0 - ease((half - 0.35) / 0.6)); let crash = if i as i64 % 4 == 3 { ease(b * 5.0) * (1.0 - ease((b - 0.75) * 4.0)) } else { 0.0 };
            for (left, on) in [(true, e % 2 == 0), (false, e % 2 != 0)] {
                let hit = if on { q } else { 0.0 };
                hand(p, left, 0.42 + 0.32 * crash, 0.06 + 0.34 * crash - 0.26 * hit, 0.76);
            }
            p.pitch += 0.05 * q; p.y *= 0.4;
        }
        24 => {  // бег на месте
            let q = (beat * TAU).sin(); p.y = 0.03 + 0.05 * q.abs(); p.foot_l = up(q) * 0.20; p.foot_r = up(-q) * 0.20; p.roll = q * 0.05; p.pitch += 0.06;
            hands(p, -0.70, -0.16 + q * 0.24, 0.50 - q * 0.18, 0.70, -0.16 - q * 0.24, 0.50 + q * 0.18); p.x = (beat * PI / 8.0).sin() * 0.14;
        }
        25 => { let q = 1.0 - land; hands(p, -0.58, 0.36 + 0.32 * q, 0.34, 0.58, 0.36 + 0.32 * q, 0.34); p.y = hop * 0.13 * amp * jump; p.look_y = 0.3; }
        26 => {  // робот: поза на удар, между ударами неподвижен
            let n = hash(i as u32 ^ s.seed); let q = ease(b / 0.16); let m = hash((i as u32).wrapping_sub(1) ^ s.seed);
            let pose = |n: u32| -> [f32; 6] { [[-0.9, 0.42, -0.42], [-0.9, -0.42, 0.42], [-0.45, 0.02, 0.02], [-0.86, -0.42, -0.42]][n as usize % 4].iter().copied().chain([(n >> 4 & 1) as f32 * 0.5 - 0.25, (n >> 6 & 1) as f32 * 0.16 - 0.08, 0.0]).collect::<Vec<_>>().try_into().unwrap_or([0.0; 6]) };
            let (o, a) = (pose(m), pose(n)); let v: Vec<f32> = o.iter().zip(a).map(|(x, y)| x + (y - x) * q).collect();
            hands(p, v[0], v[1], 0.42, -v[0], v[2], 0.42); p.yaw += v[3]; p.roll = v[4]; p.y = 0.0; p.squash = 1.0; p.foot_l = 0.0; p.foot_r = 0.0;
        }
        27 => {  // рейв: руки рисуют «коробки»
            let e = beat.floor() as i64 % 4; let q = ease(b / 0.30); let pt = [(0.30, 0.44), (0.72, 0.44), (0.72, -0.16), (0.30, -0.16)];
            let (o, a) = (pt[((e + 3) % 4) as usize], pt[e as usize]); let (x, y) = (o.0 + (a.0 - o.0) * q, o.1 + (a.1 - o.1) * q);
            hands(p, -x, y, 0.66, x, y, 0.66); p.yaw += smooth * 0.14;
        }
        28 => {  // большой прыжок на два удара, руки вверх
            let u = (beat / 2.0).fract(); let q = up((u * 1.25 - 0.12).min(1.0) * PI).sin().max(0.0);
            p.y = q * 0.30 * amp * jump; p.squash = 1.0 - 0.12 * (-(u * 11.0)).exp() - 0.08 * ease((u - 0.90) * 10.0) + 0.05 * q; p.roll *= 0.4;
            hands(p, -0.74 - 0.10 * q, -0.10 + 0.72 * q, 0.30, 0.74 + 0.10 * q, -0.10 + 0.72 * q, 0.30); p.foot_l = q * 0.08; p.foot_r = q * 0.08;
        }
        29 => {  // прыжок с оборотом — на первый такт фразы
            let u = at / 2.0; let q = if u < 1.0 { (u * PI).sin() } else { 0.0 };
            if u < 1.0 { p.yaw += whirl(u); p.y = q * 0.30 * amp * jump; }
            hands(p, -0.90, -0.06 + 0.50 * q + if u >= 1.0 { 0.36 * (1.0 - land) } else { 0.0 }, 0.24, 0.90, -0.06 + 0.50 * q + if u >= 1.0 { 0.36 * (1.0 - land) } else { 0.0 }, 0.24);
        }
        30 => {  // топот
            p.y = 0.0; p.foot_l = up(side) * hop * 0.30; p.foot_r = up(-side) * hop * 0.30; p.roll = side * 0.16 * tilt; p.squash = 1.0 - land * 0.12;
            hands(p, -0.86, -0.12 + 0.22 * up(side), 0.44, 0.86, -0.12 + 0.22 * up(-side), 0.44);
        }
        31 => {  // звёздочка
            let q = hop; p.y = q * 0.18 * amp * jump; hands(p, -0.66 - 0.30 * q, -0.40 + 0.90 * q, 0.30, 0.66 + 0.30 * q, -0.40 + 0.90 * q, 0.30); p.foot_l = q * 0.10; p.foot_r = q * 0.10; p.roll *= 0.3;
        }
        32 => {  // разгон: присел, дрожит, руки поднимаются — ждёт припев
            let u = ease(s.held / 7.0); let q = (beat * TAU * 2.0).sin();
            p.y = 0.0; p.x = q * 0.012 * (0.4 + u); p.squash = 0.97 - 0.09 * u + 0.012 * q; p.roll = 0.0; p.foot_l = up(q) * 0.05; p.foot_r = up(-q) * 0.05;
            hands(p, -0.52 - 0.22 * u, -0.40 + 0.70 * u + q * 0.02, 0.62 - 0.2 * u, 0.52 + 0.22 * u, -0.40 + 0.70 * u - q * 0.02, 0.62 - 0.2 * u); p.look_y = 0.2 + 0.6 * u;
        }
        33 => {  // лунная походка: едет назад, туловищем в сторону движения
            let a = beat * PI / 8.0; let d = a.cos(); p.x = a.sin() * 0.28; p.yaw += (d * 4.0).clamp(-1.0, 1.0) * -0.85; p.y = 0.012; p.pitch += 0.07; p.squash = 1.0; p.roll = 0.0;
            p.foot_l = up(side) * 0.07; p.foot_r = up(-side) * 0.07; hands(p, -0.80, -0.34 + side * 0.12, 0.34 + side * 0.22, 0.80, -0.34 - side * 0.12, 0.34 - side * 0.22);
        }
        34 => {  // мах ногой
            let q = hop; if odd { p.foot_r = 0.24 * q; p.roll = 0.13 * q; } else { p.foot_l = 0.24 * q; p.roll = -0.13 * q; }
            hand(p, odd, 0.76 + 0.16 * q, -0.10 + 0.44 * q, 0.46 - 0.2 * q); hand(p, !odd, 0.76, -0.10, 0.46);
        }
        _ => { p.pitch += land * 0.15 - 0.02; p.y *= 0.4; hands(p, -0.84, -0.32, 0.34, 0.84, -0.32 + 0.05 * land, 0.34); }
    }

    // --- лицо под момент
    let voice = if s.sing != 0 { s.level } else { s.level * 0.55 };
    match (s.style, s.section) {
        (_, QUIET) | (CALM, _) => { let o = beat % 16.0 > 11.0; face(p, if o { 1 } else { 2 }, 0.11, 0.85, 0.04 + voice * 0.35, 0.3); p.blush = 0.45; }
        (_, BUILD) => { face(p, 0, 0.07, 0.2, 0.18 + 0.20 * ease(s.held / 6.0), 0.0); p.eye = 1.06 + 0.10 * ease(s.held / 6.0); p.brow = 0.9; p.brow_y = 0.45; p.brow_l = 0.05; p.brow_r = 0.05; }
        (ROCK, _) => { let shut = s.section == PEAK && beat % 8.0 > 4.0; face(p, if shut { 2 } else { 0 }, 0.15, 0.55, 0.30 + voice * 0.55, 0.7); p.teeth = 0.8; p.brow = 1.0; p.brow_l = 0.42; p.brow_r = 0.42; p.brow_y = -0.12; if !shut { p.lid = 0.14; } }
        (HIPHOP, _) => { face(p, if s.section == PEAK { 1 } else { 0 }, 0.12, 0.7, 0.10 + voice * 0.45, 0.4); if s.section != PEAK { p.lid = 0.34; p.mouth_x = 0.25; } p.brow = 0.7; p.brow_r = 0.25; }
        (_, PEAK) => { face(p, 1, 0.17, 1.0, 0.45 + voice * 0.5, 0.8); p.blush = 0.6; p.teeth = 0.4; }
        _ => { let wink = beat % 16.0 > 15.0; face(p, 1, 0.15, 0.95, 0.18 + voice * 0.55, 0.7); if beat % 16.0 < 8.0 { p.eye_l = 0; p.eye_r = 0; } if wink { p.eye_l = 1; } p.blush = 0.5; }
    }
    p.glow = (s.punch * 0.7 + if s.section == PEAK { 0.25 } else { 0.0 }).min(1.0);
    p.y = p.y.max(0.0);
    id as i32
}

#[cfg(test)]
mod tests {
    use super::*;

    fn pose() -> Pose { unsafe { std::mem::zeroed() } }
    fn step(beat: f32, style: i32, section: i32) -> Step { Step { beat, energy: 0.8, punch: 0.5, level: 0.7, held: beat * 0.5, section, style, seed: 7, skin: 0, sing: 1 } }
    fn nums(p: &Pose) -> [f32; 16] { [p.x, p.y, p.yaw, p.pitch, p.roll, p.squash, p.lx, p.ly, p.lz, p.rx, p.ry, p.rz, p.foot_l, p.foot_r, p.mouth_o, p.eye] }

    #[test]
    fn stays_in_shape() {
        let mut met = [false; MOVES.len()];
        for style in 0..6 {
            for section in 0..4 {
                let mut was: Option<(i32, [f32; 16])> = None;
                for n in 0..60 * 64 {
                    let mut p = pose();
                    p.eye = 1.0;
                    let id = dance(&step(n as f32 / 60.0, style, section), &mut p);
                    met[id as usize] = true;
                    let v = nums(&p);
                    assert!(v.iter().all(|x| x.is_finite()));
                    assert!(p.x.abs() <= 0.34 && (0.0..=0.55).contains(&p.y) && (0.80..=1.12).contains(&p.squash) && p.roll.abs() < 0.40 && p.pitch.abs() < 0.45, "{} {style}/{section}: {v:?}", MOVES[id as usize]);
                    for (x, y, z) in [(p.lx, p.ly, p.lz), (p.rx, p.ry, p.rz)] { assert!(x.abs() <= 1.05 && (-0.62..=0.92).contains(&y) && (0.0..=1.0).contains(&z), "{} рука {x} {y} {z}", MOVES[id as usize]); }
                    // внутри одного движения никто не телепортируется (оборот считаем по кругу)
                    if let Some((last, o)) = was { if last == id {
                        for (k, (a, b)) in v.iter().zip(o).enumerate() {
                            let mut d = (a - b).abs();
                            if k == 2 && d > PI { d = (TAU - d).abs(); }
                            assert!(d < 0.30, "{} рывок {k}: {d} на {}", MOVES[id as usize], n as f32 / 60.0);
                        }
                    } }
                    was = Some((id, v));
                }
            }
        }
        let never: Vec<_> = MOVES.iter().zip(met).filter(|(_, m)| !m).map(|(n, _)| *n).collect();
        assert!(never.is_empty(), "не танцуют никогда: {never:?}");
    }

    #[test]
    fn does_not_repeat_and_survives_garbage() {
        for style in 0..6 { for section in [QUIET, VERSE, PEAK] {
            let long = match section { PEAK => 4.0, QUIET => 16.0, _ => 8.0 };
            let ids: Vec<_> = (0..60).map(|n| choose(&step(n as f32 * long + 0.1, style, section)).0).collect();
            assert!(ids.windows(2).all(|w| w[0] != w[1]), "{style}/{section} {ids:?}");
        } }
        for bad in [f32::NAN, f32::INFINITY, -1e9, 3e9] {
            let mut p = pose();
            dance(&Step { beat: bad, energy: bad, punch: bad, level: bad, held: bad, section: 77, style: -4, seed: 0, skin: 999, sing: 3 }, &mut p);
            assert!(nums(&p).iter().all(|x| x.is_finite()), "{bad}");
        }
    }

    /// Искусственная песня: тихо → куплет → разгон без баса → припев.
    fn song(t: f32, bpm: f32) -> ([f32; BANDS], f32, i32) {
        let part = if t < 14.0 { QUIET } else if t < 40.0 { VERSE } else if t < 47.0 { BUILD } else if t < 66.0 { PEAK } else { VERSE };
        let b = (t * bpm / 60.0).fract();
        let kick = (-b * 6.0).exp();
        let mut v = [0f32; BANDS];
        for (i, x) in v.iter_mut().enumerate() {
            let noise = (hash((t * 40.0) as u32 * 64 + i as u32) % 100) as f32 / 1000.0;
            let (low, high) = (i < 18, i > 40);
            *x = noise + match part {
                QUIET => if low { 0.12 } else if high { 0.04 } else { 0.16 },
                VERSE => if low { 0.28 + 0.25 * kick } else if high { 0.20 } else { 0.32 },
                BUILD => if low { 0.06 } else if high { 0.24 + (t - 40.0) * 0.02 } else { 0.30 },
                _ => if low { 0.45 + 0.35 * kick } else if high { 0.42 } else { 0.48 },
            };
        }
        (v, match part { QUIET => 0.34, VERSE => 0.62, BUILD => 0.58, _ => 0.84 }, part)
    }

    #[test]
    fn hears_the_moment() {
        let mut f = Feel::new();
        let (mut right, mut all, mut changes, mut last) = (0, 0, 0, -1);
        let mut miss = [0; 16];
        for n in 0..30 * 80 {
            let t = n as f32 / 30.0;
            let (b, l, part) = song(t, 124.0);
            let m = listen(&mut f, &b, l, 124.0, 1.0 / 30.0, -1, -1);
            if m.section != last { changes += 1; last = m.section; }
            // первые секунды песни и 2 секунды после смены — на раздумья
            let settled = t > 16.0 && [14.0, 40.0, 47.0, 66.0].iter().all(|c| t < *c || t > c + 3.0);
            if settled { all += 1; if m.section == part { right += 1; } else { let k = (part * 4 + m.section) as usize; miss[k] += 1; } }
        }
        println!("угадал {right} из {all}, смен {changes}");
        assert!(right as f32 / all as f32 > 0.75, "угадал {right} из {all}: {miss:?}");
        assert!(changes <= 9, "мечется: {changes}");
        let mut quiet = Feel::new();
        for _ in 0..200 { assert_eq!(listen(&mut quiet, &[f32::NAN; BANDS], f32::NAN, 0.0, 0.03, -1, 4).style, HIPHOP); }
        assert_eq!(quiet.section, QUIET);
    }
}
