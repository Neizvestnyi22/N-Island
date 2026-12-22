//! Капля жидкого стекла под выбранной вкладкой: пружины и картинка.
//! Каплю держат две пружины — быстрая впереди и ленивая сзади; между ними стекло тянется и сужается к хвосту, как жидкость.
//! Картинка ложится поверх настоящих надписей. Середина прозрачная, а у кромки надписи заменяет их преломлённый снимок.

/// Всё в точках окна, кроме scale. Поле в поле совпадает со структурой в Core/Rust.cs.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct Drop {
    /// Середина и полуразмеры переднего края, их скорость; то же для заднего.
    pub lead: [f32; 4],
    pub lead_v: [f32; 4],
    pub trail: [f32; 4],
    pub trail_v: [f32; 4],
    pub to: [f32; 4],
    /// Цель, которая сама разгоняется к to: от этого капля трогается мягко, а не рывком.
    pub aim: [f32; 4],
    pub lift: f32,
    pub lift_v: f32,
    pub radius: f32,
    /// Пикселей в одной точке.
    pub scale: f32,
    /// Радуга по краю, 0…1.
    pub rainbow: f32,
    /// Плотность таблетки в покое, 0…1.
    pub fill: f32,
    /// Лента под каплей: где её угол (в пикселях), насколько она прокручена и куда едет (в точках).
    pub film: [f32; 2],
    pub scroll: f32,
    pub scroll_v: f32,
    pub scroll_to: f32,
    /// Окошко, в котором ленту видно: слева, сверху, справа, снизу (в пикселях).
    pub clip: [f32; 4],
    /// Цвет фона под надписями: красный, зелёный, синий.
    pub ground: [f32; 4],
    /// Ответ: где на полосе стоит угол картинки (в пикселях). Картинка размером с каплю и ездит вместе с ней.
    pub at: [i32; 2],
}

/// Одна пружина: частота w, затухание z (1 — без отскока).
#[inline]
fn spring(x: &mut f32, v: &mut f32, to: f32, w: f32, z: f32, dt: f32) {
    *v += (w * w * (to - *x) - 2.0 * z * w * *v) * dt;
    *x += *v * dt;
}

impl Drop {
    /// Числа из C# в разумных пределах: иначе кадр не рисуем.
    pub fn sane(&self) -> bool {
        let all = [self.lead, self.lead_v, self.trail, self.trail_v, self.to, self.aim, self.clip, self.ground];
        all.iter().flatten().chain(&self.film).chain(&[self.lift, self.lift_v, self.radius, self.rainbow, self.fill, self.scroll, self.scroll_v, self.scroll_to]).all(|v| v.abs() < 1e6)
            && (0.5..=8.0).contains(&self.scale)
    }

    /// Насколько капля может вытянуться: примерно на треть своей высоты.
    fn reach(&self) -> f32 { self.to[2].min(self.to[3]) * 0.7 }

    fn gap(&self) -> (f32, f32, f32) {
        let (dx, dy) = (self.lead[0] - self.trail[0], self.lead[1] - self.trail[1]);
        (dx, dy, (dx * dx + dy * dy).sqrt())
    }

    /// Шаг времени в секундах. true — ещё движется.
    pub fn step(&mut self, dt: f32) -> bool {
        // после долгой паузы (строилась страница) не прыгаем, а продолжаем с того же места
        let dt = dt.clamp(0.001, 0.034);
        let n = (dt / 0.004).ceil();
        let h = dt / n;
        for _ in 0..n as u32 {
            for i in 0..4 {
                self.aim[i] += (self.to[i] - self.aim[i]) * (h * 15.0);
                spring(&mut self.lead[i], &mut self.lead_v[i], self.aim[i], 17.0, 0.88, h);
                spring(&mut self.trail[i], &mut self.trail_v[i], self.aim[i], 12.5, 1.0, h);
            }
            let (dx, dy, far) = self.gap();
            let reach = self.reach();
            if far > reach {
                let k = 1.0 - reach / far;
                self.trail[0] += dx * k;
                self.trail[1] += dy * k;
                self.trail_v[0] = self.lead_v[0];
                self.trail_v[1] = self.lead_v[1];
            }
            let left = (self.to[0] - self.trail[0]).abs() + (self.to[1] - self.trail[1]).abs();
            spring(&mut self.scroll, &mut self.scroll_v, self.scroll_to, 11.0, 1.0, h);
            spring(&mut self.lift, &mut self.lift_v, if left > 5.0 { 1.0 } else { 0.0 }, 11.0, 0.95, h);
        }
        let still = (0..4).all(|i| (self.to[i] - self.lead[i]).abs() + (self.to[i] - self.trail[i]).abs() < 0.15 && self.lead_v[i].abs() + self.trail_v[i].abs() < 4.0);
        let still = still && (self.scroll_to - self.scroll).abs() < 0.15 && self.scroll_v.abs() < 4.0;
        let moving = !(still && self.lift.abs() < 0.012 && self.lift_v.abs() < 0.2);
        if !moving {
            self.lead = self.to;
            self.trail = self.to;
            self.aim = self.to;
            self.lead_v = [0.0; 4];
            self.trail_v = [0.0; 4];
            self.scroll = self.scroll_to;
            self.scroll_v = 0.0;
            self.lift = 0.0;
            self.lift_v = 0.0;
        }
        moving
    }
}

/// Капля: скруглённая коробка, которая по пути от переднего края a к заднему плавно меняет размер.
struct Shape { a: [f32; 4], size: [f32; 2], way: [f32; 2], per: f32, tip: f32, full: f32, ra: f32, rb: f32 }

impl Shape {
    fn new(a: [f32; 4], b: [f32; 4], ra: f32, rb: f32) -> Shape {
        let way = [b[0] - a[0], b[1] - a[1]];
        let far = way[0] * way[0] + way[1] * way[1];
        // сужение идёт по всей длине, от самого носа до кончика хвоста
        let half = |q: &[f32; 4]| if way[0].abs() > way[1].abs() { q[2] } else { q[3] };
        let len = far.sqrt().max(0.1);
        let (tip, tail) = (half(&a) / len, half(&b) / len);
        Shape { a, size: [b[2] - a[2], b[3] - a[3]], way, per: if far > 0.01 { 1.0 / far } else { 0.0 }, tip, full: 1.0 / (1.0 + tip + tail), ra, rb }
    }

    /// Расстояние до края (внутри — отрицательное) и направление наружу.
    #[inline(always)]
    fn at(&self, x: f32, y: f32) -> (f32, f32, f32) {
        let a = &self.a;
        let t = ((x - a[0]) * self.way[0] + (y - a[1]) * self.way[1]) * self.per;
        let e = ((t + self.tip) * self.full).clamp(0.0, 1.0);
        let (t, e) = (t.clamp(0.0, 1.0), e * e * (3.0 - 2.0 * e));
        let r = self.ra + (self.rb - self.ra) * e;
        let (dx, dy) = (x - a[0] - self.way[0] * t, y - a[1] - self.way[1] * t);
        let (qx, qy) = (dx.abs() - a[2] - self.size[0] * e + r, dy.abs() - a[3] - self.size[1] * e + r);
        let (sx, sy) = (if dx < 0.0 { -1.0 } else { 1.0 }, if dy < 0.0 { -1.0 } else { 1.0 });
        if qx > 0.0 && qy > 0.0 {
            let len = (qx * qx + qy * qy).sqrt();
            (len - r, sx * qx / len, sy * qy / len)
        } else if qx > qy {
            (qx - r, sx, 0.0)
        } else {
            (qy - r, 0.0, sy)
        }
    }
}

/// Снимок надписей под каплей и место его угла в пикселях картинки.
struct Film<'a> { px: &'a [u32], w: i32, h: i32, x: f32, y: f32, clip: [f32; 4] }

const RB: u32 = 0x00FF_00FF;

/// Смесь двух цветов, t — от 0 до 256. Два канала за одно умножение.
#[inline(always)]
fn mix(a: u32, b: u32, t: u32) -> u32 {
    let n = 256 - t;
    let rb = ((a & RB) * n + (b & RB) * t) >> 8 & RB;
    let ag = ((a >> 8 & RB) * n + (b >> 8 & RB) * t) & !RB;
    rb | ag
}

impl Film<'_> {
    /// Цвет (уже умноженный на прозрачность) между пикселями; за краем — пусто.
    #[inline(always)]
    fn at(&self, x: f32, y: f32) -> u32 {
        let c = &self.clip;
        if !(x >= c[0] && y >= c[1] && x < c[2] && y < c[3]) { return 0; }
        // единица прибавлена, чтобы отбрасывание дробной части всегда округляло вниз
        let (x, y) = (x - self.x + 0.5, y - self.y + 0.5);
        if !(x > 0.0 && y > 0.0 && x < self.w as f32 + 1.0 && y < self.h as f32 + 1.0) { return 0; }
        let (i, j) = (x as i32, y as i32);
        let (u, v) = (((x - i as f32) * 256.0) as u32, ((y - j as f32) * 256.0) as u32);
        let (p, q, r, s) = if i > 0 && j > 0 && i < self.w && j < self.h {
            let k = ((j - 1) * self.w + i - 1) as usize;
            let (up, down) = (&self.px[k..k + 2], &self.px[k + self.w as usize..k + self.w as usize + 2]);
            (up[0], up[1], down[0], down[1])
        } else {
            (self.get(i - 1, j - 1), self.get(i, j - 1), self.get(i - 1, j), self.get(i, j))
        };
        if p | q | r | s == 0 { return 0; }
        mix(mix(p, q, u), mix(r, s, u), v)
    }

    #[inline(always)]
    fn get(&self, i: i32, j: i32) -> u32 {
        if i < 0 || j < 0 || i >= self.w || j >= self.h { 0 } else { self.px[(j * self.w + i) as usize] }
    }
}

#[inline(always)]
fn pack(c: [f32; 4]) -> u32 {
    let a = (c[3].min(1.0) * 255.0 + 0.5) as u32;
    let b = |v: f32| ((v * 255.0 + 0.5) as u32).min(a);
    a << 24 | b(c[2]) << 16 | b(c[1]) << 8 | b(c[0])
}

/// Новый кадр. Меняется только d.at.
#[inline(always)]
pub fn frame(d: &mut Drop, px: &[u32], fw: usize, fh: usize, out: &mut [u32], w: usize, h: usize) {
    let s = d.scale;
    let film = Film { px, w: fw as i32, h: fh as i32, x: d.film[0] + d.scroll * s, y: d.film[1], clip: d.clip };
    let lift = d.lift.clamp(-0.25, 1.15);
    let power = lift.clamp(0.0, 1.0);
    let pull = (d.gap().2 / d.reach().max(1.0)).min(1.0);
    // передний край раздаётся, задний поджимается к хвосту
    let tail = 0.18 * d.to[2].min(d.to[3]) * pull;
    let grow = |b: &[f32; 4], less: f32| [b[0] * s, b[1] * s, ((b[2] - less + 3.5 * lift) * s).max(1.0), ((b[3] - less + 3.5 * lift) * s).max(1.0)];
    let (a, b) = (grow(&d.lead, 0.0), grow(&d.trail, tail));
    let round = |b: &[f32; 4]| ((d.radius + 4.0 * power) * s).min(b[2]).min(b[3]);
    let shape = Shape::new(a, b, round(&a), round(&b));
    let bezel = (a[3].min(a[2]) * 0.72).min(14.0 * s);
    let (per, ca) = (1.0 / bezel, 0.08 + 0.30 * d.rainbow);
    let (shadow, line) = (1.0 / (10.0 * s), 1.0 / (0.80 * s));

    let edge = 15.0 * s;
    let see = (power * 3.0).min(1.0);
    d.at = [((a[0] - a[2]).min(b[0] - b[2]) - edge).floor() as i32, ((a[1] - a[3]).min(b[1] - b[3]) - edge).floor() as i32];
    let bottom = ((a[1] + a[3]).max(b[1] + b[3]) + edge) as i32 - d.at[1];
    out.fill(0);
    let ground = [d.ground[2], d.ground[1], d.ground[0]];
    for (row, line_px) in out.chunks_mut(w).take(bottom.clamp(0, h as i32) as usize).enumerate() {
        let y = (d.at[1] + row as i32) as f32 + 0.5;
        // тело стекла чуть светлее сверху
        let body = (d.fill + 0.05 * power * (1.0 - (y - (a[1] - a[3])) / (2.0 * a[3])).clamp(0.0, 1.0)).min(1.0);
        let flat = (body * 255.0 + 0.5) as u32 * 0x0101_0101;
        // вдоль верхнего и нижнего края свет у соседних точек один и тот же — считаем его один раз
        let (mut last, mut look, mut plain) = ((f32::NAN, 0.0, 0.0), Look::default(), 0);
        for (col, px) in line_px.iter_mut().enumerate() {
            let x = (d.at[0] + col as i32) as f32 + 0.5;
            let here = shape.at(x, y);
            let (dist, nx, ny) = here;
            if dist > edge { continue; }
            let t = 1.0 + dist * per;
            if t <= 0.0 { *px = flat; continue; }
            if here != last {
                last = here;
                // снаружи — мягкая тень: она сдвинута вниз на 3 точки
                let cover = (0.5 - dist).clamp(0.0, 1.0);
                let far = (1.0 - (dist - ny * 3.0 * s).max(0.0) * shadow).max(0.0);
                let dark = far * far * 0.30 * power * (1.0 - cover);
                if cover <= 0.0 {
                    look = Look::default();
                    plain = ((dark * 255.0) as u32) << 24;
                } else {
                    let t = t.min(1.0);
                    // кромка, отвернувшаяся от света, темнее; ободок ярче сверху-слева, отблеск напротив
                    let sun = -(nx * 0.50 + ny * 0.86);
                    let shade = t * t * (0.05 + 0.14 * (-sun).max(0.0)) * power;
                    let facing = if sun > 0.0 { sun * sun } else { sun * sun * 0.55 };
                    let e = (dist.min(0.0) + 0.6 * s) * line;
                    let rim = (1.0 - e * e * 0.30).max(0.0);
                    let light = rim * rim * rim * (0.15 + 0.62 * facing) * (0.42 + 0.58 * power) + t * t * t * (0.03 + 0.17 * sun.max(0.0)) * power;
                    look = Look {
                        // настоящие надписи под кромкой закрывает цвет фона, вместо них виден преломлённый снимок
                        hide: (t * 1.7).min(1.0) * see,
                        bend: t * t * t * bezel * 1.15 * power,
                        keep: (1.0 - shade) * (1.0 - light), light, cover, dark, body,
                    };
                    plain = look.mix([0.0; 4], &ground);
                }
            }
            *px = plain;
            if look.hide <= 0.01 { continue; }
            // кромка заглядывает наружу и сжимает то, что рядом; дальше красное, ближе синее
            let green = film.at(x + nx * look.bend, y + ny * look.bend);
            let (mut red, mut blue) = (green, green);
            if look.bend > 0.35 {
                let (less, more) = (look.bend * (1.0 - ca), look.bend * (1.0 + ca));
                red = film.at(x + nx * less, y + ny * less);
                blue = film.at(x + nx * more, y + ny * more);
            }
            if red | green | blue == 0 { continue; }
            let part = |c: u32, i: u32| (c >> (i * 8) & 255) as f32 * (1.0 / 255.0);
            *px = look.mix([part(blue, 0), part(green, 1), part(red, 2), part(red, 3).max(part(green, 3)).max(part(blue, 3))], &ground);
        }
    }
}

/// Как стекло выглядит на данном расстоянии от края.
#[derive(Clone, Copy, Default)]
struct Look { hide: f32, bend: f32, keep: f32, light: f32, cover: f32, dark: f32, body: f32 }

impl Look {
    /// Точка стекла с надписью c: тело лежит под буквами, свет — поверх.
    #[inline(always)]
    fn mix(&self, c: [f32; 4], ground: &[f32; 3]) -> u32 {
        let bare = 1.0 - c[3];
        let body = self.body * (1.0 - c[3] * self.hide);
        let alpha = 1.0 - (1.0 - self.hide) * (1.0 - body) * self.keep;
        let put = |i: usize| (((c[i] + ground[i] * bare) * self.hide * (1.0 - body) + body) * self.keep + self.light).min(alpha) * self.cover;
        pack([put(0), put(1), put(2), alpha * self.cover + self.dark])
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn start(vertical: bool) -> Drop {
        let from = if vertical { [118.0, 30.0, 105.0, 18.0] } else { [50.0, 40.0, 38.0, 14.0] };
        let to = if vertical { [118.0, 240.0, 105.0, 18.0] } else { [330.0, 40.0, 46.0, 14.0] };
        Drop { lead: from, lead_v: [0.0; 4], trail: from, trail_v: [0.0; 4], to, aim: from, lift: 0.0, lift_v: 0.0, radius: if vertical { 9.0 } else { 14.0 }, scale: 1.0, rainbow: 0.5, fill: 0.15,
            film: [0.0; 2], scroll: 0.0, scroll_v: 0.0, scroll_to: 0.0, clip: [0.0, 0.0, 4096.0, 4096.0], ground: [0.08, 0.09, 0.10, 0.0], at: [0; 2] }
    }

    #[test]
    fn arrives_and_stays() {
        for dt in [1.0 / 144.0, 1.0 / 60.0, 0.030] {
            let mut d = start(true);
            let (mut n, mut top) = (0, 0.0f32);
            while d.step(dt) {
                n += 1;
                top = top.max(d.lead[1]);
                assert!(n as f32 * dt < 1.8, "слишком долго");
                assert!(d.gap().2 <= d.reach() + 0.5);
            }
            assert_eq!(d.lead, d.to);
            assert!(top < 240.0 + 8.0, "перелёт {top}");
            assert!(!d.step(dt));
        }
    }

    /// Доехавшая капля — ровная таблетка нужной плотности, за собой ничего не оставляет.
    #[test]
    fn rest_is_clean() {
        let px: Vec<u32> = (0..400 * 80).map(|i| if i % 7 < 3 { 0xFF80A0C0 } else { 0 }).collect();
        let mut d = start(false);
        let mut out = vec![1u32; 160 * 80];
        while d.step(0.016) { frame(&mut d, &px, 400, 80, &mut out, 160, 80); }
        frame(&mut d, &px, 400, 80, &mut out, 160, 80);
        let (x, y) = (330 - d.at[0] as usize, 40 - d.at[1] as usize);
        assert_eq!(out[y * 160 + x], 38 * 0x0101_0101);
        assert_eq!((out[y * 160 + x - 50], out[y * 160 + x + 50]), (0, 0));
    }

    #[test]
    #[ignore]
    fn speed() {
        let px = vec![0u32; 400 * 400];
        let mut d = start(true);
        d.scale = 1.5;
        d.step(0.1);
        for _ in 0..20 { d.step(0.016); }
        let mut out = vec![0u32; 450 * 165];
        let t = std::time::Instant::now();
        for _ in 0..500 { fast(&mut d, &px, 400, 400, &mut out, 450, 165); }
        println!("{:.2} мс на кадр", t.elapsed().as_secs_f64() * 2.0);
    }

    fn fast(d: &mut Drop, px: &[u32], fw: usize, fh: usize, out: &mut [u32], w: usize, h: usize) {
        #[target_feature(enable = "avx2")]
        fn wide(d: &mut Drop, px: &[u32], fw: usize, fh: usize, out: &mut [u32], w: usize, h: usize) { frame(d, px, fw, fh, out, w, h) }
        if std::arch::is_x86_feature_detected!("avx2") { unsafe { wide(d, px, fw, fh, out, w, h) } } else { frame(d, px, fw, fh, out, w, h) }
    }

    /// Раскадровка движения: слева список, справа полоса.
    #[test]
    #[ignore]
    fn sheet() {
        let Ok(file) = std::env::var("NI_SHEET") else { return };
        const K: f32 = 2.0;
        let (w, h) = (480usize, 560usize);
        let cols = 4;
        let mut all = vec![0xFF14161Au32; w * cols * h * 2];
        let words = |x: usize, y: usize, vertical: bool| {
            let (x, y) = (x as f32 / K, y as f32 / K);
            let (row, u) = if vertical { ((y / 42.0) as i32, x) } else { ((x / 93.0) as i32, x % 93.0) };
            let v = if vertical { y % 42.0 } else { y - 26.0 };
            let ink = v > 14.0 && v < 26.0 && u > 26.0 && u < 60.0 + (row * 37 % 60) as f32 && (u as i32 + row) % 7 < 4 && (vertical || u < 74.0);
            let dot = vertical && ((u - 26.0 + 14.0).powi(2) + (v - 21.0).powi(2)).sqrt() < 7.0;
            if dot { 0xFF4AA3FF } else if ink && (vertical || y < 70.0) { 0xFFF0F2F5 } else { 0 }
        };
        let mut worst = 0.0f64;
        for (line, vertical) in [(0, true), (1, false)] {
            let px: Vec<u32> = (0..w * h).map(|i| words(i % w, i / w, vertical)).collect();
            let mut d = start(vertical);
            d.scale = K;
            if !vertical { d.to[0] = 190.0; }
            let (ow, oh) = (640usize, 260usize);
            let mut out = vec![0u32; ow * oh];
            for shot in 0..cols {
                for _ in 0..[5, 4, 6, 9][shot] { d.step(0.016); }
                let t = std::time::Instant::now();
                frame(&mut d, &px, w, h, &mut out, ow, oh);
                worst = worst.max(t.elapsed().as_secs_f64() * 1000.0);
                for y in 0..h {
                    for x in 0..w {
                        let i = (line * h + y) * w * cols + shot * w + x;
                        let (u, v) = (x as i32 - d.at[0], y as i32 - d.at[1]);
                        let glass = if u >= 0 && v >= 0 && (u as usize) < ow && (v as usize) < oh { out[v as usize * ow + u as usize] } else { 0 };
                        for over in [px[y * w + x], glass] {
                            let a = 255 - (over >> 24);
                            let mut c = 0xFF000000u32;
                            for s in [0, 8, 16] { c |= ((over >> s & 255) + (all[i] >> s & 255) * a / 255).min(255) << s; }
                            all[i] = c;
                        }
                    }
                }
            }
        }
        println!("{worst:.2} мс");
        let mut f = vec![b'B', b'M'];
        f.extend((54 + all.len() as u32 * 4).to_le_bytes());
        f.extend([0; 4]);
        f.extend(54u32.to_le_bytes());
        f.extend(40u32.to_le_bytes());
        f.extend(((w * cols) as i32).to_le_bytes());
        f.extend((-((h * 2) as i32)).to_le_bytes());
        f.extend(1u16.to_le_bytes());
        f.extend(32u16.to_le_bytes());
        f.extend([0; 24]);
        for p in all { f.extend(p.to_le_bytes()); }
        std::fs::write(file, f).unwrap();
    }
}
