//! Выполнение: каждая команда — маленькая функция, которая сразу прыгает в следующую. Так процессор ноутбука почти не простаивает.
//! Цепочка ограничена числом блоков, поэтому, даже если компилятор не превратит вызов в прыжок, стека хватит.

use super::cpu::{C, Cpu, Entry, JC, Op, Stop, TLB};
use super::fpu;

pub type F = unsafe extern "sysv64" fn(&mut Cpu, *const Op, u64, *const Entry, *const Entry, u64);

/// Прыжок в следующую команду блока.
macro_rules! next { ($c:ident, $p:ident, $base:ident, $rd:ident, $wr:ident, $t:expr) => {{ let n = unsafe { $p.add(1) }; return unsafe { ((*n).f)($c, n, $base, $rd, $wr, $t) }; }} }
macro_rules! op { ($(#[$m:meta])* $n:ident ($c:ident, $p:ident, $o:ident, $base:ident, $rd:ident, $wr:ident, $t:ident) $b:block) => {
    #[allow(unused_variables)] $(#[$m])*
    // SAFETY: $p указывает на команду внутри блока; последняя команда блока всегда уводит из него
    unsafe extern "sysv64" fn $n($c: &mut Cpu, $p: *const Op, $base: u64, $rd: *const Entry, $wr: *const Entry, $t: u64) { let $o = unsafe { &*$p }; $b }
} }
/// Простые действия над регистрами: x и y — исходные, i — число из команды.
macro_rules! alu { ($($n:ident |$x:ident, $y:ident, $i:ident| $e:expr;)*) => { $(op!($n(c, p, o, base, rd, wr, t) {
    #[allow(unused_variables)] let ($x, $y, $i) = (c.x[o.a as usize], c.x[o.b as usize], o.imm as i64 as u64);
    c.x[o.d as usize] = $e; next!(c, p, base, rd, wr, t)
});)* } }
macro_rules! br { ($($n:ident |$x:ident, $y:ident| $e:expr;)*) => { $(op!($n(c, p, o, base, rd, wr, t) {
    let ($x, $y) = (c.x[o.a as usize], c.x[o.b as usize]);
    if $e { go!(c, p, base.wrapping_add(o.imm as i64 as u64), rd, wr, t) } next!(c, p, base, rd, wr, t)
});)* } }
/// Переход в другой блок.
macro_rules! go { ($c:ident, $p:ident, $to:expr, $rd:ident, $wr:ident, $t:ident) => {{
    let to: u64 = $to; let j = $c.jumps[(to >> 1) as usize & (JC - 1)];
    $c.pc = to;
    if j.pc == to && j.epoch == $c.epoch && $t > 1 { $c.done += j.len; return unsafe { ((*j.at).f)($c, j.at, to, $rd, $wr, $t - 1) }; }
    return unsafe { enter($c, $p, to, $rd, $wr, $t - 1) };
}} }

fn w(v: i32) -> u64 { v as i64 as u64 }

/// Вход в блок длинной дорогой: найти, разобрать, при ошибке — в обработчик ядра.
unsafe extern "sysv64" fn enter(c: &mut Cpu, _: *const Op, _: u64, _: *const Entry, _: *const Entry, t: u64) {
    if t == 0 { c.stop = Stop::Tick; return; }
    // SAFETY: run ставит ram и dev на всё время работы
    let ram = unsafe { &mut *c.ram };
    let (at, len) = loop {
        match c.find(ram) { Ok(b) => break b, Err((n, v)) => c.trap(n, v) }
    };
    c.done += len;
    let (rd, wr) = c.tables(); let pc = c.pc;
    unsafe { ((*at).f)(c, at, pc, rd, wr, t) }
}
pub fn start(c: &mut Cpu, t: u64) { let n = std::ptr::null(); unsafe { enter(c, n, 0, n as _, n as _, t) } }

macro_rules! fault { ($c:ident, $p:ident, $o:ident, $base:ident, $rd:ident, $wr:ident, $t:ident, $e:expr) => {{ let (n, v) = $e; $c.pc = $base.wrapping_add($o.h as u64); $c.trap(n, v); return unsafe { enter($c, $p, 0, $rd, $wr, $t) }; }} }

op!(ill(c, p, o, base, rd, wr, t) { fault!(c, p, o, base, rd, wr, t, (2, o.imm as u32 as u64)) });
op!(ebreak(c, p, o, base, rd, wr, t) { fault!(c, p, o, base, rd, wr, t, (3, base.wrapping_add(o.h as u64))) });
op!(next(c, p, o, base, rd, wr, t) { go!(c, p, base.wrapping_add(o.h as u64), rd, wr, t) });
op!(auipc(c, p, o, base, rd, wr, t) { c.x[o.d as usize] = base.wrapping_add(o.imm as i64 as u64); next!(c, p, base, rd, wr, t) });
op!(jal(c, p, o, base, rd, wr, t) { c.x[o.d as usize] = base.wrapping_add(o.h as u64); go!(c, p, base.wrapping_add(o.imm as i64 as u64), rd, wr, t) });
op!(jalr(c, p, o, base, rd, wr, t) { let to = c.x[o.a as usize].wrapping_add(o.imm as i64 as u64) & !1; c.x[o.d as usize] = base.wrapping_add(o.h as u64); go!(c, p, to, rd, wr, t) });
br! { beq |x, y| x == y; bne |x, y| x != y; blt |x, y| (x as i64) < y as i64; bge |x, y| x as i64 >= y as i64; bltu |x, y| x < y; bgeu |x, y| x >= y; }

alu! {
    li |x, y, i| i; mv |x, y, i| x; addi |x, y, i| x.wrapping_add(i); slti |x, y, i| ((x as i64) < i as i64) as u64; sltiu |x, y, i| (x < i) as u64;
    xori |x, y, i| x ^ i; ori |x, y, i| x | i; andi |x, y, i| x & i; slli |x, y, i| x << (i & 63); srli |x, y, i| x >> (i & 63); srai |x, y, i| (x as i64 >> (i & 63)) as u64;
    addiw |x, y, i| w((x as i32).wrapping_add(i as i32)); slliw |x, y, i| w((x as i32) << (i & 31)); srliw |x, y, i| w((x as u32 >> (i & 31)) as i32); sraiw |x, y, i| w(x as i32 >> (i & 31));
    add |x, y, i| x.wrapping_add(y); sub |x, y, i| x.wrapping_sub(y); sll |x, y, i| x << (y & 63); slt |x, y, i| ((x as i64) < y as i64) as u64; sltu |x, y, i| (x < y) as u64;
    xor |x, y, i| x ^ y; srl |x, y, i| x >> (y & 63); sra |x, y, i| (x as i64 >> (y & 63)) as u64; or |x, y, i| x | y; and |x, y, i| x & y;
    addw |x, y, i| w((x as i32).wrapping_add(y as i32)); subw |x, y, i| w((x as i32).wrapping_sub(y as i32)); sllw |x, y, i| w((x as i32) << (y & 31)); srlw |x, y, i| w((x as u32 >> (y & 31)) as i32); sraw |x, y, i| w(x as i32 >> (y & 31));
    mul |x, y, i| x.wrapping_mul(y); mulh |x, y, i| ((x as i64 as i128 * y as i64 as i128) >> 64) as u64; mulhu |x, y, i| ((x as u128 * y as u128) >> 64) as u64; mulhsu |x, y, i| ((x as i64 as i128 * y as i128) >> 64) as u64;
    div |x, y, i| if y == 0 { u64::MAX } else { (x as i64).wrapping_div(y as i64) as u64 }; divu |x, y, i| x.checked_div(y).unwrap_or(u64::MAX);
    rem |x, y, i| if y == 0 { x } else { (x as i64).wrapping_rem(y as i64) as u64 }; remu |x, y, i| if y == 0 { x } else { x % y };
    mulw |x, y, i| w((x as i32).wrapping_mul(y as i32)); divw |x, y, i| if y as i32 == 0 { u64::MAX } else { w((x as i32).wrapping_div(y as i32)) }; divuw |x, y, i| (x as u32).checked_div(y as u32).map_or(u64::MAX, |v| w(v as i32));
    remw |x, y, i| if y as i32 == 0 { w(x as i32) } else { w((x as i32).wrapping_rem(y as i32)) }; remuw |x, y, i| w(if y as u32 == 0 { x as u32 } else { x as u32 % y as u32 } as i32);
    shadd |x, y, i| (x << (i & 63)).wrapping_add(y);
}
op!(cut(c, p, o, base, rd, wr, t) { c.x[o.d as usize] = c.x[o.a as usize] << (o.b & 63) >> (o.imm & 63); next!(c, p, base, rd, wr, t) });

// ---- память

trait Val: Copy { const Z: u64; fn wide(self) -> u64; fn cut(v: u64) -> Self; }
macro_rules! val { ($($t:ty)*) => { $(impl Val for $t { const Z: u64 = size_of::<$t>() as u64; fn wide(self) -> u64 { self as i64 as u64 } fn cut(v: u64) -> $t { v as $t } })* } }
val! { i8 i16 i32 u8 u16 u32 u64 }

/// Быстрая дорога: страница проверена раньше и записана в таблицу.
#[inline(always)]
unsafe fn quick<T: Val>(t: *const Entry, va: u64) -> Option<*mut T> {
    // SAFETY: номер в таблице меньше её размера; запись есть только у целой страницы памяти гостя, а адрес выровнен и из неё не выходит
    let e = unsafe { *t.add((va >> 12) as usize & (TLB - 1)) };
    if va & !(4096 - T::Z) == e.tag { Some(va.wrapping_add(e.add) as *mut T) } else { None }
}

macro_rules! load { ($n:ident, $slow:ident, |$c:ident, $o:ident, $b:ident| $va:expr, |$k:ident, $q:ident, $v:ident| $set:expr) => {
    unsafe extern "sysv64" fn $n<T: Val>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) {
        let o = unsafe { &*p }; let va: u64 = { let ($c, $o, $b) = (&*c, o, base); $va };
        if let Some(at) = unsafe { quick::<T>(rd, va) } { { let ($k, $q, $v) = (&mut *c, o, unsafe { *at }.wide()); $set } next!(c, p, base, rd, wr, t) }
        unsafe { $slow::<T>(c, p, base, rd, wr, t) }
    }
    #[cold]
    unsafe extern "sysv64" fn $slow<T: Val>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) {
        let o = unsafe { &*p }; let va: u64 = { let ($c, $o, $b) = (&*c, o, base); $va };
        // SAFETY: ram и dev живут всё время работы, других ссылок на них сейчас нет
        let (ram, dev) = unsafe { (&mut *c.ram, &mut *c.dev) };
        match c.load_slow(ram, dev, va, T::Z as u32) {
            Ok(v) => { { let ($k, $q, $v) = (&mut *c, o, T::cut(v).wide()); $set } next!(c, p, base, rd, wr, t) }
            Err(e) => fault!(c, p, o, base, rd, wr, t, e),
        }
    }
} }
load!(ld, ld_slow, |c, o, _b| c.x[o.a as usize].wrapping_add(o.imm as i64 as u64), |c, o, v| c.x[o.d as usize] = v);
load!(ldrel, ldrel_slow, |_c, o, b| b.wrapping_add(o.imm as i64 as u64), |c, o, v| c.x[o.d as usize] = v);
// дробные регистры — следом за состоянием: пометка «дробные трогали» нужна ядру при смене программы
load!(fld_on, fld_slow, |c, o, _b| c.x[o.a as usize].wrapping_add(o.imm as i64 as u64), |c, o, v| { c.f[o.d as usize & 31] = if T::Z == 4 { v | !0 << 32 } else { v }; c.status |= 3 << 13; });
unsafe extern "sysv64" fn fld<T: Val>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) { if c.status & 3 << 13 == 0 { return unsafe { ill(c, p, base, rd, wr, t) }; } unsafe { fld_on::<T>(c, p, base, rd, wr, t) } }

macro_rules! store { ($n:ident, $slow:ident, |$c:ident, $o:ident| $v:expr) => {
    unsafe extern "sysv64" fn $n<T: Val>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) {
        let o = unsafe { &*p }; let va = c.x[o.a as usize].wrapping_add(o.imm as i64 as u64);
        if let Some(at) = unsafe { quick::<T>(wr, va) } { let v: u64 = { let ($c, $o) = (&*c, o); $v }; unsafe { *at = T::cut(v) }; next!(c, p, base, rd, wr, t) }
        unsafe { $slow::<T>(c, p, base, rd, wr, t) }
    }
    #[cold]
    unsafe extern "sysv64" fn $slow<T: Val>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) {
        let o = unsafe { &*p }; let va = c.x[o.a as usize].wrapping_add(o.imm as i64 as u64); let v: u64 = { let ($c, $o) = (&*c, o); $v };
        // SAFETY: как при чтении
        let (ram, dev) = unsafe { (&mut *c.ram, &mut *c.dev) };
        match c.store_slow(ram, dev, va, T::Z as u32, v) {
            // устройство о чём-то попросили — заканчиваем блок и отдаём управление ему
            Ok(()) => { let t = if dev.busy() { 1 } else { t }; next!(c, p, base, rd, wr, t) }
            Err(e) => fault!(c, p, o, base, rd, wr, t, e),
        }
    }
} }
store!(sd, sd_slow, |c, o| c.x[o.b as usize]);
store!(fsd_on, fsd_slow, |c, o| c.f[o.b as usize & 31]);
unsafe extern "sysv64" fn fsd<T: Val>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) { if c.status & 3 << 13 == 0 { return unsafe { ill(c, p, base, rd, wr, t) }; } unsafe { fsd_on::<T>(c, p, base, rd, wr, t) } }

/// Атомарные операции: процессор один, поэтому хватает «прочитал — записал» без остановки между ними.
fn atomic<const Z: u32>(c: &mut Cpu, kind: u8, va: u64, b: u64) -> Result<u64, (u64, u64)> {
    let lr = kind == 2;
    if va & (Z as u64 - 1) != 0 { return Err((if lr { 4 } else { 6 }, va)); }
    // SAFETY: как при чтении
    let (ram, dev) = unsafe { (&mut *c.ram, &mut *c.dev) };
    let wide = |v: u64| if Z == 4 { w(v as i32) } else { v };
    if lr { let v = c.load_slow(ram, dev, va, Z)?; c.reserve = va; return Ok(wide(v)); }
    if kind == 3 { let ok = c.reserve == va; c.reserve = u64::MAX; if ok { c.store_slow(ram, dev, va, Z, b)?; } return Ok(!ok as u64); }
    c.writable(ram, va)?;
    let old = wide(c.load_slow(ram, dev, va, Z)?); let b = wide(b);
    // у коротких чисел знак протянут — сравнение без знака от этого не меняется
    let new = match kind { 1 => b, 0 => old.wrapping_add(b), 4 => old ^ b, 12 => old & b, 8 => old | b, 16 => (old as i64).min(b as i64) as u64, 20 => (old as i64).max(b as i64) as u64, 24 => old.min(b), _ => old.max(b) };
    c.store_slow(ram, dev, va, Z, new)?;
    Ok(old)
}
unsafe extern "sysv64" fn amo<const Z: u32, const K: u8>(c: &mut Cpu, p: *const Op, base: u64, rd: *const Entry, wr: *const Entry, t: u64) {
    let o = unsafe { &*p };
    match atomic::<Z>(c, K, c.x[o.a as usize], c.x[o.b as usize]) { Ok(v) => { c.x[o.d as usize] = v; next!(c, p, base, rd, wr, t) } Err(e) => fault!(c, p, o, base, rd, wr, t, e) }
}

// ---- дробные и служебные

op!(fop_s(c, p, o, base, rd, wr, t) { if c.status & 3 << 13 == 0 || !fpu::op(c, false, o.imm as u32) { fault!(c, p, o, base, rd, wr, t, (2, o.imm as u32 as u64)) } next!(c, p, base, rd, wr, t) });
op!(fop_d(c, p, o, base, rd, wr, t) { if c.status & 3 << 13 == 0 || !fpu::op(c, true, o.imm as u32) { fault!(c, p, o, base, rd, wr, t, (2, o.imm as u32 as u64)) } next!(c, p, base, rd, wr, t) });
op!(fma_s(c, p, o, base, rd, wr, t) { if c.status & 3 << 13 == 0 { fault!(c, p, o, base, rd, wr, t, (2, 0)) } fpu::fma(c, false, o.imm as u32); next!(c, p, base, rd, wr, t) });
op!(fma_d(c, p, o, base, rd, wr, t) { if c.status & 3 << 13 == 0 { fault!(c, p, o, base, rd, wr, t, (2, 0)) } fpu::fma(c, true, o.imm as u32); next!(c, p, base, rd, wr, t) });
op!(csr(c, p, o, base, rd, wr, t) {
    // b — вид операции, a — регистр или само число
    let n = o.imm as u32 & 4095; let arg = if o.b & 4 != 0 { o.a as u64 } else { c.x[o.a as usize] };
    let write = o.b & 3 == 1 || o.a != 0;
    let Some(old) = c.csr_read(n) else { fault!(c, p, o, base, rd, wr, t, (2, 0)) };
    if write && !c.csr_write(n, match o.b & 3 { 1 => arg, 2 => old | arg, _ => old & !arg }) { fault!(c, p, o, base, rd, wr, t, (2, 0)) }
    c.x[o.d as usize] = old;
    c.pc = base.wrapping_add(o.h as u64 + 4);
    // могли разрешить прерывания, и одно уже ждёт
    if write && c.pending() { c.interrupt(); }
    unsafe { enter(c, p, 0, rd, wr, t) }
});
op!(ecall(c, p, o, base, rd, wr, t) {
    c.pc = base.wrapping_add(o.h as u64);
    if c.user { c.trap(8, 0); return unsafe { enter(c, p, 0, rd, wr, t) }; }
    c.pc = c.pc.wrapping_add(4); c.stop = Stop::Sbi;
});
op!(sret(c, p, o, base, rd, wr, t) {
    if c.user { fault!(c, p, o, base, rd, wr, t, (2, 0)) }
    let s = c.status; c.pc = c.sepc; c.mode(s & 1 << 8 == 0);
    c.status = s & !(1 << 1 | 1 << 8) | 1 << 5 | if s & 1 << 5 != 0 { 1 << 1 } else { 0 };
    if c.pending() { c.interrupt(); }
    unsafe { enter(c, p, 0, rd, wr, t) }
});
op!(wfi(c, p, o, base, rd, wr, t) {
    if c.user { fault!(c, p, o, base, rd, wr, t, (2, 0)) }
    c.pc = base.wrapping_add(o.h as u64 + 4);
    if c.pending() { return unsafe { enter(c, p, 0, rd, wr, t) }; }
    c.stop = Stop::Idle;
});
op!(sfence(c, p, o, base, rd, wr, t) { if c.user { fault!(c, p, o, base, rd, wr, t, (2, 0)) } if o.a == 0 { c.flush() } else { c.flush_page(c.x[o.a as usize]) } c.pc = base.wrapping_add(o.h as u64 + 4); unsafe { enter(c, p, 0, rd, wr, t) } });
op!(fencei(c, p, o, base, rd, wr, t) { c.epoch += 2; c.pc = base.wrapping_add(o.h as u64 + 4); unsafe { enter(c, p, 0, rd, wr, t) } });

/// Чем выполнять команду.
pub fn handler(c: C, k: u8) -> F {
    macro_rules! kinds { ($z:literal) => { match k { 0 => amo::<$z, 0>, 1 => amo::<$z, 1>, 4 => amo::<$z, 4>, 8 => amo::<$z, 8>, 12 => amo::<$z, 12>, 16 => amo::<$z, 16>, 20 => amo::<$z, 20>, 24 => amo::<$z, 24>, _ => amo::<$z, 28> } } }
    match c {
        C::ILL | C::NOP => ill, C::LI => li, C::AUIPC => auipc, C::JAL => jal, C::JALR => jalr, C::BEQ => beq, C::BNE => bne, C::BLT => blt, C::BGE => bge, C::BLTU => bltu, C::BGEU => bgeu,
        C::LB => ld::<i8>, C::LH => ld::<i16>, C::LW => ld::<i32>, C::LD => ld::<u64>, C::LBU => ld::<u8>, C::LHU => ld::<u16>, C::LWU => ld::<u32>, C::SB => sd::<u8>, C::SH => sd::<u16>, C::SW => sd::<u32>, C::SD => sd::<u64>,
        C::ADDI => addi, C::SLTI => slti, C::SLTIU => sltiu, C::XORI => xori, C::ORI => ori, C::ANDI => andi, C::SLLI => slli, C::SRLI => srli, C::SRAI => srai, C::ADDIW => addiw, C::SLLIW => slliw, C::SRLIW => srliw, C::SRAIW => sraiw,
        C::ADD => add, C::SUB => sub, C::SLL => sll, C::SLT => slt, C::SLTU => sltu, C::XOR => xor, C::SRL => srl, C::SRA => sra, C::OR => or, C::AND => and, C::ADDW => addw, C::SUBW => subw, C::SLLW => sllw, C::SRLW => srlw, C::SRAW => sraw, C::MV => mv,
        C::MUL => mul, C::MULH => mulh, C::MULHSU => mulhsu, C::MULHU => mulhu, C::DIV => div, C::DIVU => divu, C::REM => rem, C::REMU => remu, C::MULW => mulw, C::DIVW => divw, C::DIVUW => divuw, C::REMW => remw, C::REMUW => remuw,
        C::LRW => amo::<4, 2>, C::LRD => amo::<8, 2>, C::SCW => amo::<4, 3>, C::SCD => amo::<8, 3>, C::AMOW => kinds!(4), C::AMOD => kinds!(8),
        C::FENCEI => fencei, C::ECALL => ecall, C::EBREAK => ebreak, C::SRET => sret, C::WFI => wfi, C::SFENCE => sfence, C::CSR => csr,
        C::FLW => fld::<u32>, C::FLD => fld::<u64>, C::FSW => fsd::<u32>, C::FSD => fsd::<u64>, C::FOPS => fop_s, C::FOPD => fop_d, C::FMAS => fma_s, C::FMAD => fma_d,
        C::NEXT => next, C::LDREL => ldrel::<u64>, C::CUT => cut, C::SHADD => shadd,
    }
}
