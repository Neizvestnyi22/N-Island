//! Слух: момент песни и вид музыки (dance::listen), тональность и карта песни.
//! Тональность — по силе двенадцати нот за всё время, что песня играет; карта — где куплет, а где припев.

use crate::dance::{self, BANDS, Feel, Mood};
use std::f32::consts::TAU;

const SLOW: usize = 4096;          // окно прореженного звука: ~0,7 с при 6 кГц — соседние ноты уже различимы
const LOW: usize = 45;             // первая нота окна: ля большой октавы, 110 Гц
const NOTES: usize = 48;

pub struct Ear {
    feel: Feel,
    ring: Vec<f32>, at: usize, filled: usize,
    lp: [f32; 4], every: usize, left: usize, rate: f32,
    window: Vec<f32>, coeff: [f32; NOTES],
    chroma: [f32; 12], heard: f32, wait: f32, key: i32, sure: f32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Heard {
    pub mood: Mood,
    /// Насколько песня «полная» сейчас, 0…1 — из этого собирается карта.
    pub full: f32,
    /// 0…11 — мажор от до, 12…23 — минор от до, −1 — пока неясно.
    pub key: i32,
    pub sure: f32,
}

impl Ear {
    pub fn new() -> Ear {
        Ear {
            feel: blank(), ring: vec![0.0; SLOW], at: 0, filled: 0, lp: [0.0; 4], every: 8, left: 0, rate: 0.0,
            window: (0..SLOW).map(|i| 0.5 - 0.5 * (TAU * i as f32 / SLOW as f32).cos()).collect(), coeff: [0.0; NOTES],
            chroma: [0.0; 12], heard: 0.0, wait: 0.0, key: -1, sure: 0.0,
        }
    }

    /// Новая песня.
    pub fn reset(&mut self) { self.feel = blank(); self.chroma = [0.0; 12]; self.heard = 0.0; self.wait = 0.0; self.key = -1; self.sure = 0.0; self.filled = 0; }

    pub fn push(&mut self, x: &[f32], rate: i32) {
        if !(8000..=384_000).contains(&rate) { return; }
        if self.rate != rate as f32 {
            self.rate = rate as f32;
            self.every = (rate as usize / 6000).max(1);
            self.filled = 0;
            let slow = self.rate / self.every as f32;
            for (i, c) in self.coeff.iter_mut().enumerate() { *c = 2.0 * (TAU * 440.0 * 2f32.powf((LOW + i) as f32 / 12.0 - 69.0 / 12.0) / slow).cos(); }
        }
        // четыре одинаковых звена: выше 2 кГц почти ничего не проходит, поэтому прореживать можно без призвуков
        let k = 1.0 - (-TAU * 1900.0 / self.rate).exp();
        for &v in x {
            let mut v = if v.is_finite() { v.clamp(-4.0, 4.0) } else { 0.0 };
            for s in &mut self.lp { *s += (v - *s) * k; v = *s; }
            if self.left == 0 {
                self.left = self.every;
                self.ring[self.at] = v;
                self.at = (self.at + 1) % SLOW;
                self.filled = (self.filled + 1).min(SLOW);
            }
            self.left -= 1;
        }
    }

    pub fn hear(&mut self, bands: &[f32; BANDS], level: f32, bpm: f32, dt: f32, hint: i32, genre: i32) -> Heard {
        let mood = dance::listen(&mut self.feel, bands, level, bpm, dt, hint, genre);
        self.wait += dt.clamp(0.0, 0.25);
        if self.wait > 0.4 && self.filled == SLOW && level > 0.25 {
            self.wait = 0.0;
            self.notes();
            self.name();
        }
        Heard { mood, full: self.feel.full(), key: self.key, sure: self.sure }
    }

    /// Сила каждой ноты в окне (алгоритм Гёрцеля: полный спектр тут не нужен).
    fn notes(&mut self) {
        let mut power = [0f32; NOTES];
        for (p, &c) in power.iter_mut().zip(&self.coeff) {
            let (mut a, mut b) = (0f32, 0f32);
            let mut i = 0;
            for &v in self.ring[self.at..].iter().chain(&self.ring[..self.at]) {
                let s = v * self.window[i] + c * a - b;
                b = a; a = s; i += 1;
            }
            *p = (a * a + b * b - c * a * b).max(0.0).sqrt();
        }
        // нота настоящая, если она громче соседних полутонов: так барабаны и шум почти не считаются
        let mut now = [0f32; 12];
        for i in 1..NOTES - 1 {
            let peak = power[i] - 0.5 * (power[i - 1] + power[i + 1]);
            if peak > 0.0 && power[i] >= power[i - 1] && power[i] >= power[i + 1] { now[(LOW + i) % 12] += peak.sqrt(); }
        }
        let sum: f32 = now.iter().sum();
        if sum < 1e-3 { return; }
        for (c, n) in self.chroma.iter_mut().zip(now) { *c += n / sum; }
        self.heard += 1.0;
    }

    fn name(&mut self) {
        if self.heard < 20.0 { return; }
        // профили Крумхансл — Кесслера: какие ноты и насколько часто звучат в мажоре и миноре
        const MAJOR: [f32; 12] = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
        const MINOR: [f32; 12] = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];
        let mean = self.chroma.iter().sum::<f32>() / 12.0;
        let mut score = [0f32; 24];
        for (k, s) in score.iter_mut().enumerate() {
            let p = if k < 12 { &MAJOR } else { &MINOR };
            let pm = p.iter().sum::<f32>() / 12.0;
            let (mut xy, mut xx, mut yy) = (0f32, 0f32, 0f32);
            for n in 0..12 {
                let (x, y) = (self.chroma[(n + k) % 12] - mean, p[n] - pm);
                xy += x * y; xx += x * x; yy += y * y;
            }
            *s = xy / (xx * yy).sqrt().max(1e-9);
        }
        let best = (0..24).max_by(|&a, &b| score[a].total_cmp(&score[b])).unwrap_or(0);
        let next = (0..24).filter(|&k| k != best).map(|k| score[k]).fold(-1.0, f32::max);
        self.sure = ((score[best] - 0.45) * 1.2 + (score[best] - next) * 4.0).clamp(0.0, 1.0);
        self.key = if score[best] > 0.55 { best as i32 } else { -1 };
    }
}

fn blank() -> Feel { Feel::new() }

/// Карта целой песни по накопленной «полноте» (0 — кусок ещё не слышали). Пишет 1 + момент, 0 — неизвестно.
/// Видна вся песня сразу, поэтому точнее, чем на слух по ходу. false — послушали слишком мало или песня вся ровная.
pub fn parts(full: &[u8], seconds: f32, out: &mut [u8]) -> bool {
    out.fill(0);
    let known = full.iter().filter(|v| **v > 0).count();
    if full.len() < 16 || out.len() != full.len() || known * 10 < full.len() * 7 || !(40.0..=1500.0).contains(&seconds) { return false; }
    // дырки (перематывали) — ближайшим известным значением
    let mut v: Vec<f32> = full.iter().map(|x| *x as f32).collect();
    for i in 0..v.len() {
        if full[i] == 0 { if let Some(d) = (1..v.len()).find(|d| (i >= *d && full[i - d] > 0) || full.get(i + d).is_some_and(|x| *x > 0)) { v[i] = if i >= d && full[i - d] > 0 { full[i - d] } else { full[i + d] } as f32; } }
    }
    let bin = seconds / v.len() as f32;
    let r = (3.0 / bin).round().max(1.0) as usize;
    let soft: Vec<f32> = (0..v.len()).map(|i| { let s = &v[i.saturating_sub(r)..(i + r + 1).min(v.len())]; let mut s = s.to_vec(); s.sort_by(f32::total_cmp); s[s.len() / 2] }).collect();
    let mut sorted = soft.clone();
    sorted.sort_by(f32::total_cmp);
    let q = |p: f32| sorted[((sorted.len() - 1) as f32 * p) as usize];
    let (low, high) = (q(0.10), q(0.92));
    if high < 1.0 || (high - low) / high < 0.10 { return false; }
    // порог между куплетом и припевом — там, где значения делятся на две самые непохожие группы (способ Оцу), тишину заранее убрали
    let loud: Vec<f32> = sorted.iter().copied().filter(|x| *x > high * 0.62).collect();
    let mut cut = (0.0, high * 0.9);
    for i in loud.len() / 8..loud.len() * 7 / 8 {
        let (a, b) = loud.split_at(i);
        if a.is_empty() || b.is_empty() { continue; }
        let m = |x: &[f32]| x.iter().sum::<f32>() / x.len() as f32;
        let gap = m(b) - m(a);
        let s = gap * gap * a.len() as f32 * b.len() as f32;
        if s > cut.0 { cut = (s, b[0]); }
    }
    for (o, x) in out.iter_mut().zip(&soft) { *o = 1 + if *x >= cut.1 { dance::PEAK } else if *x < high * 0.62 { dance::QUIET } else { dance::VERSE } as u8; }
    // куски короче семи секунд — случайность: отдаём их соседу слева
    let short = (7.0 / bin).ceil() as usize;
    let mut i = 0;
    while i < out.len() {
        let j = (i..out.len()).find(|&j| out[j] != out[i]).unwrap_or(out.len());
        if j - i < short && i > 0 { let left = out[i - 1]; out[i..j].fill(left); }
        i = j;
    }
    let peak = out.iter().filter(|x| **x == 1 + dance::PEAK as u8).count();
    peak > 0 && peak < out.len() * 85 / 100
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Простая гармония: аккорды по полтора такта, у каждой ноты три обертона и немного шума.
    fn key_of(chords: &[[i32; 3]]) -> (i32, f32) {
        let mut ear = Ear::new();
        let rate = 48000;
        let mut out = Heard::default();
        for sec in 0..24 {
            let c = chords[sec / 2 % chords.len()];
            let x: Vec<f32> = (0..rate).map(|i| {
                let t = (sec * rate + i) as f32 / rate as f32;
                let mut v = ((i * 7919 + 13) % 1000) as f32 / 1000.0 * 0.05;
                for n in c { let f = 440.0 * 2f32.powf((n - 69) as f32 / 12.0); for h in 1..4 { v += (TAU * (f * h as f32 * t).fract()).sin() * 0.12 / h as f32; } }
                v
            }).collect();
            for part in x.chunks(480 * 5) { ear.push(part, rate as i32); out = ear.hear(&[0.4; BANDS], 0.7, 120.0, 0.05, -1, -1); }
        }
        (out.key, out.sure)
    }

    #[test]
    fn names_the_key() {
        // до мажор: C G Am F; ля минор: Am Dm E Am; фа-диез минор: F#m D A C#
        assert_eq!(key_of(&[[60, 64, 67], [55, 59, 62], [57, 60, 64], [53, 57, 60]]).0, 0);
        assert_eq!(key_of(&[[57, 60, 64], [62, 65, 69], [64, 68, 71], [57, 60, 64]]).0, 12 + 9);
        assert_eq!(key_of(&[[54, 57, 61], [59, 62, 66], [61, 65, 68], [54, 57, 61]]).0, 12 + 6);
    }

    #[test]
    fn draws_the_map() {
        // вступление, куплет, припев, куплет, припев, конец; один кусок не слышали
        let mut full = [0u8; 140];
        for (i, v) in full.iter_mut().enumerate() { *v = match i { 0..=9 => 40, 10..=39 => 118, 40..=64 => 146, 65..=89 => 120, 90..=124 => 148, _ => 60 } + (i * 7 % 9) as u8; }
        full[50] = 0; full[51] = 0; full[20] = 175;
        let mut map = [0u8; 140];
        assert!(parts(&full, 210.0, &mut map));
        for (i, want) in [(4, 1), (25, 2), (50, 4), (76, 2), (110, 4), (135, 1)] { assert_eq!(map[i], want, "кусок {i}: {map:?}"); }
        assert!(!parts(&[100; 140], 210.0, &mut map), "ровная запись — карты нет");
        let mut some = full; some[..60].fill(0);
        assert!(!parts(&some, 210.0, &mut map), "мало послушали");
    }

    /// Час работы без сбоев: мусор на входе не ломает.
    #[test]
    fn survives_garbage() {
        let mut ear = Ear::new();
        ear.push(&[f32::NAN, f32::INFINITY, 1e30], 48000);
        ear.push(&[0.5; 100], -5);
        for _ in 0..3000 { ear.push(&[0.3; 480], 44100); let h = ear.hear(&[f32::NAN; BANDS], f32::NAN, f32::NAN, f32::NAN, 9, 9); assert!(h.full.is_finite() && h.sure.is_finite() && h.mood.energy.is_finite()); }
        ear.reset();
        assert_eq!(ear.key, -1);
    }
}
