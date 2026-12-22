//! Живое небо страницы погоды: время суток, солнце или луна в нужной фазе, облака, дождь, снег, туман и гроза.
//! Облака считаются на редкой сетке и растягиваются — они и так мягкие; капли и снежинки рисуются поверх поштучно.

#[derive(Clone, Copy)]
#[repr(C)]
pub struct Sky {
    /// Секунды с начала показа.
    pub time: f32,
    /// Высота солнца: 1 — зенит, 0 — горизонт, −1 — глубокая ночь.
    pub sun: f32,
    /// Где светило по ширине, 0…1.
    pub at: f32,
    /// Фаза луны, 0…1 (0 — новолуние, 0,5 — полнолуние).
    pub moon: f32,
    /// Всё от 0 до 1.
    pub cloud: f32,
    pub rain: f32,
    pub snow: f32,
    pub fog: f32,
    pub storm: f32,
    /// Ветер, м/с, со знаком: куда несёт.
    pub wind: f32,
    /// Точек на условную единицу: размер капель не зависит от масштаба экрана.
    pub dpi: f32,
    /// 1 — плавно начинать сверху от чёрного (классическая чёлка).
    pub fade: f32,
}

type C = [f32; 3];

fn hex(v: u32) -> C { [(v >> 16 & 255) as f32 / 255.0, (v >> 8 & 255) as f32 / 255.0, (v & 255) as f32 / 255.0] }
fn mix(a: C, b: C, k: f32) -> C { std::array::from_fn(|i| a[i] + (b[i] - a[i]) * k) }
fn step(a: f32, b: f32, v: f32) -> f32 {
    let t = ((v - a) / (b - a)).clamp(0.0, 1.0);
    t * t * (3.0 - 2.0 * t)
}
fn hash(x: i32, y: i32) -> f32 {
    let mut h = (x.wrapping_mul(374_761_393) ^ y.wrapping_mul(668_265_263)) as u32;
    h = (h ^ (h >> 13)).wrapping_mul(1_274_126_177);
    ((h ^ (h >> 16)) & 0xFFFF) as f32 / 65_535.0
}
/// Целая часть вниз. `f32::floor` без SSE4.1 — вызов функции, а шум зовёт её миллионы раз.
#[inline(always)]
fn whole(v: f32) -> i32 {
    let i = v as i32;
    i - ((i as f32) > v) as i32
}
fn noise(x: f32, y: f32) -> f32 {
    let (i, j) = (whole(x), whole(y));
    let f = |v: f32| v * v * (3.0 - 2.0 * v);
    let (u, v) = (f(x - i as f32), f(y - j as f32));
    let top = hash(i, j) + (hash(i + 1, j) - hash(i, j)) * u;
    let low = hash(i, j + 1) + (hash(i + 1, j + 1) - hash(i, j + 1)) * u;
    top + (low - top) * v
}
/// Облачный шум: пять слоёв, каждый вдвое мельче.
fn puffs(x: f32, y: f32) -> f32 {
    let (mut sum, mut k, mut x, mut y) = (0.0, 0.5, x, y);
    for _ in 0..5 {
        sum += noise(x, y) * k;
        (x, y) = (x * 1.62 + y * 1.18 + 7.3, y * 1.62 - x * 1.18 + 3.1);
        k *= 0.5;
    }
    sum / 0.97
}

pub fn ok(s: &Sky) -> bool {
    [s.time, s.sun, s.at, s.moon, s.cloud, s.rain, s.snow, s.fog, s.storm, s.wind, s.dpi, s.fade].iter().all(|v| v.is_finite() && v.abs() < 1e5) && s.dpi > 0.1
}

/// Вспышка молнии сейчас: сила 0…1 и номер разряда. Разряды редкие и всегда парные, как в жизни.
fn bolt(time: f32) -> (f32, i32) {
    let n = (time / 5.5).floor();
    let at = 0.6 + hash(n as i32, 91) * 3.6;
    let t = time - n * 5.5 - at;
    let hit = |t: f32| if t < 0.0 { 0.0 } else { (-t * 9.0).exp() };
    (hit(t).max(hit(t - 0.16) * 0.7), n as i32)
}

pub fn draw(px: &mut [u32], w: usize, h: usize, s: &Sky) {
    let (fw, fh) = (w as f32, h as f32);
    let day = step(-0.04, 0.22, s.sun);
    let dusk = (1.0 - ((s.sun - 0.02) / 0.17).abs()).max(0.0) * (1.0 - s.cloud * 0.65);
    let grey = (s.cloud * s.cloud * 0.55 + s.rain * 0.30 + s.snow * 0.30 + s.storm * 0.25 + s.fog * 0.35).min(0.92);
    let shade = |n: u32, d: u32, g: u32, gn: u32, k: u32| {
        let clear = mix(mix(hex(n), hex(d), day), hex(k), dusk);
        mix(clear, mix(hex(gn), hex(g), day), grey)
    };
    let dark = 1.0 - s.storm * 0.35;
    let top = shade(0x050918, 0x1E66C0, 0x59687A, 0x0B0F17, 0x232A5C).map(|v| v * dark);
    let mid = shade(0x0D1633, 0x4E9AE4, 0x7C8B9C, 0x141A24, 0x8A5082).map(|v| v * dark);
    let low = shade(0x1C2A52, 0x9CCFF5, 0xA3AFBB, 0x202833, 0xFF9C5E).map(|v| v * dark);
    let (flash, strike) = if s.storm > 0.05 { bolt(s.time) } else { (0.0, 0) };
    let flash = flash * s.storm;

    // светило
    let unit = fh / 118.0;
    let night = s.sun < -0.05;
    let (sx, sy) = (fw * s.at.clamp(0.06, 0.94), if night { fh * 0.30 } else { fh * (0.80 - 0.60 * s.sun.max(-0.05)) });
    let r = if night { 10.5 } else { 12.5 } * unit;
    let shine = 1.0 - (s.cloud * 0.55 + s.rain * 0.3 + s.storm * 0.4 + s.fog * 0.4 + s.snow * 0.3).min(0.93);
    let sun_col = mix([1.0, 0.95, 0.78], [1.0, 0.62, 0.30], dusk);

    // облака на редкой сетке: плотность и освещённость
    let cell = (3.0 * unit).max(2.0);
    let (gw, gh) = ((fw / cell) as usize + 3, (fh / cell) as usize + 3);
    let cover = (s.cloud + s.rain * 0.3 + s.snow * 0.3 + s.storm * 0.5).min(1.0);
    let mut fluff = vec![(0.0f32, 0.0f32); if cover > 0.02 { gw * gh } else { 0 }];
    if !fluff.is_empty() {
        let k = 1.0 / (46.0 * unit);
        let go = s.time * (0.010 + s.wind.abs().min(18.0) * 0.0035) * if s.wind < 0.0 { 1.0 } else { -1.0 };
        let bar = 0.70 - cover * 0.46;
        // сплошная облачность: ровная пелена без просветов, на ней лишь лёгкие складки
        let veil = step(0.72, 1.0, cover) * 0.96;
        let (lx, ly) = ((sx - fw * 0.5) / fw * 0.5, -0.32);
        for y in 0..gh {
            let py = y as f32 * cell;
            // к горизонту облака мельче и плотнее
            let depth = 1.0 + py / fh * 0.9;
            for x in 0..gw {
                let (u, v) = (x as f32 * cell * k * depth * 0.62 + go * (1.6 - 0.5 * depth) + 11.0, py * k * depth * 1.25 + go * 0.12);
                let d = puffs(u, v + s.time * 0.004);
                let a = step(bar, bar + 0.30, d).max(veil);
                let lit = if a > 0.0 { (0.5 + (d - puffs(u + lx, v + ly)) * (2.6 - veil * 1.5)).clamp(0.0, 1.0) } else { 0.5 };
                fluff[y * gw + x] = (a, lit);
            }
        }
    }
    let heavy = 1.0 - s.rain * 0.26 - s.snow * 0.24 - s.storm * 0.42;
    let cloud_lit = mix(mix(hex(0x55627F), [1.0, 1.0, 1.0], day), hex(0xFFC9A0), dusk).map(|v| v * heavy);
    let cloud_low = mix(mix(hex(0x131A2B), hex(0x8296AE), day), hex(0x7A4C72), dusk).map(|v| v * (heavy + 0.06));

    // плотность облаков и их свет в точке
    let cloud = |fx: f32, fy: f32| -> (f32, f32) {
        if fluff.is_empty() { return (0.0, 0.5); }
        let (gx, gy) = (fx / cell, fy / cell);
        let (ix, iy) = (gx as usize, gy as usize);
        let (u, t) = (gx - ix as f32, gy - iy as f32);
        let i = iy * gw + ix;
        let at = |f: fn(&(f32, f32)) -> f32| {
            let a = f(&fluff[i]) * (1.0 - u) + f(&fluff[i + 1]) * u;
            let b = f(&fluff[i + gw]) * (1.0 - u) + f(&fluff[i + gw + 1]) * u;
            a + (b - a) * t
        };
        (at(|q| q.0), at(|q| q.1))
    };
    let mist_col = mix(hex(0x333B47), hex(0xC6CDD4), day);
    // цвет неба в точке; само светило — только когда просят: у него чёткий край
    let point = |fx: f32, fy: f32, body: bool| -> C {
        let v = fy / fh;
        let mut c = if v < 0.55 { mix(top, mid, step(0.0, 0.55, v)) } else { mix(mid, low, step(0.55, 1.0, v)) };
        let (dx, dy) = ((fx - sx) / r, (fy - sy) / r);
        let d = (dx * dx + dy * dy).sqrt();
        if night {
            let halo = (-d * 0.55).exp() * 0.24 * shine;
            c = std::array::from_fn(|i| c[i] + halo * [0.70, 0.80, 1.0][i]);
            if body && d < 1.15 {
                let edge = ((1.0 - d) * r + 0.5).clamp(0.0, 1.0);
                // граница света и тени — половина эллипса
                let phase = s.moon.rem_euclid(1.0);
                let wax = if phase < 0.5 { 1.0 } else { -1.0 };
                let bend = (phase * std::f32::consts::TAU).cos() * (1.0 - dy * dy).max(0.0).sqrt();
                let lit = ((dx * wax - bend) * r * 0.9 + 0.5).clamp(0.0, 1.0);
                let sea = 1.0 - 0.20 * step(0.45, 0.70, noise(dx * 2.3 + 5.0, dy * 2.3 + 9.0));
                let face = std::array::from_fn(|i| [0.93, 0.94, 0.90][i] * sea);
                c = mix(c, face, edge * (0.07 + 0.93 * lit) * (0.25 + 0.75 * shine));
            }
        } else {
            let glow = (-d * 0.42).exp() * 0.60 + (-d * 0.13).exp() * 0.24;
            c = std::array::from_fn(|i| c[i] + (sun_col[i] * 1.05 - c[i] * 0.4) * glow * shine);
            if body { c = mix(c, [1.0, 0.985, 0.92], ((1.0 - d) * r + 0.5).clamp(0.0, 1.0) * (0.10 + 0.90 * shine)); }
        }
        let (a, lit) = cloud(fx, fy);
        if a > 0.003 {
            // тонкий край у солнца светится
            let edge = a * (1.0 - a) * 4.0 * (-d * 0.16).exp() * shine;
            let puff: C = std::array::from_fn(|i| cloud_low[i] + (cloud_lit[i] - cloud_low[i]) * lit + sun_col[i] * edge * 0.5 + flash * 0.30);
            c = mix(c, puff, a * (0.94 - 0.12 * v));
        }
        if s.fog > 0.0 {
            let n = noise(fx / (60.0 * unit) + s.time * 0.05, fy / (16.0 * unit));
            c = mix(c, mist_col, (s.fog * (0.35 + 0.65 * v) * (0.55 + 0.45 * n)).min(0.92));
        }
        if flash > 0.0 { c = std::array::from_fn(|i| c[i] + flash * 0.16 * [0.8, 0.85, 1.0][i]); }
        c
    };

    // всё мягкое — на сетке через точку, потом растягивается: вчетверо меньше счёта, глазу не видно
    let (hw, hh) = (w / 2 + 2, h / 2 + 2);
    let half: Vec<C> = (0..hw * hh).map(|i| point(((i % hw) * 2) as f32, ((i / hw) * 2) as f32, false)).collect();
    let near = |x: usize, y: usize| { let (dx, dy) = (x as f32 - sx, y as f32 - sy); dx * dx + dy * dy < (r * 1.2 + 1.0).powi(2) };
    for y in 0..h {
        let f = if s.fade > 0.5 { step(-0.05, 0.42, y as f32 / fh) } else { 1.0 };
        let (a, b) = (&half[y / 2 * hw..], &half[y.div_ceil(2) * hw..]);
        for (x, out) in px[y * w..(y + 1) * w].iter_mut().enumerate() {
            let (i, j) = (x / 2, x.div_ceil(2));
            let c: C = if near(x, y) { point(x as f32, y as f32, true) } else { std::array::from_fn(|k| (a[i][k] + a[j][k] + b[i][k] + b[j][k]) * 0.25) };
            // шум в пол-оттенка убирает полосы на плавных переходах
            let grain = 0.5 + (hash(x as i32, y as i32 + 5) - 0.5);
            let b = c.map(|q| ((q * f * 255.0 + grain) as i32).clamp(0, 255) as u32);
            *out = 0xFF00_0000 | b[0] << 16 | b[1] << 8 | b[2];
        }
    }

    // --- поверх: молния, капли, снег
    let mut dot = |x: f32, y: f32, k: f32, col: C| {
        let (ix, iy) = (x.floor(), y.floor());
        for (ox, oy, q) in [(0.0, 0.0, (1.0 - (x - ix)) * (1.0 - (y - iy))), (1.0, 0.0, (x - ix) * (1.0 - (y - iy))), (0.0, 1.0, (1.0 - (x - ix)) * (y - iy)), (1.0, 1.0, (x - ix) * (y - iy))] {
            let (tx, ty) = (ix + ox, iy + oy);
            if tx < 0.0 || ty < 0.0 || tx >= fw || ty >= fh { continue; }
            let p = &mut px[ty as usize * w + tx as usize];
            let k = (k * q).clamp(0.0, 1.0);
            let part = |sh: u32, v: f32| { let o = (*p >> sh & 255) as f32; ((o + (v * 255.0 - o) * k) as u32) << sh };
            *p = 0xFF00_0000 | part(16, col[0]) | part(8, col[1]) | part(0, col[2]);
        }
    };
    let dim = step(0.02, -0.18, s.sun);
    if dim > 0.0 && cover < 0.98 {
        // звёзды: по одной на клетку, мерцают вразнобой; облака их закрывают
        let g = 9.0 * unit;
        for cy in 0..(fh / g) as i32 + 1 {
            for cx in 0..(fw / g) as i32 + 1 {
                let n = hash(cx, cy);
                if n <= 0.72 { continue; }
                let (x, y) = ((cx as f32 + 0.2 + 0.6 * hash(cx, cy + 77)) * g, (cy as f32 + 0.2 + 0.6 * hash(cx + 77, cy)) * g);
                if x >= fw || y >= fh || (x - sx).hypot(y - sy) < r * 1.3 { continue; }
                let size = 0.45 + (n - 0.72) * 2.4;
                let k = size * 1.7 * (0.55 + 0.45 * (s.time * (1.0 + n * 2.0) + n * 40.0).sin()) * (1.0 - y / fh * 0.8) * (1.0 - cloud(x, y).0) * dim * (1.0 - s.fog);
                dot(x, y, k, [0.90, 0.95, 1.0]);
                if size > 0.8 { for (ox, oy) in [(-1.0, 0.0), (1.0, 0.0), (0.0, -1.0), (0.0, 1.0)] { dot(x + ox * unit * 0.7, y + oy * unit * 0.7, k * 0.35, [0.85, 0.92, 1.0]); } }
            }
        }
    }
    if flash > 0.25 {
        let (mut x, mut y, mut i) = (fw * (0.25 + 0.6 * hash(strike, 17)), 0.0f32, 0);
        while y < fh * 0.80 {
            let to = x + (hash(strike, 100 + i) - 0.5) * 17.0 * unit;
            for k in 0..14 {
                let t = k as f32 / 14.0;
                for o in [-0.7f32, 0.0, 0.7] { dot(x + (to - x) * t + o * unit * 0.8, y + t * 9.0 * unit, flash * if o == 0.0 { 1.0 } else { 0.55 }, [0.95, 0.96, 1.0]); }
            }
            (x, y, i) = (to, y + 9.0 * unit, i + 1);
        }
    }
    let lean = (s.wind / 16.0).clamp(-0.7, 0.7);
    if s.rain > 0.02 {
        let n = (fw * fh / (unit * unit) * 0.0042 * (0.35 + s.rain)) as i32;
        let col = mix(hex(0x8FB0D8), hex(0xDCEBFA), day);
        for i in 0..n {
            let near = 0.45 + 0.55 * hash(i, 3);
            let speed = (150.0 + 130.0 * near) * unit;
            let long = (5.0 + 8.0 * near * (0.6 + s.rain * 0.6)) * unit;
            let y = (hash(i, 1) * fh * 1.3 + s.time * speed).rem_euclid(fh * 1.15 + long) - long;
            let lap = ((hash(i, 1) * fh * 1.3 + s.time * speed) / (fh * 1.15 + long)).floor() as i32;
            let x = (hash(i, 7 + lap % 64) * 1.4 - 0.2) * fw + y * lean;
            let steps = (long * 1.1) as i32 + 1;
            for k in 0..steps {
                let t = k as f32 / steps as f32;
                dot(x + long * t * lean, y + long * t, (0.16 + 0.46 * near) * t, col);
            }
        }
    }
    if s.snow > 0.02 {
        let n = (fw * fh / (unit * unit) * 0.0036 * (0.4 + s.snow)) as i32;
        for i in 0..n {
            let near = 0.35 + 0.65 * hash(i, 3);
            let y = (hash(i, 1) * fh * 1.2 + s.time * (9.0 + 17.0 * near) * unit).rem_euclid(fh * 1.1) - fh * 0.05;
            let x = (hash(i, 2) * fw + (s.time * (0.7 + near) + i as f32).sin() * 5.0 * unit + s.time * lean * 26.0 * unit * near).rem_euclid(fw);
            let r = (0.55 + 1.35 * near * near) * unit;
            let q = r.ceil() as i32;
            for oy in -q..=q {
                for ox in -q..=q {
                    let d = ((ox * ox + oy * oy) as f32).sqrt();
                    if d <= r { dot(x + ox as f32, y + oy as f32, (1.0 - d / (r + 0.6)) * (0.45 + 0.5 * near), [1.0, 1.0, 1.0]); }
                }
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const CLEAR: Sky = Sky { time: 12.0, sun: 0.6, at: 0.72, moon: 0.33, cloud: 0.0, rain: 0.0, snow: 0.0, fog: 0.0, storm: 0.0, wind: 3.0, dpi: 1.0, fade: 0.0 };

    #[test]
    fn every_sky_is_opaque() {
        let (w, h) = (97, 41);
        let mut px = vec![0u32; w * h];
        for i in 0..200 {
            let q = |k: i32| hash(i, k);
            let s = Sky { time: q(1) * 900.0, sun: q(2) * 2.0 - 1.0, at: q(3), moon: q(4), cloud: q(5), rain: q(6), snow: q(7), fog: q(8), storm: q(9), wind: q(10) * 40.0 - 20.0, dpi: 1.0, fade: (i % 2) as f32 };
            assert!(ok(&s));
            draw(&mut px, w, h, &s);
            assert!(px.iter().all(|v| v >> 24 == 255));
        }
        assert!(!ok(&Sky { time: f32::NAN, ..CLEAR }));
    }

    /// Лист всех видов неба: `NI_SKY=файл.bmp`.
    #[test]
    #[ignore]
    fn sheet() {
        let Ok(out) = std::env::var("NI_SHEET") else { return };
        let (w, h) = (322usize, 148usize);
        let looks = [
            CLEAR,
            Sky { cloud: 0.35, ..CLEAR },
            Sky { cloud: 0.75, sun: 0.4, ..CLEAR },
            Sky { cloud: 1.0, ..CLEAR },
            Sky { sun: 0.03, at: 0.8, cloud: 0.35, ..CLEAR },
            Sky { sun: -0.7, ..CLEAR },
            Sky { sun: -0.7, cloud: 0.5, moon: 0.5, ..CLEAR },
            Sky { cloud: 0.9, rain: 0.35, wind: 6.0, ..CLEAR },
            Sky { cloud: 1.0, rain: 1.0, wind: 12.0, ..CLEAR },
            Sky { cloud: 0.9, snow: 0.8, ..CLEAR },
            Sky { cloud: 1.0, rain: 0.8, storm: 1.0, time: 11.0 + 0.6 + hash(2, 91) * 3.6 + 0.03, ..CLEAR },
            Sky { cloud: 0.4, fog: 0.8, ..CLEAR },
            Sky { sun: -0.6, cloud: 0.9, snow: 0.6, ..CLEAR },
            Sky { sun: -0.6, cloud: 0.9, rain: 0.6, ..CLEAR },
            Sky { sun: 0.10, at: 0.2, cloud: 0.6, ..CLEAR },
        ];
        let (cols, gap) = (3usize, 8usize);
        let rows = looks.len().div_ceil(cols);
        let (tw, th) = (cols * (w + gap), rows * (h + gap));
        let mut all = vec![0u8; tw * th * 4];
        for (i, s) in looks.iter().enumerate() {
            let mut px = vec![0u32; w * h];
            let t = std::time::Instant::now();
            for _ in 0..8 { draw(&mut px, w, h, s); }
            println!("{i}: {:?}", t.elapsed() / 8);
            let (ox, oy) = (i % cols * (w + gap), i / cols * (h + gap));
            for y in 0..h {
                for x in 0..w {
                    let k = ((oy + y) * tw + ox + x) * 4;
                    all[k..k + 4].copy_from_slice(&px[y * w + x].to_le_bytes());
                }
            }
        }
        let mut f = vec![b'B', b'M'];
        f.extend((54 + all.len() as u32).to_le_bytes());
        f.extend([0; 4]);
        f.extend(54u32.to_le_bytes());
        f.extend(40u32.to_le_bytes());
        f.extend((tw as i32).to_le_bytes());
        f.extend((-(th as i32)).to_le_bytes());
        f.extend(1u16.to_le_bytes());
        f.extend(32u16.to_le_bytes());
        f.extend([0; 24]);
        f.extend(all);
        std::fs::write(out, f).unwrap();
    }
}
