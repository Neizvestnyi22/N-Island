//! Процессор RISC-V (RV64GC): разбор команд в готовые блоки, их выполнение, страницы памяти Sv39.
//! Команды разбираются один раз и дальше берутся из запаса — поэтому Linux внутри не тормозит.
//! Память гостя — отдельный кусок; ни один адрес гостя не превращается в указатель, пока страница не проверена.

use super::dev::Devices;
use super::exec;
use super::ram::{Ram, BASE};

const BLOCK: usize = 60;
pub const TLB: usize = 512;
pub const JC: usize = 16384;
const BC: usize = 32768;
const ARENA: usize = 1 << 20;

/// Команда, готовая к выполнению: f — чем выполнять, h — смещение от начала блока (у вызовов — куда вернуться).
#[derive(Clone, Copy)]
#[repr(C)]
pub struct Op { pub f: exec::F, pub d: u8, pub a: u8, pub b: u8, pub h: u8, pub imm: i32 }

/// Команда сразу после разбора.
#[derive(Clone, Copy)]
struct Raw { c: C, d: u8, a: u8, b: u8, k: u8, imm: i32 }

macro_rules! ops { ($($n:ident)*) => { #[allow(non_camel_case_types, clippy::upper_case_acronyms)] #[derive(Clone, Copy, PartialEq, PartialOrd)] pub enum C { $($n),* } } }
ops! {
    ILL LI AUIPC JAL JALR BEQ BNE BLT BGE BLTU BGEU
    LB LH LW LD LBU LHU LWU SB SH SW SD
    ADDI SLTI SLTIU XORI ORI ANDI SLLI SRLI SRAI ADDIW SLLIW SRLIW SRAIW
    ADD SUB SLL SLT SLTU XOR SRL SRA OR AND ADDW SUBW SLLW SRLW SRAW MV
    MUL MULH MULHSU MULHU DIV DIVU REM REMU MULW DIVW DIVUW REMW REMUW
    LRW LRD SCW SCD AMOW AMOD
    NOP FENCEI ECALL EBREAK SRET WFI SFENCE CSR
    FLW FLD FSW FSD FOPS FOPD FMAS FMAD NEXT LDREL CUT SHADD
}
use C::*;

#[derive(Clone, Copy)]
pub struct Entry { pub tag: u64, pub add: u64 }
const NONE: Entry = Entry { tag: u64::MAX, add: 0 };

#[derive(Clone, Copy)]
struct Block { pa: u64, gen_: u32, at: u32, len: u32 }
#[derive(Clone, Copy)]
pub struct Jump { pub pc: u64, pub epoch: u64, pub at: *const Op, pub len: u64 }

#[derive(Clone, Copy, PartialEq)]
pub enum Access { Read = 0, Write = 1, Exec = 2 }

/// Ошибка обращения: номер исключения RISC-V и адрес.
pub type Fault = (u64, u64);

#[derive(Clone, Copy, PartialEq)]
pub enum Stop { Tick, Idle, Sbi }

#[repr(C)]
pub struct Cpu {
    /// Регистров 32, место с запасом: номер из одного байта не выйдет за край; 63 — «в никуда».
    pub x: [u64; 256], pub f: [u64; 32], pub pc: u64,
    pub user: bool,
    pub status: u64, pub sie: u64, pub sip: u64, pub stvec: u64, pub scounteren: u64, pub sscratch: u64, pub sepc: u64, pub scause: u64, pub stval: u64, pub satp: u64, pub senvcfg: u64,
    pub fflags: u32, pub frm: u32,
    pub timecmp: u64, pub reserve: u64, pub done: u64,
    pub now: u64,
    pub ram: *mut Ram, pub dev: *mut Devices, pub stop: Stop,
    tlb: Box<[[[Entry; TLB]; 3]; 3]>,
    huge: [bool; 2],
    /// Номер «эпохи» разобранного кода; младший бит — режим программы.
    pub epoch: u64,
    pub jumps: Box<[Jump; JC]>, blocks: Box<[Block; BC]>, arena: Vec<Op>,
    gens: Vec<u32>, code: Vec<bool>,
}

// SAFETY: указатели ведут в память самого процессора (команды) или пусты, пока он не работает; потоку передаётся весь целиком
unsafe impl Send for Cpu {}

pub const SSIP: u64 = 1 << 1; pub const STIP: u64 = 1 << 5; pub const SEIP: u64 = 1 << 9;
const SIE: u64 = 1 << 1; const SPIE: u64 = 1 << 5; const SPP: u64 = 1 << 8; const FS: u64 = 3 << 13; const SUM: u64 = 1 << 18; const MXR: u64 = 1 << 19;
const STATUS_W: u64 = SIE | SPIE | SPP | FS | SUM | MXR;

fn boxed<T: Copy, const N: usize>(v: T) -> Box<[T; N]> { vec![v; N].into_boxed_slice().try_into().ok().unwrap() }

impl Cpu {
    pub fn new(pages: usize) -> Self {
        Cpu {
            x: [0; 256], f: [0; 32], pc: 0, user: false, status: 0, sie: 0, sip: 0, stvec: 0, scounteren: 0, sscratch: 0, sepc: 0, scause: 0, stval: 0, satp: 0, senvcfg: 0,
            fflags: 0, frm: 0, timecmp: u64::MAX, reserve: u64::MAX, done: 0, now: 0, ram: std::ptr::null_mut(), dev: std::ptr::null_mut(), stop: Stop::Tick,
            tlb: boxed([[NONE; TLB]; 3]), huge: [false; 2], epoch: 2,
            jumps: boxed(Jump { pc: u64::MAX, epoch: 0, at: std::ptr::null(), len: 0 }), blocks: boxed(Block { pa: u64::MAX, gen_: 0, at: 0, len: 0 }), arena: Vec::with_capacity(ARENA),
            gens: vec![0; pages], code: vec![false; pages],
        }
    }

    // ---- память

    #[inline(always)]
    pub fn set(&self) -> usize { if self.user { 0 } else if self.status & SUM != 0 { 2 } else { 1 } }

    pub fn mode(&mut self, user: bool) { self.user = user; self.epoch = self.epoch & !1 | user as u64; }
    pub fn tables(&self) -> (*const Entry, *const Entry) { let s = self.set(); (self.tlb[s][0].as_ptr(), self.tlb[s][1].as_ptr()) }

    pub fn flush(&mut self) { for s in self.tlb.iter_mut() { for t in s.iter_mut() { t.fill(NONE); } } self.huge = [false; 2]; self.epoch += 2; }

    pub fn flush_page(&mut self, va: u64) {
        if self.huge[(va >> 63) as usize] { return self.flush(); }
        let i = (va >> 12) as usize & (TLB - 1);
        for s in self.tlb.iter_mut() { for t in s.iter_mut() { t[i] = NONE; } }
        self.epoch += 2;
    }

    /// Виртуальный адрес → физический, с правами. Отметки «читали» и «писали» ставим сами.
    fn walk(&mut self, ram: &mut Ram, va: u64, how: Access) -> Result<u64, Fault> {
        if self.satp >> 60 != 8 { return Ok(va); }
        let bad = ([13, 15, 12][how as usize], va);
        if ((va as i64) << 25 >> 25) as u64 != va { return Err(bad); }
        let mut table = (self.satp & ((1 << 44) - 1)) << 12;
        let mut level = 2i32;
        loop {
            let at = table + ((va >> (12 + 9 * level)) & 511) * 8;
            let Some(pte) = ram.get64(at) else { return Err(([5, 7, 1][how as usize], va)) };
            if pte & 1 == 0 || pte & 6 == 4 { return Err(bad); }
            let ppn = (pte >> 10) & ((1 << 44) - 1);
            if pte & 14 == 0 { level -= 1; if level < 0 { return Err(bad); } table = ppn << 12; continue; }
            let u = pte & 16 != 0;
            if self.user != u && (self.user || how == Access::Exec || self.status & SUM == 0) { return Err(bad); }
            let ok = match how { Access::Read => pte & 2 != 0 || self.status & MXR != 0 && pte & 8 != 0, Access::Write => pte & 4 != 0, Access::Exec => pte & 8 != 0 };
            let low = (1u64 << (9 * level)) - 1;
            if !ok || ppn & low != 0 { return Err(bad); }
            let want = pte | 64 | if how == Access::Write { 128 } else { 0 };
            if want != pte { ram.set64(at, want); }
            if level > 0 { self.huge[(va >> 63) as usize] = true; }
            return Ok(((ppn | ((va >> 12) & low)) << 12) | (va & 4095));
        }
    }

    fn fill(&mut self, ram: &mut Ram, va: u64, pa: u64, how: Access) {
        let Some(host) = ram.page(pa) else { return };
        if how == Access::Write && self.code[((pa - BASE) >> 12) as usize] { return; }
        let s = self.set();
        self.tlb[s][how as usize][(va >> 12) as usize & (TLB - 1)] = Entry { tag: va & !4095, add: (host as u64).wrapping_sub(va & !4095) };
    }

    pub fn load_slow(&mut self, ram: &mut Ram, bus: &mut Devices, va: u64, size: u32) -> Result<u64, Fault> {
        if va & (size as u64 - 1) != 0 && (va & 4095) + size as u64 > 4096 {
            let mut v = 0;
            for i in 0..size { v |= self.load_slow(ram, bus, va.wrapping_add(i as u64), 1)? << (8 * i); }
            return Ok(v);
        }
        let pa = self.walk(ram, va, Access::Read)?;
        if let Some(v) = ram.read(pa, size) { self.fill(ram, va, pa, Access::Read); return Ok(v); }
        if super::dev::known(pa) { return Ok(bus.read(pa, size)); }
        Err((5, va))
    }

    pub fn store_slow(&mut self, ram: &mut Ram, bus: &mut Devices, va: u64, size: u32, v: u64) -> Result<(), Fault> {
        if va & (size as u64 - 1) != 0 && (va & 4095) + size as u64 > 4096 {
            // сначала обе страницы: запись не должна остаться наполовину
            self.walk(ram, va, Access::Write)?; self.walk(ram, va.wrapping_add(size as u64 - 1), Access::Write)?;
            for i in 0..size { self.store_slow(ram, bus, va.wrapping_add(i as u64), 1, v >> (8 * i))?; }
            return Ok(());
        }
        let pa = self.walk(ram, va, Access::Write)?;
        if ram.write(pa, size, v) { self.wrote(pa); self.fill(ram, va, pa, Access::Write); return Ok(()); }
        if super::dev::known(pa) { bus.write(pa, v); return Ok(()); }
        Err((7, va))
    }

    /// Записали в страницу, где лежал разобранный код, — разобранное больше не годится.
    pub fn wrote(&mut self, pa: u64) {
        let p = ((pa - BASE) >> 12) as usize;
        if self.code[p] { self.code[p] = false; self.gens[p] = self.gens[p].wrapping_add(1); self.epoch += 2; }
    }

    // ---- прерывания

    pub fn trap(&mut self, cause: u64, tval: u64) {
        self.sepc = self.pc; self.scause = cause; self.stval = tval; self.reserve = u64::MAX;
        let s = self.status;
        self.status = s & !(SIE | SPIE | SPP) | if s & SIE != 0 { SPIE } else { 0 } | if self.user { 0 } else { SPP };
        self.mode(false);
        self.pc = (self.stvec & !3) + if cause >> 63 != 0 && self.stvec & 1 != 0 { (cause & 63) * 4 } else { 0 };
    }

    pub fn pending(&self) -> bool { self.sip & self.sie != 0 }

    pub fn interrupt(&mut self) {
        let p = self.sip & self.sie;
        if p == 0 || !(self.user || self.status & SIE != 0) { return; }
        let n = if p & SEIP != 0 { 9 } else if p & SSIP != 0 { 1 } else { 5 };
        self.trap(1 << 63 | n, 0);
    }

    pub fn csr_read(&mut self, n: u32) -> Option<u64> {
        let fs = self.status & FS != 0;
        if self.user && n >> 8 & 3 != 0 { return None; }
        Some(match n {
            0x001 if fs => self.fflags as u64, 0x002 if fs => self.frm as u64, 0x003 if fs => (self.fflags | self.frm << 5) as u64,
            0xC00 | 0xC02 => self.done, 0xC01 => self.now,
            0x100 => self.status | 2 << 32 | if self.status & FS == FS { 1 << 63 } else { 0 },
            0x104 => self.sie, 0x105 => self.stvec, 0x106 => self.scounteren, 0x10A => self.senvcfg,
            0x140 => self.sscratch, 0x141 => self.sepc, 0x142 => self.scause, 0x143 => self.stval, 0x144 => self.sip, 0x14D => self.timecmp, 0x180 => self.satp,
            _ => return None,
        })
    }

    pub fn csr_write(&mut self, n: u32, v: u64) -> bool {
        if n >> 10 == 3 || self.user && n >> 8 & 3 != 0 { return false; }
        let fs = self.status & FS != 0;
        match n {
            0x001 if fs => { self.fflags = v as u32 & 31; self.status |= FS; } 0x002 if fs => { self.frm = v as u32 & 7; self.status |= FS; }
            0x003 if fs => { self.fflags = v as u32 & 31; self.frm = v as u32 >> 5 & 7; self.status |= FS; }
            0x100 => { let was = self.status; self.status = v & STATUS_W; if (was ^ v) & MXR != 0 { self.flush(); } }
            0x104 => self.sie = v & (SSIP | STIP | SEIP), 0x105 => self.stvec = v & !2, 0x106 => self.scounteren = v & 7, 0x10A => self.senvcfg = v & 1,
            0x140 => self.sscratch = v, 0x141 => self.sepc = v & !1, 0x142 => self.scause = v, 0x143 => self.stval = v,
            0x144 => self.sip = self.sip & !SSIP | v & SSIP,
            0x14D => { self.timecmp = v; if v > self.now { self.sip &= !STIP; } }
            // номеров пространств нет: Linux сам сбрасывает таблицу при смене процесса
            0x180 => if v >> 60 == 0 || v >> 60 == 8 { self.satp = v & !(0xFFFF << 44); self.flush(); },
            _ => return false,
        }
        true
    }

    // ---- блоки

    /// Готовый блок для этого адреса.
    pub fn find(&mut self, ram: &mut Ram) -> Result<(*const Op, u64), Fault> {
        let pc = self.pc;
        let s = self.set(); let i = (pc >> 12) as usize & (TLB - 1);
        let e = self.tlb[s][2][i];
        let pa = if e.tag == pc & !4095 { ram.back(pc.wrapping_add(e.add)) } else { let pa = self.walk(ram, pc, Access::Exec)?; if ram.page(pa).is_none() { return Err((1, pc)); } self.fill(ram, pc, pa, Access::Exec); pa };
        let page = ((pa - BASE) >> 12) as usize;
        let slot = (pa >> 1) as usize & (BC - 1);
        let b = self.blocks[slot];
        let (at, len) = if b.pa == pa && b.gen_ == self.gens[page] { (b.at, b.len) } else {
            let (at, len, keep) = self.decode(ram, pa, pc)?;
            if !keep { return Ok((self.arena[at as usize..].as_ptr(), len as u64)); }
            if !self.code[page] {
                self.code[page] = true;
                // раньше в эту страницу можно было писать напрямую — теперь только с проверкой
                let host = ram.page(pa).unwrap() as u64;
                for s in self.tlb.iter_mut() { for e in s[1].iter_mut() { if e.tag != u64::MAX && e.tag.wrapping_add(e.add) == host { *e = NONE; } } }
            }
            self.blocks[slot] = Block { pa, gen_: self.gens[page], at, len };
            (at, len)
        };
        let (at, len) = (self.arena[at as usize..].as_ptr(), len as u64);
        self.jumps[(pc >> 1) as usize & (JC - 1)] = Jump { pc, epoch: self.epoch, at, len };
        Ok((at, len))
    }

    fn decode(&mut self, ram: &mut Ram, pa: u64, pc: u64) -> Result<(u32, u32, bool), Fault> {
        if self.arena.len() + BLOCK + 2 > ARENA { self.arena.clear(); for b in self.blocks.iter_mut() { b.pa = u64::MAX; } self.epoch += 2; }
        let at = self.arena.len();
        let mut off = 0u64; let mut keep = true; let mut raw: Vec<(Raw, u8)> = Vec::with_capacity(BLOCK);
        loop {
            let left = 4096 - (pa + off & 4095);
            let half = ram.read(pa + off, 2).unwrap_or(0) as u32;
            let (word, len) = if half & 3 != 3 { (half, 2) } else if left >= 4 { (ram.read(pa + off, 4).unwrap_or(0) as u32, 4) } else {
                // команда на стыке двух страниц: вторая может отображаться куда угодно, поэтому такой блок не запоминаем
                if off > 0 { break; }
                let next = self.walk(ram, pc.wrapping_add(2), Access::Exec)?;
                keep = false;
                (half | (ram.read(next, 2).ok_or((1, pc))? as u32) << 16, 4)
            };
            let mut op = if len == 2 { rvc(word) } else { rv(word) };
            if op.d == 0 && writes(op.c) { op.d = 63; }
            let end = ends(op.c);
            if matches!(op.c, AUIPC | JAL) || BEQ <= op.c && op.c <= BGEU { op.imm += off as i32; }
            // вызовам нужен адрес следующей команды, остальным — свой, на случай ошибки
            let h = if matches!(op.c, JAL | JALR) { off + len } else { off } as u8;
            if op.c != NOP { join(&mut raw, op, h); }
            off += len;
            if end { break; }
            if !keep || left <= len || raw.len() >= BLOCK || off >= 240 { raw.push((o(NEXT, 0, 0, 0, 0), off as u8)); break; }
        }
        if !raw.last().is_some_and(|x| ends(x.0.c) || x.0.c == NEXT) { raw.push((o(NEXT, 0, 0, 0, 0), off as u8)); }
        self.arena.extend(raw.iter().map(|&(r, h)| Op { f: exec::handler(r.c, r.k), d: r.d, a: r.a, b: r.b, h, imm: r.imm }));
        Ok((at as u32, (self.arena.len() - at) as u32, keep))
    }

    /// Работает blocks блоков или пока не понадобится кто-то снаружи.
    pub fn run(&mut self, ram: &mut Ram, dev: &mut Devices, blocks: u64) -> Stop {
        self.interrupt();
        (self.ram, self.dev) = (ram, dev);
        exec::start(self, blocks);
        (self.ram, self.dev) = (std::ptr::null_mut(), std::ptr::null_mut());
        self.stop
    }

    /// Атомарная операция сначала убеждается, что писать можно: иначе ошибка чтения вместо ошибки записи сломает копирование страниц.
    pub fn writable(&mut self, ram: &mut Ram, va: u64) -> Result<(), Fault> {
        let set = self.set();
        if self.tlb[set][1][(va >> 12) as usize & (TLB - 1)].tag == va & !4095 { return Ok(()); }
        self.walk(ram, va, Access::Write).map(|_| ())
    }
}

fn writes(c: C) -> bool { let r = |a: C, b: C| a <= c && c <= b; !(c == ILL || c == NOP || r(BEQ, BGEU) || r(SB, SD) || r(FENCEI, SFENCE) || r(FLW, NEXT)) }
/// Условный переход блок не обрывает: чаще он не срабатывает, и дальше идёт та же страница.
fn ends(c: C) -> bool { matches!(c, ILL | JAL | JALR) || FENCEI <= c && c <= CSR }

/// Частые пары команд выполняются как одна: адрес переменной, большое число, вызов функции, элемент массива.
fn join(v: &mut Vec<(Raw, u8)>, x: Raw, h: u8) {
    if let Some((p, ph)) = v.last_mut() && p.d == x.a && p.d != 63 && p.d == x.d {
        match (p.c, x.c) {
            (LI, ADDI) if let Some(n) = p.imm.checked_add(x.imm) => return p.imm = n,
            (LI, ADDIW) => return p.imm = p.imm.wrapping_add(x.imm),
            (AUIPC, ADDI) if let Some(n) = p.imm.checked_add(x.imm) => return p.imm = n,
            (AUIPC, JALR) if let Some(n) = p.imm.checked_add(x.imm) => { *p = Raw { c: JAL, imm: n & !1, ..x }; *ph = h; return }
            (AUIPC, LD) if let Some(n) = p.imm.checked_add(x.imm) => { *p = Raw { c: LDREL, imm: n, ..x }; return }
            (SLLI, SRLI) => { *p = Raw { c: CUT, b: p.imm as u8, imm: x.imm, ..*p }; return }
            (SLLI, ADD) if x.b != p.d => { *p = Raw { c: SHADD, b: x.b, ..*p }; return }
            _ => {}
        }
    }
    v.push((x, h));
}

fn o(c: C, d: u32, a: u32, b: u32, imm: i32) -> Raw { Raw { c, d: d as u8, a: a as u8, b: b as u8, k: 4, imm } }
fn bits(w: u32, hi: u32, lo: u32) -> u32 { (w >> lo) & ((1 << (hi - lo + 1)) - 1) }

/// Команда в четыре байта.
fn rv(w: u32) -> Raw {
    let (d, a, b, f3, f7) = (bits(w, 11, 7), bits(w, 19, 15), bits(w, 24, 20), bits(w, 14, 12), w >> 25);
    let i = w as i32 >> 20; let s = (w as i32 >> 25 << 5) | d as i32;
    let ill = o(ILL, 0, 0, 0, w as i32);
    match w & 127 {
        0x37 => o(LI, d, 0, 0, (w & 0xFFFF_F000) as i32),
        0x17 => o(AUIPC, d, 0, 0, (w & 0xFFFF_F000) as i32),
        0x6F => o(JAL, d, 0, 0, (w as i32 >> 31 << 20) | (w & 0xFF000) as i32 | (bits(w, 20, 20) << 11 | bits(w, 30, 21) << 1) as i32),
        0x67 if f3 == 0 => o(JALR, d, a, 0, i),
        0x63 => { let imm = (w as i32 >> 31 << 12) | (bits(w, 7, 7) << 11 | bits(w, 30, 25) << 5 | bits(w, 11, 8) << 1) as i32; match f3 { 0 => o(BEQ, 0, a, b, imm), 1 => o(BNE, 0, a, b, imm), 4 => o(BLT, 0, a, b, imm), 5 => o(BGE, 0, a, b, imm), 6 => o(BLTU, 0, a, b, imm), 7 => o(BGEU, 0, a, b, imm), _ => ill } }
        0x03 if f3 < 7 => o([LB, LH, LW, LD, LBU, LHU, LWU][f3 as usize], d, a, 0, i),
        0x23 if f3 < 4 => o([SB, SH, SW, SD][f3 as usize], 0, a, b, s),
        0x13 => match f3 {
            0 if a == 0 => o(LI, d, 0, 0, i), 0 if i == 0 => o(MV, d, a, 0, 0), 0 => o(ADDI, d, a, 0, i), 2 => o(SLTI, d, a, 0, i), 3 => o(SLTIU, d, a, 0, i), 4 => o(XORI, d, a, 0, i), 6 => o(ORI, d, a, 0, i), 7 => o(ANDI, d, a, 0, i),
            1 if f7 >> 1 == 0 => o(SLLI, d, a, 0, i & 63), 5 if f7 >> 1 == 0 => o(SRLI, d, a, 0, i & 63), 5 if f7 >> 1 == 16 => o(SRAI, d, a, 0, i & 63), _ => ill,
        },
        0x1B => match (f3, f7) { (0, _) => o(ADDIW, d, a, 0, i), (1, 0) => o(SLLIW, d, a, 0, i & 31), (5, 0) => o(SRLIW, d, a, 0, i & 31), (5, 32) => o(SRAIW, d, a, 0, i & 31), _ => ill },
        0x33 => match f7 { 0 => o([ADD, SLL, SLT, SLTU, XOR, SRL, OR, AND][f3 as usize], d, a, b, 0), 1 => o([MUL, MULH, MULHSU, MULHU, DIV, DIVU, REM, REMU][f3 as usize], d, a, b, 0), 32 if f3 == 0 => o(SUB, d, a, b, 0), 32 if f3 == 5 => o(SRA, d, a, b, 0), _ => ill },
        0x3B => match (f7, f3) { (0, 0) => o(ADDW, d, a, b, 0), (0, 1) => o(SLLW, d, a, b, 0), (0, 5) => o(SRLW, d, a, b, 0), (32, 0) => o(SUBW, d, a, b, 0), (32, 5) => o(SRAW, d, a, b, 0), (1, 0) => o(MULW, d, a, b, 0), (1, 4) => o(DIVW, d, a, b, 0), (1, 5) => o(DIVUW, d, a, b, 0), (1, 6) => o(REMW, d, a, b, 0), (1, 7) => o(REMUW, d, a, b, 0), _ => ill },
        0x2F if f3 == 2 || f3 == 3 => {
            let n = f7 >> 2; let wide = f3 == 3;
            let c = match n { 2 if b == 0 => if wide { LRD } else { LRW }, 3 => if wide { SCD } else { SCW }, 0 | 1 | 4 | 8 | 12 | 16 | 20 | 24 | 28 => if wide { AMOD } else { AMOW }, _ => return ill };
            Raw { k: n as u8, ..o(c, d, a, b, 0) }
        }
        0x0F => if f3 == 1 { o(FENCEI, 0, 0, 0, 0) } else { o(NOP, 0, 0, 0, 0) },
        0x73 => match f3 {
            0 => match w { 0x73 => o(ECALL, 0, 0, 0, 0), 0x10_0073 => o(EBREAK, 0, 0, 0, 0), 0x1020_0073 => o(SRET, 0, 0, 0, 0), 0x1050_0073 => o(WFI, 0, 0, 0, 0), _ if f7 == 9 => o(SFENCE, 0, a, b, 0), _ => ill },
            4 => ill, _ => o(CSR, d, a, f3, (w >> 20) as i32),
        },
        0x07 => match f3 { 2 => o(FLW, d, a, 0, i), 3 => o(FLD, d, a, 0, i), _ => ill },
        0x27 => match f3 { 2 => o(FSW, 0, a, b, s), 3 => o(FSD, 0, a, b, s), _ => ill },
        0x43 | 0x47 | 0x4B | 0x4F => match f7 & 3 { 0 => o(FMAS, 0, 0, 0, w as i32), 1 => o(FMAD, 0, 0, 0, w as i32), _ => ill },
        0x53 => match f7 & 3 { 0 => o(FOPS, 0, 0, 0, w as i32), 1 => o(FOPD, 0, 0, 0, w as i32), _ => ill },
        _ => ill,
    }
}

/// Команда в два байта — короткая запись обычной.
fn rvc(w: u32) -> Raw {
    let ill = o(ILL, 0, 0, 0, w as i32);
    let (d, r) = (bits(w, 11, 7), bits(w, 6, 2)); let (p, q) = (bits(w, 9, 7) + 8, bits(w, 4, 2) + 8);
    let imm6 = ((bits(w, 12, 12) << 5 | r) as i32) << 26 >> 26;
    let word = (bits(w, 5, 5) << 6 | bits(w, 12, 10) << 3 | bits(w, 6, 6) << 2) as i32; let dbl = (bits(w, 6, 5) << 6 | bits(w, 12, 10) << 3) as i32;
    let mut x = match (w & 3, w >> 13) {
        (0, 0) => { let n = bits(w, 10, 7) << 6 | bits(w, 12, 11) << 4 | bits(w, 5, 5) << 3 | bits(w, 6, 6) << 2; if n == 0 { ill } else { o(ADDI, q, 2, 0, n as i32) } }
        (0, 1) => o(FLD, q, p, 0, dbl), (0, 2) => o(LW, q, p, 0, word), (0, 3) => o(LD, q, p, 0, dbl),
        (0, 5) => o(FSD, 0, p, q, dbl), (0, 6) => o(SW, 0, p, q, word), (0, 7) => o(SD, 0, p, q, dbl),
        (1, 0) => if d == 0 || imm6 == 0 { o(NOP, 0, 0, 0, 0) } else { o(ADDI, d, d, 0, imm6) },
        (1, 1) if d != 0 => o(ADDIW, d, d, 0, imm6), (1, 2) => o(LI, d, 0, 0, imm6),
        (1, 3) if d == 2 => { let n = ((bits(w, 12, 12) << 9 | bits(w, 4, 3) << 7 | bits(w, 5, 5) << 6 | bits(w, 2, 2) << 5 | bits(w, 6, 6) << 4) as i32) << 22 >> 22; if n == 0 { ill } else { o(ADDI, 2, 2, 0, n) } }
        (1, 3) => if imm6 == 0 { ill } else { o(LI, d, 0, 0, imm6 << 12) },
        (1, 4) => match bits(w, 11, 10) {
            0 => o(SRLI, p, p, 0, imm6 & 63), 1 => o(SRAI, p, p, 0, imm6 & 63), 2 => o(ANDI, p, p, 0, imm6),
            _ => match (bits(w, 12, 12), bits(w, 6, 5)) { (0, 0) => o(SUB, p, p, q, 0), (0, 1) => o(XOR, p, p, q, 0), (0, 2) => o(OR, p, p, q, 0), (0, 3) => o(AND, p, p, q, 0), (1, 0) => o(SUBW, p, p, q, 0), (1, 1) => o(ADDW, p, p, q, 0), _ => ill },
        },
        (1, 5) => o(JAL, 0, 0, 0, ((bits(w, 12, 12) << 11 | bits(w, 8, 8) << 10 | bits(w, 10, 9) << 8 | bits(w, 6, 6) << 7 | bits(w, 7, 7) << 6 | bits(w, 2, 2) << 5 | bits(w, 11, 11) << 4 | bits(w, 5, 3) << 1) as i32) << 20 >> 20),
        (1, n @ (6 | 7)) => o(if n == 6 { BEQ } else { BNE }, 0, p, 0, ((bits(w, 12, 12) << 8 | bits(w, 6, 5) << 6 | bits(w, 2, 2) << 5 | bits(w, 11, 10) << 3 | bits(w, 4, 3) << 1) as i32) << 23 >> 23),
        (2, 0) => if d == 0 { o(NOP, 0, 0, 0, 0) } else { o(SLLI, d, d, 0, imm6 & 63) },
        (2, 1) => o(FLD, d, 2, 0, (bits(w, 4, 2) << 6 | bits(w, 12, 12) << 5 | bits(w, 6, 5) << 3) as i32),
        (2, 2) if d != 0 => o(LW, d, 2, 0, (bits(w, 3, 2) << 6 | bits(w, 12, 12) << 5 | bits(w, 6, 4) << 2) as i32),
        (2, 3) if d != 0 => o(LD, d, 2, 0, (bits(w, 4, 2) << 6 | bits(w, 12, 12) << 5 | bits(w, 6, 5) << 3) as i32),
        (2, 4) => match (bits(w, 12, 12), d, r) { (0, 0, 0) => ill, (0, _, 0) => o(JALR, 0, d, 0, 0), (0, ..) => o(MV, d, r, 0, 0), (_, 0, 0) => o(EBREAK, 0, 0, 0, 0), (_, _, 0) => o(JALR, 1, d, 0, 0), _ => o(ADD, d, d, r, 0) },
        (2, 5) => o(FSD, 0, 2, r, (bits(w, 9, 7) << 6 | bits(w, 12, 10) << 3) as i32), (2, 6) => o(SW, 0, 2, r, (bits(w, 8, 7) << 6 | bits(w, 12, 9) << 2) as i32), (2, 7) => o(SD, 0, 2, r, (bits(w, 9, 7) << 6 | bits(w, 12, 10) << 3) as i32),
        _ => ill,
    };
    x.k = 2; x
}
