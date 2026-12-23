// Сверка процессора: одна программа считает на обычном компьютере и внутри своего — ответы обязаны совпасть.
// rustc -O check.rs; вывод обеих сборок сравнивается построчно.
use std::hint::black_box as b;
use std::sync::atomic::*;
struct R(u64);
impl R { fn n(&mut self) -> u64 { self.0 ^= self.0 << 13; self.0 ^= self.0 >> 7; self.0 ^= self.0 << 17; self.0 }
    fn pick(&mut self) -> u64 { let v = self.n(); match v % 9 { 0 => 0, 1 => u64::MAX, 2 => i64::MIN as u64, 3 => i64::MAX as u64, 4 => v >> 40 & 0xFF, 5 => (v as i32) as i64 as u64, 6 => i32::MIN as i64 as u64, _ => self.n() } } }
fn h(a: &mut u64, v: u64) { *a = (*a ^ v).wrapping_mul(0x100000001B3).rotate_left(23); }
fn d(v: f64) -> u64 { if v.is_nan() { 7 } else { v.to_bits() } }
fn s(v: f32) -> u64 { if v.is_nan() { 7 } else { v.to_bits() as u64 } }
/// Знак нуля и ответ при сигнальном «не числе» у min и max язык не обещает — их не сверяем.
fn nz<T: PartialEq + Copy + Default>(v: T, x: T, y: T) -> T { if x == y || x != x || y != y { T::default() } else { v } }
macro_rules! run { ($n:literal, $r:ident, $a:ident, $e:block) => {{ let mut $a = 0xCBF29CE484222325u64; for _ in 0..200_000 $e println!("{} {:016x}", $n, $a); }} }
fn main() {
    let mut r = R(0x9E3779B97F4A7C15);
    run!("целые", r, a, { let (x, y) = (b(r.pick()), b(r.pick())); for v in [x.wrapping_add(y), x.wrapping_sub(y), x ^ y, x | y, x & y, x << (y & 63), x >> (y & 63), ((x as i64) >> (y & 63)) as u64, ((x as i64) < y as i64) as u64, (x < y) as u64, x.wrapping_mul(y)] { h(&mut a, v); } });
    run!("32", r, a, { let (x, y) = (b(r.pick()) as u32, b(r.pick()) as u32); for v in [x.wrapping_add(y), x.wrapping_sub(y), x << (y & 31), x >> (y & 31), (x as i32 >> (y & 31)) as u32, x.wrapping_mul(y), x.rotate_left(y & 31), x.leading_zeros(), x.count_ones()] { h(&mut a, v as i32 as i64 as u64); h(&mut a, v as u64); } });
    run!("умножение", r, a, { let (x, y) = (b(r.pick()), b(r.pick())); h(&mut a, (x as u128 * y as u128 >> 64) as u64); h(&mut a, (x as i64 as i128 * y as i64 as i128 >> 64) as u64); h(&mut a, (x as i64 as i128).wrapping_mul(y as i128).wrapping_shr(64) as u64); });
    run!("деление", r, a, { let (x, y) = (b(r.pick()), b(r.pick())); if y != 0 { h(&mut a, x / y); h(&mut a, x % y); h(&mut a, (x as i64).wrapping_div(y as i64) as u64); h(&mut a, (x as i64).wrapping_rem(y as i64) as u64); } let (x, y) = (x as u32, y as u32); if y != 0 { h(&mut a, (x / y) as u64); h(&mut a, (x % y) as u64); h(&mut a, (x as i32).wrapping_div(y as i32) as u64); h(&mut a, (x as i32).wrapping_rem(y as i32) as u64); } });
    run!("f64", r, a, { let (x, y, z) = (b(f64::from_bits(r.pick())), b(f64::from_bits(r.pick())), b((r.pick() as i64 >> 20) as f64 / 64.0)); for v in [x + y, x - y, x * y, x / y, x.sqrt(), z.sqrt(), z * 1.1, z / 3.0, x.mul_add(y, z), z.mul_add(z, -x), nz(x.min(y), x, y), nz(x.max(y), x, y), x.abs(), -x, x.copysign(y), x as f32 as f64] { h(&mut a, d(v)); } h(&mut a, (x < y) as u64 | ((x <= y) as u64) << 1 | ((x == y) as u64) << 2); });
    for k in 0..14 { let mut q = R(77 + k); let mut a = 0u64; for _ in 0..20_000 { let (x, y, z) = (b(f64::from_bits(q.pick())), b(f64::from_bits(q.pick())), b((q.pick() as i64 >> 20) as f64 / 64.0)); h(&mut a, d(match k { 0 => x + y, 1 => x - y, 2 => x * y, 3 => x / y, 4 => x.sqrt(), 5 => z.sqrt(), 6 => z / 3.0, 7 => x.mul_add(y, z), 8 => z.mul_add(z, -x), 9 => nz(x.min(y), x, y), 10 => nz(x.max(y), x, y), 11 => -x, 12 => x.copysign(y), _ => x as f32 as f64 })); } println!("f64.{k} {a:016x}"); }
    run!("f32", r, a, { let (x, y, z) = (b(f32::from_bits(r.pick() as u32)), b(f32::from_bits(r.pick() as u32)), b((r.pick() as i32 >> 9) as f32 / 8.0)); for v in [x + y, x - y, x * y, x / y, x.sqrt(), z.sqrt(), z * 1.1, z / 3.0, x.mul_add(y, z), nz(x.min(y), x, y), nz(x.max(y), x, y), x.abs(), -x, x.copysign(y)] { h(&mut a, s(v)); } h(&mut a, d(x as f64)); h(&mut a, (x < y) as u64 | ((x <= y) as u64) << 1); });
    run!("в целые", r, a, { let q = b(r.pick()); let x = b(f64::from_bits(q)); let z = b((q as i64 >> (q & 31)) as f64 / 7.0); let f = b(f32::from_bits(q as u32)); for v in [x, z] { h(&mut a, v as i64 as u64); h(&mut a, v as u64); h(&mut a, v as i32 as u64); h(&mut a, v as u32 as u64); h(&mut a, d(v.floor())); h(&mut a, d(v.ceil())); h(&mut a, d(v.trunc())); h(&mut a, d(v.round())); h(&mut a, d(v.round_ties_even())); } h(&mut a, f as i64 as u64); h(&mut a, f as u32 as u64); });
    run!("из целых", r, a, { let q = b(r.pick()); for v in [q as f64, q as i64 as f64, q as i32 as f64, q as u32 as f64] { h(&mut a, d(v)); } for v in [q as f32, q as i64 as f32, q as i32 as f32, q as u32 as f32] { h(&mut a, s(v)); } });
    let (w, l) = (AtomicU64::new(1), AtomicU32::new(1));
    run!("атомарные", r, a, { let q = b(r.pick()); let o = Ordering::SeqCst; for v in [w.fetch_add(q, o), w.fetch_xor(q, o), w.swap(q >> 1, o), w.fetch_and(!q, o), w.fetch_or(q << 3, o), w.fetch_max(q, o), w.fetch_min(q ^ 99, o), w.compare_exchange(q, 5, o, o).unwrap_or_else(|x| x)] { h(&mut a, v); } let q = q as u32; for v in [l.fetch_add(q, o), l.fetch_xor(q, o), l.swap(q >> 1, o), l.fetch_and(!q, o), l.fetch_or(q << 3, o), l.fetch_max(q, o), l.fetch_min(q ^ 99, o)] { h(&mut a, v as u64); } });
    let i = AtomicI64::new(0); let j = AtomicI32::new(0);
    run!("атомарные со знаком", r, a, { let q = b(r.pick()) as i64; let o = Ordering::SeqCst; h(&mut a, i.fetch_max(q, o) as u64); h(&mut a, i.fetch_min(q ^ 77, o) as u64); h(&mut a, j.fetch_max(q as i32, o) as u64); h(&mut a, j.fetch_min(q as i32 ^ 77, o) as u64); });
    let mut m = vec![0u8; 20000];
    run!("память", r, a, { let q = r.n(); let p = (q % 19980) as usize; unsafe { let at = m.as_mut_ptr().add(p); match q >> 60 & 7 { 0 => *at = q as u8, 1 => (at as *mut u16).write_unaligned(q as u16), 2 => (at as *mut u32).write_unaligned(q as u32), 3 => (at as *mut u64).write_unaligned(q), 4 => h(&mut a, (at as *const i16).read_unaligned() as u64), 5 => h(&mut a, (at as *const i32).read_unaligned() as u64), 6 => h(&mut a, (at as *const u64).read_unaligned()), _ => h(&mut a, *(at as *const i8) as u64) } } });
    run!("строки", r, a, { let q = r.n(); let t = format!("{:e} {} {:?}", f64::from_bits(q & !(3 << 61)), q as i64, (q as u32) as f32 / 3.0); for c in t.bytes() { h(&mut a, c as u64); } });
}
