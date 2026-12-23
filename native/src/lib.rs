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

#[cfg(target_arch = "x86_64")]
pub mod r#box; // пишет код под x86-64: на 32-битном Windows компьютера агента нет
mod audio;
mod dance;
mod procs;
mod disk;
mod drop;
mod icons;
mod md;
mod say;
mod screen;
mod seek;
mod find;
mod song;
mod sum;
mod soft;
mod voice;
mod ear;
mod glass;
mod live;
mod mascot;
mod post;
mod scale;
mod flute;
mod scene;
mod show;
mod sketch;
mod sky;
mod tree;

use std::panic::{AssertUnwindSafe, catch_unwind};

/// Меняется вместе с сигнатурами: C# сверяет и не пользуется ядром от другой версии.
pub const ABI: u32 = 18;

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

/// Визуализатор со своей памятью. Освободить — `ni_show_free`.
#[unsafe(no_mangle)]
pub extern "C" fn ni_show_new(seed: u32) -> *mut show::Show {
    Box::into_raw(Box::new(show::Show::new(seed)))
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_show_free(p: *mut show::Show) {
    if !p.is_null() {
        // SAFETY: указатель выдан ni_show_new и больше никем не используется
        drop(unsafe { Box::from_raw(p) });
    }
}

/// Номер сцены по имени (UTF-8); −1 — такой нет.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_show_kind(name: *const u8, len: i32) -> i32 {
    unsafe { view(name, len.max(0) as usize) }.map_or(-1, show::find)
}

/// Кадр: `bands` и `peaks` — по 64 полосы, `wave` — 512 точек звука, `lut` — 256 цветов палитры.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_show_frame(p: *mut show::Show, px: *mut u32, w: i32, h: i32, cue: *const show::Cue, bands: *const f32, peaks: *const f32, wave: *const f32, lut: *const u32) -> i32 {
    guard(|| {
        let Some((w, h, n)) = area(w, h) else { return false };
        if w < 16 || h < 12 { return false; }
        let (Some(p), Some(px), Some(cue)) = (unsafe { view_mut(p, 1) }, unsafe { view_mut(px, n) }, unsafe { load(cue) }) else { return false };
        let (Some(bands), Some(peaks), Some(wave), Some(lut)) = (unsafe { view(bands, 64) }, unsafe { view(peaks, 64) }, unsafe { view(wave, 512) }, unsafe { view(lut, 256) }) else { return false };
        if ![cue.time, cue.dt, cue.level, cue.since, cue.density, cue.punch, cue.glow].iter().all(|v| v.is_finite()) { return false; }
        p[0].frame(px, w, h, &cue, bands, peaks, wave, lut)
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

/// Слух песни со своей памятью. Освободить — `ni_ear_free`. Пользуется им один поток — тот, что слушает звук.
#[unsafe(no_mangle)]
pub extern "C" fn ni_ear_new() -> *mut ear::Ear {
    let mut res = std::ptr::null_mut();
    guard(|| { res = Box::into_raw(Box::new(ear::Ear::new())); true });
    res
}

/// # Safety
/// Указатель — от `ni_ear_new`, ещё не освобождённый.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_ear_free(e: *mut ear::Ear) {
    if !e.is_null() { guard(|| { drop(unsafe { Box::from_raw(e) }); true }); }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_ear_reset(e: *mut ear::Ear) -> i32 {
    guard(|| { let Some(e) = (unsafe { e.as_mut() }) else { return false }; e.reset(); true })
}

/// Новые отсчёты моно-звука, −1…1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_ear_push(e: *mut ear::Ear, x: *const f32, n: i32, rate: i32) -> i32 {
    guard(|| {
        if !(0..=1 << 20).contains(&n) { return false; }
        let (Some(e), Some(x)) = (unsafe { e.as_mut() }, unsafe { view(x, n as usize) }) else { return false };
        e.push(x, rate);
        true
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_ear_hear(e: *mut ear::Ear, bands: *const f32, level: f32, bpm: f32, dt: f32, hint: i32, genre: i32, out: *mut ear::Heard) -> i32 {
    guard(|| {
        let (Some(e), Some(b)) = (unsafe { e.as_mut() }, unsafe { view(bands, dance::BANDS) }) else { return false };
        let Ok(b) = <&[f32; dance::BANDS]>::try_from(b) else { return false };
        let h = e.hear(b, level, bpm, dt, hint, genre);
        unsafe { store(out, h) }
    })
}

/// Карта песни: `full` и `out` по n байт.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_parts(full: *const u8, n: i32, seconds: f32, out: *mut u8) -> i32 {
    guard(|| {
        if !(1..=4096).contains(&n) || !seconds.is_finite() { return false; }
        let (Some(f), Some(o)) = (unsafe { view(full, n as usize) }, unsafe { view_mut(out, n as usize) }) else { return false };
        ear::parts(f, seconds, o)
    })
}

/// Поза танца. Возвращает номер движения + 1; 0 — отказ.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_dance(step: *const dance::Step, pose: *mut mascot::Pose) -> i32 {
    let mut id = 0;
    guard(|| {
        let (Some(s), Some(p)) = (unsafe { load(step) }, unsafe { view_mut(pose, 1) }) else { return false };
        id = dance::dance(&s, &mut p[0]) + 1;
        true
    });
    id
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

// ---------------------------------------------------------------- карта диска

/// Обойти папки `roots` (через нулевой знак). Ответ — карта, её потом нужно отпустить через `ni_tree_free`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_tree(roots: *const u16, len: i32, min: i64, skip: u32, progress: *const tree::Progress) -> *mut tree::Tree {
    let mut made = std::ptr::null_mut();
    guard(|| {
        if !(1..=1 << 20).contains(&len) || progress.is_null() || !progress.is_aligned() {
            return false;
        }
        let Some(roots) = (unsafe { view(roots, len as usize) }) else { return false };
        made = Box::into_raw(Box::new(tree::Tree::walk(&tree::roots(roots), min.max(0) as u64, skip, unsafe { &*progress })));
        true
    });
    made
}

/// Спросить у карты: 0 — папки внутри `id`, 1 — большие файлы прямо в нём, 2 — и во вложенных, 3 — типы, 4 — пустые папки,
/// 5 — одинаковые файлы. Ответ — строки через табуляцию; возвращает нужную длину (больше `cap` — не поместилось).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_tree_ask(t: *const tree::Tree, what: i32, id: i32, top: i32, progress: *const tree::Progress, out: *mut u16, cap: i32) -> i32 {
    let mut need = -1;
    guard(|| {
        if t.is_null() || !t.is_aligned() || progress.is_null() || !progress.is_aligned() || cap < 0 {
            return false;
        }
        let (t, p, id, top) = (unsafe { &*t }, unsafe { &*progress }, id.max(0) as u32, top.max(0) as usize);
        let text = match what {
            0 => t.children(id, top),
            1 | 2 => t.big(id, what == 2, top),
            3 => t.kinds(top),
            4 => t.empty(top),
            5 => t.twins(top, p),
            _ => return false,
        };
        if text.len() <= cap as usize {
            let Some(out) = (unsafe { view_mut(out, text.len()) }) else { return false };
            out.copy_from_slice(&text);
        }
        need = text.len() as i32;
        true
    });
    need
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_tree_free(t: *mut tree::Tree) {
    guard(|| {
        if !t.is_null() {
            drop(unsafe { Box::from_raw(t) });
        }
        true
    });
}

/// Процессы (`what` 0) или соединения (1) строками через табуляцию. Возвращает нужную длину; больше `cap` — не поместилось.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_procs(what: i32, out: *mut u16, cap: i32) -> i32 {
    let mut need = -1;
    guard(|| {
        let text = match what {
            0 => { let Some(t) = procs::list() else { return false }; t }
            1 => procs::links(),
            _ => return false,
        };
        if cap > 0 && text.len() <= cap as usize {
            let Some(out) = (unsafe { view_mut(out, text.len()) }) else { return false };
            out.copy_from_slice(&text);
        }
        need = text.len() as i32;
        true
    });
    need
}

// ---------------- чат, голос, экран ----------------

#[unsafe(no_mangle)]
pub extern "C" fn ni_vad_new() -> *mut voice::Vad {
    let mut res = std::ptr::null_mut();
    guard(|| { res = Box::into_raw(Box::new(voice::Vad::new())); true });
    res
}

/// # Safety
/// Указатель — от `ni_vad_new`, ещё не освобождённый.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_vad_free(v: *mut voice::Vad) {
    if !v.is_null() { guard(|| { drop(unsafe { Box::from_raw(v) }); true }); }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_vad_push(v: *mut voice::Vad, x: *const i16, n: i32, out: *mut voice::Voice) -> i32 {
    guard(|| {
        if !(0..=1 << 22).contains(&n) { return false; }
        let (Some(v), Some(x)) = (unsafe { v.as_mut() }, unsafe { view(x, n as usize) }) else { return false };
        unsafe { store(out, v.push(x)) }
    })
}

/// Что слышно в записи: моно 16 кГц, не больше 10 минут.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_sound(x: *const i16, n: i32, out: *mut voice::Sound) -> i32 {
    guard(|| {
        if !(0..=9_600_000).contains(&n) { return false; }
        let Some(x) = (unsafe { view(x, n as usize) }) else { return false };
        unsafe { store(out, voice::describe(x)) }
    })
}

/// Оценка каждого текста (UTF-8, через нулевой байт) для запроса.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_seek(q: *const u8, qn: i32, texts: *const u8, n: i32, out: *mut f32, count: i32) -> i32 {
    guard(|| {
        if !(0..=4096).contains(&qn) || !(0..=1 << 26).contains(&n) || !(0..=1 << 20).contains(&count) { return false; }
        let (Some(q), Some(t), Some(o)) = (unsafe { view(q, qn as usize) }, unsafe { view(texts, n as usize) }, unsafe { view_mut(out, count as usize) }) else { return false };
        let q = String::from_utf8_lossy(q);
        for (o, t) in o.iter_mut().zip(t.split(|b| *b == 0)) { *o = seek::score(&q, &String::from_utf8_lossy(t)); }
        true
    })
}

/// Быстрый поиск островка: оценка каждого названия 0…100. Названия — UTF-8, разделены нулём.
///
/// # Safety
/// Указатели действительны на свою длину, out — на count чисел.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_find(q: *const u8, qn: i32, names: *const u8, n: i32, out: *mut f32, count: i32, typos: i32) -> i32 {
    guard(|| {
        if !(0..=4096).contains(&qn) || !(0..=1 << 24).contains(&n) || !(0..=1 << 20).contains(&count) { return false; }
        let (Some(q), Some(t), Some(o)) = (unsafe { view(q, qn as usize) }, unsafe { view(names, n as usize) }, unsafe { view_mut(out, count as usize) }) else { return false };
        let q = find::Query::new(&String::from_utf8_lossy(q));
        for (o, t) in o.iter_mut().zip(t.split(|b| *b == 0)) { *o = q.score(&String::from_utf8_lossy(t), typos != 0); }
        true
    })
}

/// Та ли это песня. text — «название, исполнитель, найденное название, его исполнитель» через ноль; out — оценка, верны ли отметки
/// времени (1 или 0) и похожесть двух первых строк друг на друга.
///
/// # Safety
/// text действителен на n байт, out — на 3 числа.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_song(text: *const u8, n: i32, dur: f64, got: f64, out: *mut f64) -> i32 {
    guard(|| {
        if !(0..=1 << 20).contains(&n) { return false; }
        let (Some(t), Some(o)) = (unsafe { view(text, n as usize) }, unsafe { view_mut(out, 3) }) else { return false };
        let p: Vec<_> = t.split(|b| *b == 0).map(String::from_utf8_lossy).collect();
        if p.len() >= 4 {
            let (s, sync) = song::score((&p[0], &p[1]), dur, (&p[2], &p[3]), got);
            (o[0], o[1]) = (s, f64::from(sync));
        } else if p.len() >= 2 { o[2] = song::like(&p[0], &p[1]); } else { return false; }
        true
    })
}

/// Размытие небольшой картинки на месте; vivid > 0 — ещё и насыщенность.
///
/// # Safety
/// px действителен на w × h точек.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_soft(px: *mut u32, w: i32, h: i32, r: i32, passes: i32, vivid: f64) -> i32 {
    guard(|| {
        if !(1..=4096).contains(&w) || !(1..=4096).contains(&h) || !(0..=512).contains(&r) || !(0..=16).contains(&passes) { return false; }
        let Some(p) = (unsafe { view_mut(px, w as usize * h as usize) }) else { return false };
        soft::blur(p, w as usize, h as usize, r as usize, passes as usize);
        if vivid > 0.0 { soft::vivid(p, vivid); }
        true
    })
}

/// Тающие края рисунка и пятно фона под ним (см. soft::melt).
///
/// # Safety
/// Все четыре указателя действительны на n точек, out ни с чем не пересекается.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_melt(src: *const u32, out: *mut u32, edge: *const u8, pool: *const u8, n: i32, back: u32, thick: u32) -> i32 {
    guard(|| {
        if !(0..=1 << 26).contains(&n) || thick > 255 { return false; }
        let n = n as usize;
        let (Some(s), Some(o), Some(e), Some(q)) = (unsafe { view(src, n) }, unsafe { view_mut(out, n) }, unsafe { view(edge, n) }, unsafe { view(pool, n) }) else { return false };
        soft::melt(s, o, e, q, back, thick);
        true
    })
}

/// Markdown → текст с метками. Возвращает длину; больше cap — буфер мал, ничего не записано; −1 — отказ.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_md(src: *const u8, n: i32, out: *mut u8, cap: i32) -> i32 {
    let mut len = -1;
    guard(|| {
        if !(0..=1 << 24).contains(&n) || cap < 0 { return false; }
        let (Some(s), Some(o)) = (unsafe { view(src, n as usize) }, unsafe { view_mut(out, cap as usize) }) else { return false };
        let r = md::parse(&String::from_utf8_lossy(s));
        len = r.len() as i32;
        if r.len() <= o.len() { o[..r.len()].copy_from_slice(r.as_bytes()); }
        true
    });
    len
}

/// Текст словами для чтения вслух. lang: 0 — русский, 1 — украинский, 2 — английский.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_say(lang: i32, src: *const u8, n: i32, out: *mut u8, cap: i32) -> i32 {
    let mut len = -1;
    guard(|| {
        if !(0..=1 << 24).contains(&n) || cap < 0 { return false; }
        let (Some(s), Some(o)) = (unsafe { view(src, n as usize) }, unsafe { view_mut(out, cap as usize) }) else { return false };
        let r = say::text(&String::from_utf8_lossy(s), [say::Lang::Ru, say::Lang::Uk, say::Lang::En][lang.clamp(0, 2) as usize]);
        len = r.len() as i32;
        if r.len() <= o.len() { o[..r.len()].copy_from_slice(r.as_bytes()); }
        true
    });
    len
}

/// Значки на картинке: по четыре числа на каждый. Возвращает, сколько нашлось.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_icons(px: *const u8, w: i32, h: i32, rects: *mut i32, max: i32) -> i32 {
    let mut n = 0;
    guard(|| {
        if !(8..=8192).contains(&w) || !(8..=8192).contains(&h) || !(1..=1000).contains(&max) { return false; }
        let (Some(p), Some(r)) = (unsafe { view(px, w as usize * h as usize * 4) }, unsafe { view_mut(rects, max as usize * 4) }) else { return false };
        let mut all = vec![[0; 4]; max as usize];
        n = icons::find(p, w as usize, h as usize, &mut all) as i32;
        for (to, from) in r.chunks_exact_mut(4).zip(&all) { to.copy_from_slice(from); }
        true
    });
    n
}

/// Рисунок от руки. `pts` — пары координат, контуры разделены NaN. `mode` 0 — живая линия (`a` — размах, `seed` — зерно),
/// 1 — штриховка (`a` — шаг, `b` — угол), точки идут парами. Возвращает число точек; больше `cap` — места не хватило.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_sketch(mode: i32, pts: *const f32, n: i32, closed: i32, a: f32, b: f32, seed: u32, out: *mut f32, cap: i32) -> i32 {
    let mut got = -1;
    guard(|| {
        if !(1..=200_000).contains(&n) || !(1..=200_000).contains(&cap) || !a.is_finite() || !b.is_finite() { return false; }
        let (Some(p), Some(o)) = (unsafe { view(pts, n as usize * 2) }, unsafe { view_mut(out, cap as usize * 2) }) else { return false };
        let all: Vec<(f32, f32)> = p.chunks_exact(2).map(|c| (c[0], c[1])).collect();
        let res = if mode == 0 { sketch::stroke(&all, closed != 0, a, seed) } else {
            let rings: Vec<Vec<(f32, f32)>> = all.split(|c| c.0.is_nan()).filter(|r| r.len() > 2).map(<[_]>::to_vec).collect();
            sketch::hatch(&rings, a, b).into_iter().flatten().collect()
        };
        got = res.len() as i32;
        for (to, from) in o.chunks_exact_mut(2).zip(&res) { to[0] = from.0; to[1] = from.1; }
        true
    });
    got
}

/// Рисунок значка 24×24 для сравнения; 0 — там пусто.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_mask(px: *const u8, w: i32, h: i32, rect: *const i32, out: *mut u8) -> i32 {
    guard(|| {
        if !(4..=8192).contains(&w) || !(4..=8192).contains(&h) { return false; }
        let (Some(p), Some(r), Some(o)) = (unsafe { view(px, w as usize * h as usize * 4) }, unsafe { view(rect, 4) }, unsafe { view_mut(out, icons::N * icons::N) }) else { return false };
        if r.iter().any(|v| v.abs() > 100_000) { return false; }
        icons::mask(p, w as usize, h as usize, [r[0], r[1], r[2], r[3]], o)
    })
}

/// На какой из n образцов похож рисунок; −1 — ни на какой. score — насколько.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_alike(m: *const u8, all: *const u8, n: i32, score: *mut f32) -> i32 {
    let mut at = -1;
    guard(|| {
        if !(1..=500).contains(&n) { return false; }
        let size = icons::N * icons::N;
        let (Some(m), Some(a), Some(s)) = (unsafe { view(m, size) }, unsafe { view(all, size * n as usize) }, unsafe { view_mut(score, 1) }) else { return false };
        let Some((k, v)) = icons::alike(m, a) else { return false };
        at = k as i32; s[0] = v;
        true
    });
    at
}

/// Доля экрана, которая изменилась (0…1), и где; −1 — отказ.
/// Границы предмета под точкой: rect — x, y, ширина, высота. 1 — нашлось.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_snap(px: *const u8, w: i32, h: i32, x: i32, y: i32, rect: *mut i32) -> i32 {
    guard(|| {
        if !(8..=4096).contains(&w) || !(8..=4096).contains(&h) || !(0..w).contains(&x) || !(0..h).contains(&y) { return false; }
        let (Some(p), Some(r)) = (unsafe { view(px, w as usize * h as usize * 4) }, unsafe { view_mut(rect, 4) }) else { return false };
        let Some(b) = screen::snap(p, w as usize, h as usize, x as usize, y as usize) else { return false };
        r.copy_from_slice(&b);
        true
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_diff(a: *const u8, b: *const u8, w: i32, h: i32, rect: *mut i32) -> f32 {
    let mut res = -1.0;
    guard(|| {
        if !(1..=16384).contains(&w) || !(1..=16384).contains(&h) { return false; }
        let n = w as usize * h as usize * 4;
        let (Some(a), Some(b), Some(r)) = (unsafe { view(a, n) }, unsafe { view(b, n) }, unsafe { view_mut(rect, 4) }) else { return false };
        let mut at = [0; 4];
        res = screen::diff(a, b, w as usize, h as usize, &mut at);
        r.copy_from_slice(&at);
        true
    });
    res
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ni_shrink(src: *const u8, w: i32, h: i32, dst: *mut u8, dw: i32, dh: i32) -> i32 {
    guard(|| {
        if !(1..=16384).contains(&w) || !(1..=16384).contains(&h) || !(1..=w).contains(&dw) || !(1..=h).contains(&dh) { return false; }
        let (Some(s), Some(d)) = (unsafe { view(src, w as usize * h as usize * 4) }, unsafe { view_mut(dst, dw as usize * dh as usize * 4) }) else { return false };
        screen::shrink(s, w as usize, h as usize, d, dw as usize, dh as usize);
        true
    })
}
