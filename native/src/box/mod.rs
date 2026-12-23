//! Маленький компьютер с Linux внутри приложения. Целиком свой: процессор, память, диск и канал связи.
//! Гость — отдельный мир: у него нет ни файлов Windows, ни сети, ни портов. Всё общение — через канал в памяти этого процесса.

pub mod cpu;
mod dev;
pub mod disk;
mod dtb;
mod exec;
mod fpu;
pub mod host;
pub mod mux;
mod nap;
mod ram;

use cpu::{Cpu, SEIP, SSIP, STIP, Stop};
use dev::Devices;
use ram::{BASE, Ram};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering::Relaxed};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

pub const HZ: u64 = 10_000_000;

/// Почтовый ящик между приложением и компьютером.
#[derive(Default)]
pub struct Mail { pub up: Vec<u8>, pub down: Vec<u8>, pub log: Vec<u8>, pub keys: Vec<u8> }

#[derive(Default)]
pub struct Shared {
    pub mail: Mutex<Mail>, pub news: Condvar, pub wake: Condvar,
    pub poke: AtomicBool, pub stop: AtomicBool, pub off: AtomicBool, pub pause: AtomicBool,
    pub done: AtomicU64, pub busy_us: AtomicU64, pub disk_ops: AtomicU64,
}

pub struct Machine { pub cpu: Cpu, ram: Ram, dev: Devices, start: Instant, base: u64, halted: bool, pub shared: Arc<Shared> }

impl Machine {
    pub fn new(mb: usize, kernel: &[u8], initrd: &[u8], disk: Option<Arc<disk::Disk>>, args: &str, seed: u64) -> Option<Self> {
        let mut ram = Ram::new(mb);
        let size = ram.size();
        const KERNEL: u64 = BASE + 0x20_0000;
        ram.at_mut(KERNEL, kernel.len())?.copy_from_slice(kernel);
        // образ и описание железа — в конце памяти, подальше от ядра
        let table = BASE + size - 0x20_0000;
        let rd = (table - initrd.len() as u64) & !4095;
        if rd < KERNEL + kernel.len() as u64 + (32 << 20) { return None; }
        ram.at_mut(rd, initrd.len())?.copy_from_slice(initrd);
        let mut s = seed | 1; let dice: Vec<u8> = (0..64).map(|_| { s ^= s << 13; s ^= s >> 7; s ^= s << 17; (s >> 24) as u8 }).collect();
        let tree = dtb::build(size, args, (rd, rd + initrd.len() as u64), &dice);
        ram.at_mut(table, tree.len())?.copy_from_slice(&tree);
        let mut cpu = Cpu::new((size >> 12) as usize);
        cpu.pc = KERNEL; cpu.x[10] = 0; cpu.x[11] = table;
        Some(Machine { cpu, ram, dev: Devices::new(disk, s), start: Instant::now(), base: 0, halted: false, shared: Default::default() })
    }

    fn time(&self) -> u64 { self.base + (self.start.elapsed().as_nanos() / 100) as u64 }

    /// Обмен с приложением и устройствами. true — есть что показать приложению.
    fn exchange(&mut self) {
        {
            let mut m = self.shared.mail.lock().unwrap();
            if !m.down.is_empty() { self.dev.down.extend(m.down.drain(..)); }
            if !m.keys.is_empty() { self.dev.keys.extend(m.keys.drain(..)); }
        }
        self.dev.serve(&mut self.ram);
        for (a, l) in std::mem::take(&mut self.dev.touched) { let mut p = a & !4095; while p < a + l as u64 { self.cpu.wrote(p); p += 4096; } }
        if !self.dev.up.is_empty() || !self.dev.log.is_empty() {
            let mut m = self.shared.mail.lock().unwrap();
            // не копим без конца, если приложение не читает
            if m.up.len() < 4 << 20 { m.up.extend(self.dev.up.drain(..)); }
            if m.log.len() < 1 << 20 { m.log.extend(self.dev.log.drain(..)); } else { self.dev.log.clear(); }
            self.shared.news.notify_all();
        }
    }

    fn lines(&mut self) {
        self.cpu.now = self.time();
        if self.cpu.now >= self.cpu.timecmp { self.cpu.sip |= STIP; } else { self.cpu.sip &= !STIP; }
        if self.dev.irq() { self.cpu.sip |= SEIP; } else { self.cpu.sip &= !SEIP; }
    }

    /// Работает до выключения или просьбы остановиться.
    pub fn run(&mut self) {
        let mut from = Instant::now();
        while !self.shared.stop.load(Relaxed) {
            if self.shared.poke.swap(false, Relaxed) || self.dev.busy() { self.exchange(); }
            self.lines();
            match self.cpu.run(&mut self.ram, &mut self.dev, 1024) {
                Stop::Tick => {}
                Stop::Sbi => if !self.sbi() { self.halted = true; self.shared.off.store(true, Relaxed); break; },
                Stop::Idle => {
                    self.lines();
                    if self.cpu.pending() || self.dev.busy() { continue; }
                    // делать нечего — спим по-настоящему: процессор ноутбука отдыхает
                    self.shared.busy_us.fetch_add(from.elapsed().as_micros() as u64, Relaxed);
                    let left = Duration::from_nanos(self.cpu.timecmp.saturating_sub(self.cpu.now).min(HZ) * 100);
                    let m = self.shared.mail.lock().unwrap();
                    if m.down.is_empty() && m.keys.is_empty() && !self.shared.stop.load(Relaxed) && !left.is_zero() { let _ = self.shared.wake.wait_timeout(m, left); }
                    from = Instant::now();
                }
            }
            self.shared.done.store(self.cpu.done, Relaxed); self.shared.disk_ops.store(self.dev.disk_ops, Relaxed);
        }
        self.shared.busy_us.fetch_add(from.elapsed().as_micros() as u64, Relaxed);
        self.exchange();
        self.shared.news.notify_all();
    }

    /// Просьбы ядра к «прошивке».
    fn sbi(&mut self) -> bool {
        let x = &mut self.cpu.x;
        let (ext, f, a0, a1) = (x[17], x[16], x[10], x[11]);
        let (mut err, mut val) = (0i64, 0u64);
        match (ext, f) {
            (0x10, 0) => val = 2 << 24, (0x10, 1) => val = 0x4E49, (0x10, 2) => val = 1, (0x10, 3) => val = [0x10, 0x5449_4D45, 0x0073_5049, 0x5246_4E43, 0x0048_534D, 0x5352_5354, 0x4442_434E].contains(&a0) as u64, (0x10, 4..=6) => {}
            (0x5449_4D45, 0) | (0, _) => { self.cpu.timecmp = a0; self.cpu.sip &= !STIP; }
            (0x0073_5049, 0) => if a1 == u64::MAX || a0 & 1 != 0 { self.cpu.sip |= SSIP; },
            (0x5246_4E43, _) => self.cpu.flush(),
            (0x0048_534D, 0) => err = -6, (0x0048_534D, 2) => err = if a0 == 0 { 0 } else { -3 }, (0x0048_534D, _) => err = -2,
            (0x5352_5354, 0) => return false, (8, _) => return false,
            (0x4442_434E, 0) => { let n = a0.min(4096) as usize; if let Some(b) = self.ram.at(a1, n) { self.dev.log.extend(b); val = n as u64; } else { err = -3; } self.shared.poke.store(true, Relaxed); }
            (0x4442_434E, 2) => { self.dev.log.push_back(a0 as u8); self.shared.poke.store(true, Relaxed); }
            (1, _) => { self.dev.log.push_back(a0 as u8); self.shared.poke.store(true, Relaxed); return true; }
            _ => err = -2,
        }
        self.cpu.x[10] = err as u64; self.cpu.x[11] = val;
        true
    }
}
