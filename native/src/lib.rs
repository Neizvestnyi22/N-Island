//! Быстрое ядро N-Island.
//!
//! Здесь только то, что считает много чисел подряд: пиксели стекла и визуализатора, спектр звука, уменьшение кадра
//! для записи экрана, персонаж, обход папок, поиск признаков в файлах. Интерфейс, сеть и всё остальное остаются на C#.
//!
//! Правила границы с C#:
//! * функции возвращают 1 — готово, 0 — не получилось (тогда C# считает сам);
//! * ни одна паника не выходит наружу;
//! * память выделяет и освобождает только C#, ядро пишет в готовые буферы.
//!
//! Указатели, которые передаёт C#, живут до конца вызова и указывают на буферы заявленной длины — это единственное
//! условие безопасности всех функций `ni_*`; всё остальное (размеры, пустые указатели, форматы) они проверяют сами.
#![allow(clippy::missing_safety_doc, clippy::too_many_arguments)]

mod audio;
mod disk;
mod drop;
mod glass;
mod live;
mod mascot;
mod post;
mod scale;
mod flute;
mod scene;
mod sky;
mod viz;

use std::panic::{AssertUnwindSafe, catch_unwind};

/// Меняется вместе с сигнатурами: C# сверяет и не пользуется ядром от другой версии.
pub const ABI: u32 = 9;

fn guard(f: impl FnOnce() -> bool) -> i32 {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(false) as i32
}

/// Один и тот же код, собранный дважды: обычный и для процессоров с AVX2 (все с 2013–2015 годов) — там он считает
/// по 8 пикселей за раз. Какой вариант запускать, решается на месте, поэтому старые процессоры тоже работают.
macro_rules! fast {
    ($f:path, $($a:ident : $t:ty),+) => {{
        #[cfg(any(target_arch = "x86_64", target_arch = "x86"))]
        {
            #[target_feature(enable = "avx2")]
            fn wide($($a: $t),+) {
                $f($($a),+)
            }
            if std::arch::is_x86_feature_detected!("avx2") {
                // SAFETY: наличие AVX2 только что проверено
                unsafe { wide($($a),+) }
                return true;
            }
        }
        $f($($a),+);
        true
    }};
}

/// Срез из указателя C#. None — пустой указатель или невозможный размер.
unsafe fn view<'a, T>(p: *const T, len: usize) -> Option<&'a [T]> {
    if p.is_null() || !p.is_aligned() || len > isize::MAX as usize / size_of::<T>() {
        return None;
    }
    // SAFETY: указатель проверен, длину гарантирует вызывающий (см. начало файла)
    Some(unsafe { std::slice::from_raw_parts(p, len) })
}

/// То же для записи: на этот буфер больше никто не смотрит.
unsafe fn view_mut<'a, T>(p: *mut T, len: usize) -> Option<&'a mut [T]> {
    if p.is_null() || !p.is_aligned() || len > isize::MAX as usize / size_of::<T>() {
        return None;
    }
    // SAFETY: как выше
    Some(unsafe { std::slice::from_raw_parts_mut(p, len) })
}

/// Одна структура от C#. Копируется: в 32-битной программе C# выравнивает её только по 4 байта.
unsafe fn load<T: Copy>(p: *const T) -> Option<T> {
    // SAFETY: не пустой указатель на живую структуру; выравнивание не требуется
    (!p.is_null()).then(|| unsafe { p.read_unaligned() })
}

/// Записать одно значение по указателю C# (без требований к выравниванию).
unsafe fn store<T>(p: *mut T, v: T) -> bool {
    if p.is_null() {
        return false;
    }
    // SAFETY: как выше
    unsafe { p.write_unaligned(v) };
    true
}

/// Размер картинки в пикселях; None — нулевая, отрицательная или нелепо большая.
fn area(w: i32, h: i32) -> Option<(usize, usize, usize)> {
    if !(1..=32768).contains(&w) || !(1..=32768).contains(&h) {
        return None;
    }
    let (w, h) = (w as usize, h as usize);
    Some((w, h, w * h))
}

#[unsafe(no_mangle)]
pub extern "C" fn ni_abi() -> u32 {
    ABI
}

// ---------------------------------------------------------------- стекло

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_vibrant(px: *mut u32, len: i32, sat: f64, lift: f64) -> i32 {
    guard(|| {
        let Some(px) = (unsafe { view_mut(px, len.max(0) as usize) }) else { return false };
        fast!(glass::vibrant, px: &mut [u32], sat: f64, lift: f64)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_bend(src: *const u32, sw: i32, sh: i32, dst: *mut u32, w: i32, h: i32, p: *const glass::Lens) -> i32 {
    guard(|| {
        let (Some((sw, sh, sn)), Some((w, h, n))) = (area(sw, sh), area(w, h)) else { return false };
        let (Some(src), Some(dst), Some(p)) = (unsafe { view(src, sn) }, unsafe { view_mut(dst, n) }, unsafe { load(p) }) else { return false };
        glass::bend(src, sw, sh, dst, w, h, &p)
    })
}

/// Капля под вкладкой: шаг времени и новый кадр. 1 — ещё движется, 2 — доехала, 0 — ошибка.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_drop(state: *mut drop::Drop, dt: f32, film: *const u32, fw: i32, fh: i32, px: *mut u32, w: i32, h: i32) -> i32 {
    let mut moving = false;
    let ok = guard(|| {
        let (Some((fw, fh, fnum)), Some((w, h, n))) = (area(fw, fh), area(w, h)) else { return false };
        let (Some(state), Some(film), Some(px)) = (unsafe { view_mut(state, 1) }, unsafe { view(film, fnum) }, unsafe { view_mut(px, n) }) else { return false };
        let d = &mut state[0];
        if !d.sane() { return false; }
        moving = d.step(dt);
        fast!(drop::frame, d: &mut drop::Drop, film: &[u32], fw: usize, fh: usize, px: &mut [u32], w: usize, h: usize)
    });
    if ok == 0 { 0 } else if moving { 1 } else { 2 }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_scene(px: *mut u32, w: i32, h: i32, sheets: *const scene::Sheet, count: i32, colors: *const u32, ncolors: i32, fade: i32) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        if !(0..=64).contains(&count) || !(1..=32).contains(&ncolors) {
            return false;
        }
        let (Some(px), Some(sheets), Some(colors)) = (unsafe { view_mut(px, n) }, unsafe { view(sheets, count as usize) }, unsafe { view(colors, ncolors as usize) }) else { return false };
        scene::draw(px, w, h, sheets, colors, fade != 0);
        true
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_sky(px: *mut u32, w: i32, h: i32, look: *const sky::Sky) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        let (Some(px), Some(look)) = (unsafe { view_mut(px, n) }, unsafe { view(look, 1) }) else { return false };
        if !sky::ok(&look[0]) { return false; }
        sky::draw(px, w, h, &look[0]);
        true
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_live(px: *mut u32, w: i32, h: i32, look: *const live::Live) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        let (Some(px), Some(look)) = (unsafe { view_mut(px, n) }, unsafe { view(look, 1) }) else { return false };
        if !live::ok(&look[0]) { return false; }
        live::draw(px, w, h, &look[0]);
        true
    })
}

// ---------------------------------------------------------------- визуализатор

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_fade(px: *mut u32, len: i32, keep: i32) -> i32 {
    guard(|| {
        let Some(px) = (unsafe { view_mut(px, len.max(0) as usize) }) else { return false };
        let keep = keep.clamp(0, 255) as u32;
        fast!(viz::fade, px: &mut [u32], keep: u32)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_feedback(src: *const u32, dst: *mut u32, w: i32, h: i32, ox: f64, oy: f64, cos: f64, sin: f64, keep: i32) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        let (Some(src), Some(dst)) = (unsafe { view(src, n) }, unsafe { view_mut(dst, n) }) else { return false };
        let (center, turn, keep) = ((ox, oy), (cos, sin), keep.clamp(0, 255) as u32);
        fast!(viz::feedback, src: &[u32], dst: &mut [u32], w: usize, h: usize, center: (f64, f64), turn: (f64, f64), keep: u32)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_plasma(px: *mut u32, w: i32, h: i32, lut: *const u32, p: *const viz::Plasma) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        let (Some(px), Some(lut), Some(p)) = (unsafe { view_mut(px, n) }, unsafe { view(lut, 256) }, unsafe { load(p) }) else { return false };
        let p = &p;
        fast!(viz::plasma, px: &mut [u32], w: usize, h: usize, lut: &[u32], p: &viz::Plasma)
    })
}

/// `lut` — 256 цветов палитры; `art` — вместо палитры настоящие цвета огня.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_fire(heat: *mut f32, px: *mut u32, w: i32, h: i32, lut: *const u32, art: i32, frame: i32) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        if h < 3 {
            return false;
        }
        let (Some(heat), Some(px), Some(lut)) = (unsafe { view_mut(heat, n) }, unsafe { view_mut(px, n) }, unsafe { view(lut, 256) }) else { return false };
        let art = art != 0;
        fast!(viz::fire, heat: &mut [f32], px: &mut [u32], w: usize, h: usize, lut: &[u32], art: bool, frame: i32)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_post(px: *const u32, out: *mut u32, w: i32, h: i32, p: *const post::Post) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        let (Some(px), Some(out), Some(p)) = (unsafe { view(px, n) }, unsafe { view_mut(out, n) }, unsafe { load(p) }) else { return false };
        let p = &p;
        fast!(post::run, px: &[u32], out: &mut [u32], w: usize, h: usize, p: &post::Post)
    })
}

// ---------------------------------------------------------------- персонаж

/// Нарисовать персонажа: `px` — BGRA с умноженной прозрачностью, `bits` — летающие значки (сердечки, ноты, капли…).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_mascot(px: *mut u32, w: i32, h: i32, pose: *const mascot::Pose, bits: *const mascot::Bit, count: i32) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        if w > 2048 || h > 2048 || !(0..=mascot::MAX_BITS as i32).contains(&count) {
            return false;
        }
        let (Some(px), Some(pose)) = (unsafe { view_mut(px, n) }, unsafe { load(pose) }) else { return false };
        let bits = if count == 0 { &[][..] } else { let Some(b) = (unsafe { view(bits, count as usize) }) else { return false }; b };
        mascot::draw(px, w, h, &pose, bits)
    })
}

/// 1 — новая поза нарисуется так же, как уже нарисованная: кадр можно не считать.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_mascot_same(drawn: *const mascot::Pose, next: *const mascot::Pose) -> i32 {
    guard(|| {
        let (Some(a), Some(b)) = (unsafe { load(drawn) }, unsafe { load(next) }) else { return false };
        mascot::same(&a, &b)
    })
}

// ---------------------------------------------------------------- звук

/// Пакет WASAPI → моно в двойной кольцевой буфер (`ring` длиной 2·n). Возвращает новую позицию, −1 — не получилось.
/// `kind`: 1 — f32, 2 — i16, 3 — i24, 4 — i32. `block` — байт на кадр.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_samples(data: *const u8, frames: i32, ch: i32, block: i32, kind: i32, ring: *mut f32, n: i32, pos: i32) -> i32 {
    let mut res = -1;
    guard(|| {
        if frames < 0 || !(1..=32).contains(&ch) || !(1..=1024).contains(&block) || !(1..=1 << 20).contains(&n) || !(0..n).contains(&pos) {
            return false;
        }
        let (Some(data), Some(ring)) = (unsafe { view(data, frames as usize * block as usize) }, unsafe { view_mut(ring, n as usize * 2) }) else { return false };
        let Some(p) = audio::samples(data, ch as usize, block as usize, kind, ring, pos as usize) else { return false };
        res = p as i32;
        true
    });
    res
}

/// Спектр по полосам. `x` — последние `n` отсчётов (степень двойки), `lo`/`hi`/`tilt`/`raw` — по `bands` штук.
/// `energy` — сумма квадратов второй половины окна.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_spectrum(x: *const f32, n: i32, lo: *const i32, hi: *const i32, tilt: *const f64, bands: i32, raw: *mut f32, energy: *mut f64) -> i32 {
    guard(|| {
        if !(16..=1 << 16).contains(&n) || !(n as u32).is_power_of_two() || !(1..=4096).contains(&bands) {
            return false;
        }
        let b = bands as usize;
        if tilt.is_null() {
            return false;
        }
        let (Some(x), Some(lo), Some(hi), Some(raw)) = (unsafe { view(x, n as usize) }, unsafe { view(lo, b) }, unsafe { view(hi, b) }, unsafe { view_mut(raw, b) }) else { return false };
        // SAFETY: `bands` чисел по указателю; массив double в 32-битной программе бывает выровнен по 4 байта
        let tilt: Vec<f64> = (0..b).map(|i| unsafe { tilt.add(i).read_unaligned() }).collect();
        unsafe { store(energy, audio::spectrum(x, lo, hi, &tilt, raw)) }
    })
}

// ---------------------------------------------------------------- запись экрана

/// Кадр BGRX → уменьшенный, строки снизу вверх (так их ждёт кодировщик). `stride` — байт на строку источника.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_shrink_flip(src: *const u8, sw: i32, sh: i32, stride: i32, dst: *mut u8, dw: i32, dh: i32) -> i32 {
    guard(|| {
        let (Some((sw, sh, _)), Some((dw, dh, dn))) = (area(sw, sh), area(dw, dh)) else { return false };
        if stride < sw as i32 * 4 || dw > sw || dh > sh {
            return false;
        }
        let stride = stride as usize;
        let (Some(src), Some(dst)) = (unsafe { view(src, stride * (sh - 1) + sw * 4) }, unsafe { view_mut(dst, dn * 4) }) else { return false };
        fast!(scale::shrink_flip, src: &[u8], sw: usize, sh: usize, stride: usize, dst: &mut [u8], dw: usize, dh: usize)
    })
}

// ---------------------------------------------------------------- диск

/// Сколько занимает папка. `skip` — атрибуты, которые пропускаем; `real` — большие разрежённые файлы считать по месту на диске.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_dir_size(path: *const u16, len: i32, skip: u32, real: i32, max_ms: i32, out: *mut disk::Total) -> i32 {
    guard(|| {
        if !(1..=32767).contains(&len) {
            return false;
        }
        let Some(path) = (unsafe { view(path, len as usize) }) else { return false };
        unsafe { store(out, disk::size(path, skip, real != 0, max_ms.max(1) as u64)) }
    })
}
