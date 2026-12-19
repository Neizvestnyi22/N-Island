//! Звук: пакеты WASAPI в кольцевой буфер и спектр по полосам.

use std::cell::RefCell;

/// Возвращает новую позицию в кольце; None — незнакомый формат.
pub fn samples(data: &[u8], ch: usize, block: usize, kind: i32, ring: &mut [f32], mut pos: usize) -> Option<usize> {
    let size = match kind {
        1 | 4 => 4,
        2 => 2,
        3 => 3,
        _ => return None,
    };
    let used = ch.min(2);
    if used * size > block {
        return None;
    }
    let read = |s: &[u8]| -> f32 {
        match kind {
            1 => f32::from_le_bytes([s[0], s[1], s[2], s[3]]),
            2 => i16::from_le_bytes([s[0], s[1]]) as f32 / 32768.0,
            3 => i32::from_le_bytes([0, s[0], s[1], s[2]]) as f32 / 2_147_483_648.0,
            _ => i32::from_le_bytes([s[0], s[1], s[2], s[3]]) as f32 / 2_147_483_648.0,
        }
    };
    let n = ring.len() / 2;
    let (a, b) = ring.split_at_mut(n);
    let k = 1.0 / used as f32;
    for frame in data.chunks_exact(block) {
        let mut v = frame.chunks_exact(size).take(used).map(read).sum::<f32>() * k;
        if !v.is_finite() {
            v = 0.0; // битый отсчёт от драйвера иначе навсегда испортил бы сглаженные полосы
        }
        a[pos] = v;
        b[pos] = v; // двойной буфер: последние n отсчётов всегда лежат подряд
        pos += 1;
        if pos == n {
            pos = 0;
        }
    }
    Some(pos)
}

/// БПФ вещественного сигнала длины n через комплексное длины n/2.
struct Plan {
    n: usize,
    window: Vec<f32>,
    /// Поворотные множители ступеней подряд: для длины 2 — 1 штука, 4 — 2, 8 — 4…
    cos: Vec<f32>,
    sin: Vec<f32>,
    /// Множители для сборки половинок.
    half: Vec<(f32, f32)>,
    swap: Vec<(u32, u32)>,
    re: Vec<f32>,
    im: Vec<f32>,
}

impl Plan {
    fn new(n: usize) -> Plan {
        use std::f64::consts::TAU;
        let m = n / 2;
        let (mut cos, mut sin) = (Vec::with_capacity(m), Vec::with_capacity(m));
        let mut len = 2;
        while len <= m {
            for k in 0..len / 2 {
                let a = -TAU * k as f64 / len as f64;
                cos.push(a.cos() as f32);
                sin.push(a.sin() as f32);
            }
            len *= 2;
        }
        let bits = m.trailing_zeros();
        let turn = |k: usize| {
            let a = -TAU * k as f64 / n as f64;
            (a.cos() as f32, a.sin() as f32)
        };
        Plan {
            n,
            window: (0..n).map(|i| (0.5 - 0.5 * (TAU * i as f64 / (n - 1) as f64).cos()) as f32).collect(),
            cos,
            sin,
            half: (0..m).map(turn).collect(),
            swap: (0..m as u32).map(|i| (i, i.reverse_bits() >> (32 - bits))).filter(|(i, j)| i < j).collect(),
            re: vec![0.0; m],
            im: vec![0.0; m],
        }
    }

    fn run(&mut self, x: &[f32]) {
        let m = self.n / 2;
        for (i, (v, w)) in x.chunks_exact(2).zip(self.window.chunks_exact(2)).enumerate() {
            self.re[i] = v[0] * w[0];
            self.im[i] = v[1] * w[1];
        }
        for &(i, j) in &self.swap {
            self.re.swap(i as usize, j as usize);
            self.im.swap(i as usize, j as usize);
        }
        let (mut half, mut from) = (1, 0);
        while half < m {
            let (wr, wi) = (&self.cos[from..from + half], &self.sin[from..from + half]);
            for (re, im) in self.re.chunks_exact_mut(half * 2).zip(self.im.chunks_exact_mut(half * 2)) {
                let ((ar, br), (ai, bi)) = (re.split_at_mut(half), im.split_at_mut(half));
                for k in 0..half {
                    let tr = br[k] * wr[k] - bi[k] * wi[k];
                    let ti = br[k] * wi[k] + bi[k] * wr[k];
                    br[k] = ar[k] - tr;
                    bi[k] = ai[k] - ti;
                    ar[k] += tr;
                    ai[k] += ti;
                }
            }
            from += half;
            half *= 2;
        }
    }

    /// Квадрат амплитуды частоты k (0 < k < n/2).
    #[inline]
    fn power(&self, k: usize) -> f32 {
        let m = self.n / 2;
        let (a, b) = (k & (m - 1), (m - k) & (m - 1));
        let (er, ei) = ((self.re[a] + self.re[b]) * 0.5, (self.im[a] - self.im[b]) * 0.5);
        let (or, oi) = ((self.im[a] + self.im[b]) * 0.5, (self.re[b] - self.re[a]) * 0.5);
        let (c, s) = self.half[a];
        let (r, i) = (er + or * c - oi * s, ei + or * s + oi * c);
        r * r + i * i
    }
}

thread_local! {
    static PLAN: RefCell<Option<Plan>> = const { RefCell::new(None) };
}

/// Заполняет `raw` (0…1 на полосу) и возвращает энергию второй половины окна.
pub fn spectrum(x: &[f32], lo: &[i32], hi: &[i32], tilt: &[f64], raw: &mut [f32]) -> f64 {
    let n = x.len();
    PLAN.with_borrow_mut(|slot| {
        if slot.as_ref().is_none_or(|p| p.n != n) {
            *slot = None;
        }
        let plan = slot.get_or_insert_with(|| Plan::new(n));
        plan.run(x);
        let norm = 4.0 / n as f64; // 2/n на одну сторону спектра и ×2 за окно Ханна
        for (b, out) in raw.iter_mut().enumerate() {
            let (from, to) = (lo[b].max(1) as usize, (hi[b].max(0) as usize).min(n / 2));
            let top = (from..to).map(|k| plan.power(k)).fold(0.0f32, f32::max);
            let db = 20.0 * ((top as f64).sqrt() * norm + 1e-9).log10() + tilt[b];
            *out = ((db + 68.0) / 58.0).clamp(0.0, 1.0) as f32;
        }
    });
    x[n / 2..].iter().map(|v| (*v as f64) * (*v as f64)).sum()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn fft_matches_plain_sum() {
        let n = 256;
        let x: Vec<f32> = (0..n).map(|i| ((i * i * 31 % 97) as f32 / 48.0 - 1.0) * 0.8).collect();
        let mut p = Plan::new(n);
        p.run(&x);
        for k in 1..n / 2 {
            let (mut r, mut i) = (0.0f64, 0.0f64);
            for (j, v) in x.iter().enumerate() {
                let a = -std::f64::consts::TAU * (k * j) as f64 / n as f64;
                let v = *v as f64 * p.window[j] as f64;
                r += v * a.cos();
                i += v * a.sin();
            }
            let want = r * r + i * i;
            assert!((p.power(k) as f64 - want).abs() < 1e-3 * want.max(1.0), "{k}: {} {want}", p.power(k));
        }
    }

    #[test]
    fn formats_agree_and_bad_values_are_dropped() {
        let mut r = [[0.0f32; 8]; 3];
        assert_eq!(samples(&[0, 0x40, 0, 0x40], 2, 4, 2, &mut r[0], 3), Some(0));
        assert_eq!(samples(&[0, 0, 0x40, 0, 0, 0x40], 2, 6, 3, &mut r[1], 3), Some(0));
        let f: Vec<u8> = [0.5f32, 0.5].iter().flat_map(|v| v.to_le_bytes()).collect();
        assert_eq!(samples(&f, 2, 8, 1, &mut r[2], 3), Some(0));
        assert!(r.iter().all(|r| r[3] == 0.5 && r[7] == 0.5));
        assert_eq!(samples(&f32::NAN.to_le_bytes(), 1, 4, 1, &mut r[0], 3), Some(0));
        assert_eq!(r[0][3], 0.0);
        assert_eq!(samples(&[0; 4], 2, 4, 1, &mut r[0], 0), None); // кадр короче, чем нужно двум каналам
        assert_eq!(samples(&[0; 4], 2, 4, 9, &mut r[0], 0), None);
    }
}
