//! Дробные числа RISC-V (F и D) на обычных f32 и f64.

use super::cpu::Cpu;

const NX: u32 = 1; const UF: u32 = 2; const OF: u32 = 4; const DZ: u32 = 8; const NV: u32 = 16;
const BOX: u64 = 0xFFFF_FFFF_0000_0000;
const NAN32: u32 = 0x7FC0_0000; const NAN64: u64 = 0x7FF8_0000_0000_0000;

fn s(v: u64) -> f32 { f32::from_bits(if v & BOX == BOX { v as u32 } else { NAN32 }) }
fn d(v: u64) -> f64 { f64::from_bits(v) }
fn bs(v: f32) -> u64 { BOX | if v.is_nan() { NAN32 } else { v.to_bits() } as u64 }
fn bd(v: f64) -> u64 { if v.is_nan() { NAN64 } else { v.to_bits() } }
fn sig32(v: f32) -> bool { v.is_nan() && v.to_bits() & 0x40_0000 == 0 }
fn sig64(v: f64) -> bool { v.is_nan() && v.to_bits() & 0x8_0000_0000_0000 == 0 }

fn put(c: &mut Cpu, r: u32, v: u64) { c.f[r as usize & 31] = v; c.status |= 3 << 13; }
fn flag(c: &mut Cpu, f: u32) { if f != 0 { c.fflags |= f; c.status |= 3 << 13; } }

fn round(v: f64, rm: u32) -> f64 { match rm { 0 => v.round_ties_even(), 1 => v.trunc(), 2 => v.floor(), 3 => v.ceil(), _ => v.round() } }

/// Число → целое: за границами — ближайшая граница и пометка «неверно».
fn int(v: f64, rm: u32, kind: u32) -> (u64, u32) {
    let (lo, hi, top, bottom) = match kind {
        0 => (-2147483648.0, 2147483648.0, i32::MAX as u64, i32::MIN as i64 as u64), 1 => (0.0, 4294967296.0, u64::MAX, 0),
        2 => (-9223372036854775808.0, 9223372036854775808.0, i64::MAX as u64, i64::MIN as u64), _ => (0.0, 18446744073709551616.0, u64::MAX, 0),
    };
    if v.is_nan() { return (top, NV); }
    let r = round(v, rm);
    if r < lo { return (bottom, NV); }
    if r >= hi { return (top, NV); }
    (match kind { 0 => r as i32 as i64 as u64, 1 => r as u32 as i32 as i64 as u64, 2 => r as i64 as u64, _ => r as u64 }, if r != v { NX } else { 0 })
}

fn class(neg: bool, nan: bool, sig: bool, inf: bool, zero: bool, sub: bool) -> u64 {
    if nan { return if sig { 1 << 8 } else { 1 << 9 }; }
    let i = if inf { 0 } else if zero { 3 } else if sub { 2 } else { 1 };
    1 << if neg { i } else { 7 - i }
}

macro_rules! body { ($c:ident, $w:ident, $get:ident, $box_:ident, $sig:ident, $t:ty, $bits:ty, $sign:expr, $fmt:expr) => {{
    let (rd, r1, r2, rm, f5) = ($w >> 7 & 31, $w >> 15 & 31, $w >> 20 & 31, $w >> 12 & 7, $w >> 27);
    let rmode = if rm == 7 { $c.frm } else { rm };
    let (ra, rb) = ($c.f[r1 as usize], $c.f[r2 as usize]);
    let (a, b): ($t, $t) = ($get(ra), $get(rb));
    let after = |r: $t, exact: bool| -> u32 { let bad = r.is_nan() && !a.is_nan() && !b.is_nan() || $sig(a) || $sig(b); if bad { NV } else if r.is_infinite() && a.is_finite() && b.is_finite() { OF | NX } else if !exact { NX | if r.is_subnormal() { UF } else { 0 } } else { 0 } };
    match f5 {
        0 => { let r = a + b; let e = r - a == b && r - b == a; put($c, rd, $box_(r)); flag($c, after(r, e || !r.is_finite())); }
        1 => { let r = a - b; let e = a - r == b && r + b == a; put($c, rd, $box_(r)); flag($c, after(r, e || !r.is_finite())); }
        2 => { let r = a * b; let e = !r.is_finite() || a.mul_add(b, -r) == 0.0; put($c, rd, $box_(r)); flag($c, after(r, e)); }
        3 => { let r = a / b; let e = !r.is_finite() || b.is_infinite() || r.mul_add(b, -a) == 0.0; put($c, rd, $box_(r)); flag($c, if b == 0.0 && a.is_finite() && a != 0.0 { DZ } else { after(r, e) }); }
        11 => { let r = a.sqrt(); let e = !r.is_finite() || r.mul_add(r, -a) == 0.0; put($c, rd, $box_(r)); flag($c, if a < 0.0 || $sig(a) { NV } else if e { 0 } else { NX }); }
        4 => {
            // знак меняем в самих битах: число может быть NaN
            let (x, y) = if $fmt { (ra, rb) } else { (s(ra).to_bits() as u64, s(rb).to_bits() as u64) };
            let sg = $sign as u64; let v = match rm { 0 => x & !sg | y & sg, 1 => x & !sg | !y & sg, 2 => x ^ y & sg, _ => return false };
            put($c, rd, if $fmt { v } else { BOX | v });
        }
        5 => {
            let less = if a == b { a.is_sign_negative() } else { a < b };
            let r = if a.is_nan() { b } else if b.is_nan() { a } else if (rm == 0) == less { a } else { b };
            put($c, rd, $box_(r)); flag($c, if $sig(a) || $sig(b) { NV } else { 0 });
        }
        20 => {
            let r = match rm { 2 => a == b, 1 => a < b, 0 => a <= b, _ => return false };
            if rd != 0 { $c.x[rd as usize] = r as u64; }
            flag($c, if rm == 2 && ($sig(a) || $sig(b)) || rm != 2 && (a.is_nan() || b.is_nan()) { NV } else { 0 });
        }
        24 => { let (v, fl) = int(a as f64, rmode, r2 & 3); if rd != 0 { $c.x[rd as usize] = v; } flag($c, fl); }
        26 => {
            let x = $c.x[r1 as usize];
            let (r, back) = match r2 & 3 { 0 => (x as i32 as $t, x as i32 as i128), 1 => (x as u32 as $t, x as u32 as i128), 2 => (x as i64 as $t, x as i64 as i128), _ => (x as $t, x as i128) };
            let mut r = r;
            // «как» в Rust округляет к ближайшему; другие режимы поправляем на соседнее число
            if r as i128 != back { flag($c, NX); r = match rmode { 1 if (r as i128).unsigned_abs() > back.unsigned_abs() => toward(r, 0.0), 2 if r as i128 > back => toward(r, <$t>::NEG_INFINITY), 3 if (r as i128) < back => toward(r, <$t>::INFINITY), _ => r }; }
            put($c, rd, $box_(r));
        }
        28 if rm == 1 => { let v = class(a.is_sign_negative(), a.is_nan(), $sig(a), a.is_infinite(), a == 0.0, a.is_subnormal()); if rd != 0 { $c.x[rd as usize] = v; } }
        28 if rm == 0 => { let v = if $fmt { ra } else { ra as u32 as i32 as i64 as u64 }; if rd != 0 { $c.x[rd as usize] = v; } }
        30 if rm == 0 => { let v = $c.x[r1 as usize]; put($c, rd, if $fmt { v } else { BOX | v as u32 as u64 }); }
        8 => {
            if $fmt { if r2 != 0 { return false; } let v = s(ra); put($c, rd, bd(v as f64)); flag($c, if sig32(v) { NV } else { 0 }); }
            else { if r2 != 1 { return false; } let v = d(ra); let r = v as f32; put($c, rd, bs(r)); flag($c, if sig64(v) { NV } else if v.is_nan() || r as f64 == v { 0 } else if r.is_infinite() { OF | NX } else { NX }); }
        }
        _ => return false,
    }
    true
}} }

trait Step: Copy + PartialOrd { fn step(self, up: bool) -> Self; }
impl Step for f32 { fn step(self, up: bool) -> f32 { if up { self.next_up() } else { self.next_down() } } }
impl Step for f64 { fn step(self, up: bool) -> f64 { if up { self.next_up() } else { self.next_down() } } }
fn toward<T: Step>(v: T, to: T) -> T { v.step(to > v) }

pub fn op(c: &mut Cpu, double: bool, w: u32) -> bool {
    if double { body!(c, w, d, bd, sig64, f64, u64, 1u64 << 63, true) } else { body!(c, w, s, bs, sig32, f32, u32, 1u32 << 31, false) }
}

pub fn fma(c: &mut Cpu, double: bool, w: u32) {
    let (rd, r1, r2, r3) = (w >> 7 & 31, w >> 15 & 31, w >> 20 & 31, w >> 27);
    let (na, nc) = match w & 0x7F { 0x43 => (false, false), 0x47 => (false, true), 0x4B => (true, false), _ => (true, true) };
    // FNMSUB = -(a·b) + c, FNMADD = -(a·b) - c
    if double {
        let (a, b, e) = (d(c.f[r1 as usize]), d(c.f[r2 as usize]), d(c.f[r3 as usize]));
        let r = (if na { -a } else { a }).mul_add(b, if nc { -e } else { e });
        put(c, rd, bd(r)); flag(c, if r.is_nan() && !a.is_nan() && !b.is_nan() && !e.is_nan() || sig64(a) || sig64(b) || sig64(e) { NV } else if r.is_finite() { NX } else { 0 });
    } else {
        let (a, b, e) = (s(c.f[r1 as usize]), s(c.f[r2 as usize]), s(c.f[r3 as usize]));
        let r = (if na { -a } else { a }).mul_add(b, if nc { -e } else { e });
        put(c, rd, bs(r)); flag(c, if r.is_nan() && !a.is_nan() && !b.is_nan() && !e.is_nan() || sig32(a) || sig32(b) || sig32(e) { NV } else if r.is_finite() { NX } else { 0 });
    }
}
