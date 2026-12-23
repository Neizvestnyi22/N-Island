//! Речь в звуке: когда человек заговорил и замолчал, и что вообще слышно в записи — речь, музыка или тишина.
//! Вход — моно 16 кГц, 16 бит: такой звук ждут и распознаватели.

const RATE: usize = 16000;
const FRAME: usize = 320; // 20 мс

/// Следит за микрофоном по кадрам 20 мс. Порог сам подстраивается под шум комнаты.
pub struct Vad { rest: Vec<i16>, floor: f32, prev: f32, high: f32, low: f32, run: i32, quiet: i32, speaking: bool, level: f32, seen: u32 }

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Voice {
    /// Громкость 0…1 для индикатора.
    pub level: f32,
    pub speaking: i32,
    /// Сколько миллисекунд тихо после речи.
    pub quiet: i32,
}

struct Shape { rms: f32, cross: f32, low: f32 }

fn shape(f: &[i16], prev: &mut f32, high: &mut f32, low: &mut f32) -> Shape {
    let (mut sum, mut deep, mut cross, mut last) = (0.0f32, 0.0f32, 0, 0.0f32);
    for &s in f {
        let x = s as f32 / 32768.0;
        // гул сети и стук по столу ниже 100 Гц речью не считаем
        *high = 0.961 * (*high + x - *prev);
        *prev = x;
        *low += 0.32 * (*high - *low);
        sum += *high * *high;
        deep += *low * *low;
        if (*high >= 0.0) != (last >= 0.0) { cross += 1; }
        last = *high;
    }
    let n = f.len() as f32;
    Shape { rms: (sum / n).sqrt(), cross: cross as f32 / n, low: if sum > 1e-9 { deep / sum } else { 0.0 } }
}

impl Default for Vad { fn default() -> Self { Self::new() } }
impl Vad {
    pub fn new() -> Vad { Vad { rest: Vec::new(), floor: 0.004, prev: 0.0, high: 0.0, low: 0.0, run: 0, quiet: 0, speaking: false, level: 0.0, seen: 0 } }
    pub fn push(&mut self, x: &[i16]) -> Voice {
        self.rest.extend_from_slice(x);
        let mut at = 0;
        while self.rest.len() - at >= FRAME {
            let s = shape(&self.rest[at..at + FRAME], &mut self.prev, &mut self.high, &mut self.low);
            at += FRAME;
            self.seen += 1;
            // шум комнаты: вниз сразу, вверх медленно; первые полсекунды привыкаем быстрее
            let up = if self.seen < 25 { 1.05 } else if self.speaking { 1.001 } else { 1.012 };
            self.floor = if s.rms < self.floor { self.floor * 0.8 + s.rms * 0.2 } else { (self.floor * up).min(s.rms) }.clamp(0.0004, 0.05);
            let gate = (self.floor * if self.speaking { 2.0 } else { 3.2 }).max(0.0035);
            // шипение — много переходов через ноль и мало низа; голос — наоборот
            let voiced = s.rms > gate && (s.cross < 0.28 || s.low > 0.3);
            self.run = if voiced { (self.run + 1).min(12) } else { (self.run - 1).max(0) };
            if voiced && self.speaking { self.quiet = 0; } else { self.quiet = (self.quiet + 20).min(600_000); }
            if !self.speaking && self.run >= 4 { self.speaking = true; self.quiet = 0; }
            if self.speaking && self.quiet >= 450 { self.speaking = false; self.run = 0; }
            let want = (s.rms * 9.0).sqrt().min(1.0);
            self.level += (want - self.level) * if want > self.level { 0.5 } else { 0.15 };
        }
        self.rest.drain(..at);
        Voice { level: self.level, speaking: self.speaking as i32, quiet: self.quiet }
    }
}

/// Что слышно в готовой записи.
#[repr(C)]
#[derive(Clone, Copy, Default, Debug)]
pub struct Sound { pub seconds: f32, pub db: f32, pub silence: f32, pub speech: f32, pub music: f32, pub bpm: f32, pub beat: f32 }

pub fn describe(x: &[i16]) -> Sound {
    let mut out = Sound { seconds: x.len() as f32 / RATE as f32, db: -96.0, ..Default::default() };
    let (mut p, mut h, mut l) = (0.0, 0.0, 0.0);
    let env: Vec<Shape> = x.chunks_exact(FRAME).map(|f| shape(f, &mut p, &mut h, &mut l)).collect();
    if env.is_empty() { return out; }
    let loud: Vec<f32> = env.iter().map(|s| s.rms).filter(|r| *r > 0.0025).collect();
    out.silence = 1.0 - loud.len() as f32 / env.len() as f32;
    if loud.is_empty() { return out; }
    out.db = 20.0 * (loud.iter().map(|r| r * r).sum::<f32>() / loud.len() as f32).sqrt().max(1e-5).log10();

    // Речь — слоги и паузы: в секунде много тихих кадров и громкость качается. Музыка ровнее и держит долю.
    let (mut speech, mut music, mut heard) = (0.0f32, 0.0f32, 0.0f32);
    for w in env.chunks(50) {
        if w.len() < 25 { continue; }
        let mean = w.iter().map(|s| s.rms).sum::<f32>() / w.len() as f32;
        if mean < 0.0025 { continue; }
        heard += 1.0;
        let gaps = w.iter().filter(|s| s.rms < mean * 0.5).count() as f32 / w.len() as f32;
        let c = w.iter().map(|s| s.cross).sum::<f32>() / w.len() as f32;
        let swing = (w.iter().map(|s| (s.cross - c).powi(2)).sum::<f32>() / w.len() as f32).sqrt();
        let talk = ((gaps - 0.14) / 0.2).clamp(0.0, 1.0) * 0.65 + ((swing - 0.02) / 0.05).clamp(0.0, 1.0) * 0.35;
        speech += talk;
        music += 1.0 - talk;
    }
    if heard > 0.0 { out.speech = speech / heard; out.music = music / heard; }

    // Темп: где огибающая повторяет сама себя
    let on: Vec<f32> = env.windows(2).map(|w| (w[1].rms - w[0].rms).max(0.0)).collect();
    if on.len() > 200 {
        let mean = on.iter().sum::<f32>() / on.len() as f32;
        let zero = on.iter().map(|v| (v - mean).powi(2)).sum::<f32>().max(1e-9);
        let at = |lag: f32| {
            let (i, f) = (lag as usize, lag.fract());
            on.iter().enumerate().skip(i + 1).map(|(k, v)| (v - mean) * ((on[k - i] - mean) * (1.0 - f) + (on[k - i - 1] - mean) * f)).sum::<f32>() / zero
        };
        let (mut best, mut score) = (0.0, 0.0);
        let mut bpm = 62.0f32;
        while bpm <= 186.0 {
            let lag = 3000.0 / bpm; // кадров по 20 мс в одной доле
            // повтор через две и четыре доли отличает настоящий темп от случайного совпадения
            let s = (at(lag) + 0.7 * at(lag * 2.0) + 0.5 * at(lag * 4.0)) * (1.0 - ((bpm / 118.0).ln().abs() * 0.35));
            if s > score { score = s; best = bpm; }
            bpm += 0.5;
        }
        out.beat = (score / 1.6).clamp(0.0, 1.0);
        if out.beat > 0.18 { out.bpm = best; }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    struct Rng(u32);
    impl Rng { fn next(&mut self) -> f32 { self.0 ^= self.0 << 13; self.0 ^= self.0 >> 17; self.0 ^= self.0 << 5; self.0 as f32 / u32::MAX as f32 * 2.0 - 1.0 } }

    /// «Речь»: слоги 5 раз в секунду, голос с основным тоном и шипящими между ними.
    fn talk(sec: f32, gain: f32, r: &mut Rng) -> Vec<i16> {
        (0..(sec * RATE as f32) as usize).map(|i| {
            let t = i as f32 / RATE as f32;
            let syl = (t * 4.6).fract();
            let v = if syl < 0.55 { (0..8).map(|k| (std::f32::consts::TAU * (130.0 + 20.0 * (t * 2.0).sin()) * (k + 1) as f32 * t).sin() / (k + 1) as f32).sum::<f32>() * (syl / 0.55 * 3.14).sin() } else if syl < 0.7 { r.next() * 0.25 } else { 0.0 };
            ((v * gain + r.next() * 0.001) * 32767.0).clamp(-32768.0, 32767.0) as i16
        }).collect()
    }
    fn hiss(sec: f32, gain: f32, r: &mut Rng) -> Vec<i16> { (0..(sec * RATE as f32) as usize).map(|_| (r.next() * gain * 32767.0) as i16).collect() }
    fn song(sec: f32, bpm: f32, r: &mut Rng) -> Vec<i16> {
        (0..(sec * RATE as f32) as usize).map(|i| {
            let t = i as f32 / RATE as f32;
            let b = (t * bpm / 60.0).fract() * 60.0 / bpm;
            let chord = [220.0, 277.2, 329.6].iter().map(|f| (std::f32::consts::TAU * f * t).sin()).sum::<f32>() * 0.09;
            ((chord + (std::f32::consts::TAU * 60.0 * b).sin() * (-b * 14.0).exp() * 0.35 + r.next() * (-b * 60.0).exp() * 0.2) * 32767.0) as i16
        }).collect()
    }

    #[test]
    fn hears_start_and_end() {
        let mut r = Rng(7);
        for gain in [0.05, 0.3] {
            let mut v = Vad::new();
            let mut x = hiss(1.2, 0.002, &mut r);
            let from = x.len(); x.extend(talk(2.0, gain, &mut r)); let to = x.len(); x.extend(hiss(1.5, 0.002, &mut r));
            let (mut start, mut end) = (None, None);
            for (i, c) in x.chunks(800).enumerate() {
                let o = v.push(c);
                if o.speaking == 1 && start.is_none() { start = Some(i * 800); }
                if o.speaking == 0 && start.is_some() && end.is_none() { end = Some(i * 800); }
            }
            let (s, e) = (start.expect("не услышал"), end.expect("не заметил конца"));
            assert!(s >= from && s < from + RATE / 4, "начало {s} вместо {from}");
            assert!(e > to - RATE / 4 && e < to + RATE * 7 / 10, "конец {e} вместо {to}");
        }
    }

    #[test]
    fn noise_is_not_speech() {
        let mut r = Rng(3);
        for g in [0.001, 0.01, 0.04] {
            let mut v = Vad::new();
            v.push(&hiss(1.0, g, &mut r));
            let on = hiss(4.0, g, &mut r).chunks(320).filter(|c| v.push(c).speaking == 1).count();
            assert!(on < 6, "шум {g}: {on} кадров приняты за речь");
        }
    }

    #[test]
    fn tells_apart() {
        let mut r = Rng(11);
        let s = describe(&talk(8.0, 0.2, &mut r));
        assert!(s.speech > 0.6, "{s:?}");
        for bpm in [92.0, 124.0, 140.0] {
            let m = describe(&song(12.0, bpm, &mut r));
            assert!(m.music > 0.6, "{m:?}");
            assert!((m.bpm - bpm).abs() < 3.0, "{bpm}: {m:?}");
        }
        assert!(describe(&hiss(3.0, 0.0005, &mut r)).silence > 0.95);
        assert_eq!(describe(&[]).seconds, 0.0);
    }
}
