//! Живой фон тем: складки цветного света. Тот же рисунок, что считает Core/Scenery.cs, — строки делятся между потоками.

#[derive(Clone, Copy)]
#[repr(C)]
pub struct Sheet {
    angle: f32,
    at: f32,
    amp: f32,
    freq: f32,
    phase: f32,
    deep: f32,
    from: f32,
    to: f32,
    light: f32,
    radius: f32,
}

type Rgb = [f32; 3];

/// Плавный переход через заданные цвета, 256 ступеней.
fn ramp(colors: &[u32]) -> Vec<Rgb> {
    let rgb = |c: u32| [(c >> 16 & 255) as f32, (c >> 8 & 255) as f32, (c & 255) as f32];
    (0..256)
        .map(|i| {
            let p = i as f32 / 255.0 * (colors.len() - 1) as f32;
            let k = (p as usize).min(colors.len().saturating_sub(2));
            let (a, b, p) = (rgb(colors[k]), rgb(colors[(k + 1).min(colors.len() - 1)]), p - k as f32);
            std::array::from_fn(|c| a[c] + (b[c] - a[c]) * p)
        })
        .collect()
}

pub fn draw(px: &mut [u32], w: usize, h: usize, sheets: &[Sheet], colors: &[u32], fade_top: bool) {
    // единственный «лист» с отрицательным радиусом — не складки, а грани жидкого стекла
    if let [only] = sheets && only.radius < 0.0 {
        return crate::flute::draw(px, w, h, colors, fade_top);
    }
    let ramp = ramp(colors);
    let glow = ramp[255];
    let turn: Vec<(f32, f32)> = sheets.iter().map(|s| (s.angle.cos(), s.angle.sin())).collect();
    let threads = std::thread::available_parallelism().map_or(1, |n| n.get()).min(4);
    let rows = h.div_ceil(threads);
    std::thread::scope(|scope| {
        for (part, chunk) in px.chunks_mut(rows * w).enumerate() {
            let (ramp, turn) = (&ramp, &turn);
            scope.spawn(move || {
                for (row, line) in chunk.chunks_mut(w).enumerate() {
                    self::row(line, part * rows + row, w, h, sheets, turn, ramp, glow, fade_top);
                }
            });
        }
    });
}

fn row(line: &mut [u32], y: usize, w: usize, h: usize, sheets: &[Sheet], turn: &[(f32, f32)], ramp: &[Rgb], glow: Rgb, fade_top: bool) {
    let at = |t: f32| ramp[(t.clamp(0.0, 1.0) * 255.0) as usize];
    let (aspect, hf) = (w as f32 / h as f32, h as f32);
    let v = y as f32 / hf - 0.5;
    let alpha = if fade_top { ((y as f32 - hf * 0.02) / (hf * 0.30)).clamp(0.0, 1.0) } else { 1.0 };
    let mut noise = 2463534242u32 ^ (y as u32).wrapping_mul(0x9E37_79B9);
    for (x, out) in line.iter_mut().enumerate() {
        let u = (x as f32 / w as f32 - 0.5) * aspect;
        // небо: от среднего цвета вверху слева к тёмному
        let mut c = at(0.26 - 0.26 * v - 0.16 * u / aspect);
        for (s, &(cos, sin)) in sheets.iter().zip(turn) {
            let d = if s.radius > 0.0 {
                let (ox, oy) = (u - s.angle * aspect * 0.42, v - s.at);
                s.radius - (ox * ox + oy * oy).sqrt()
            } else {
                let (a, n) = (u * cos + v * sin, v * cos - u * sin);
                n - s.at - s.amp * ((s.freq * a + s.phase).sin() + 0.42 * (s.freq * 2.1 * a + s.phase * 1.7).sin())
            };
            if d < 0.0 {
                // тень складки на том, что под ней
                if d > -0.35 {
                    let shade = 1.0 - 0.42 / (1.0 + d * d * 260.0);
                    c = c.map(|v| v * shade);
                }
                continue;
            }
            let t = (d / s.deep).min(1.0);
            let own = at(s.from + (s.to - s.from) * t * t * (3.0 - 2.0 * t));
            // край сглажен на полтора пикселя, вдоль него — узкий яркий свет и широкий мягкий
            let edge = (d * hf / 1.5).min(1.0);
            let lit = s.light * (0.75 / (1.0 + d * d * 26000.0) + 0.22 / (1.0 + d * d * 420.0));
            c = std::array::from_fn(|i| {
                let v = own[i] + (glow[i] - own[i]) * lit;
                c[i] + (v - c[i]) * edge
            });
        }
        noise ^= noise << 13;
        noise ^= noise >> 17;
        noise ^= noise << 5;
        let dither = (noise & 255) as f32 / 255.0 - 0.5; // без полос на плавных переходах
        let [r, g, b] = c.map(|v| ((v + dither).clamp(0.0, 255.0) * alpha) as u32);
        *out = ((alpha * 255.0) as u32) << 24 | r << 16 | g << 8 | b;
    }
}
