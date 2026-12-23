//! Устройства: контроллер прерываний и четыре virtio — диск, консоль, канал связи с приложением и случайные числа.
//! Сетевой карты у компьютера нет: наружу он попадает только через канал, а там решает приложение.

use super::ram::Ram;
use std::collections::VecDeque;
use super::disk::Disk;
use std::sync::Arc;

pub const PLIC: u64 = 0x0C00_0000;
pub const VIRT: u64 = 0x1000_1000;
pub const COUNT: usize = 4;
pub const DISK: usize = 0; pub const CONSOLE: usize = 1; pub const LINK: usize = 2; pub const DICE: usize = 3;

pub fn known(pa: u64) -> bool { (PLIC..PLIC + 0x40_0000).contains(&pa) || (VIRT..VIRT + 0x1000 * COUNT as u64).contains(&pa) }

#[derive(Clone, Default)]
pub struct Queue { pub size: u32, pub ready: bool, pub desc: u64, pub avail: u64, pub used: u64, pub seen: u16, pub put: u16 }

#[derive(Clone, Default)]
pub struct Virtio { pub feature_sel: u32, pub drv: [u32; 2], pub drv_sel: u32, pub status: u32, pub sel: u32, pub isr: u32, pub q: [Queue; 4], pub kick: [bool; 4] }

/// Цепочка кусков памяти одного запроса.
struct Chain { head: u16, read: Vec<(u64, usize)>, write: Vec<(u64, usize)> }

impl Queue {
    fn next(&mut self, ram: &Ram) -> Option<Chain> {
        if !self.ready || self.size == 0 { return None; }
        let tail = ram.read(self.avail + 2, 2)? as u16;
        if tail == self.seen { return None; }
        let head = ram.read(self.avail + 4 + 2 * (self.seen as u64 % self.size as u64), 2)? as u16;
        self.seen = self.seen.wrapping_add(1);
        let mut c = Chain { head, read: vec![], write: vec![] };
        let mut i = head as u64;
        // не длиннее очереди: петля в списке не повесит приложение
        for _ in 0..self.size {
            if i >= self.size as u64 { break; }
            let at = self.desc + 16 * i;
            let (addr, len, flags, next) = (ram.get64(at)?, ram.read(at + 8, 4)? as usize, ram.read(at + 12, 2)?, ram.read(at + 14, 2)?);
            if flags & 2 != 0 { c.write.push((addr, len)); } else { c.read.push((addr, len)); }
            if flags & 1 == 0 { break; }
            i = next;
        }
        Some(c)
    }
    fn done(&mut self, ram: &mut Ram, head: u16, len: u32) {
        let at = self.used + 4 + 8 * (self.put as u64 % self.size as u64);
        ram.write(at, 4, head as u64); ram.write(at + 4, 4, len as u64);
        self.put = self.put.wrapping_add(1);
        ram.write(self.used + 2, 2, self.put as u64);
    }
}

pub struct Devices {
    pub v: [Virtio; COUNT],
    pub enabled: u32, pub claimed: u32, pub priority: [u32; 32], pub threshold: u32,
    pub disk: Option<Arc<Disk>>, pub sectors: u64, pub disk_ops: u64,
    /// Что вывела консоль — для журнала загрузки.
    pub log: VecDeque<u8>, pub keys: VecDeque<u8>,
    /// Канал: из гостя и в гостя.
    pub up: VecDeque<u8>, pub down: VecDeque<u8>,
    /// Служебные ответы порту канала: «есть такой порт», «он открыт».
    pub port: VecDeque<[u8; 8]>,
    pub seed: u64,
    /// Страницы гостя, куда писали сами устройства: там мог лежать разобранный код.
    pub touched: Vec<(u64, usize)>,
}

impl Devices {
    pub fn new(disk: Option<Arc<Disk>>, seed: u64) -> Self {
        let sectors = disk.as_ref().map_or(0, |d| d.size() / 512);
        Devices { v: Default::default(), enabled: 0, claimed: 0, priority: [0; 32], threshold: 0, disk, sectors, disk_ops: 0, log: VecDeque::new(), keys: VecDeque::new(), up: VecDeque::new(), down: VecDeque::new(), port: VecDeque::new(), seed, touched: vec![] }
    }

    fn lines(&self) -> u32 { (0..COUNT).filter(|&i| self.v[i].isr != 0).fold(0, |a, i| a | 2 << i) }
    /// Есть ли прерывание для процессора.
    pub fn irq(&self) -> bool { let p = self.lines() & self.enabled & !self.claimed; (1..=COUNT).any(|i| p >> i & 1 != 0 && self.priority[i] > self.threshold) }

    pub fn busy(&self) -> bool { self.v.iter().any(|v| v.kick.contains(&true)) || !self.down.is_empty() || !self.keys.is_empty() }

    /// Выполнить всё, о чём просили драйверы.
    pub fn serve(&mut self, ram: &mut Ram) {
        for i in 0..COUNT {
            let kick = std::mem::take(&mut self.v[i].kick);
            if self.v[i].status & 4 == 0 { continue; }
            match i {
                DISK if kick[0] => self.blocks(ram),
                CONSOLE | LINK => {
                    if kick[1] { self.out(ram, i); }
                    self.feed(ram, i);
                    if i == LINK { self.control(ram); }
                }
                DICE if kick[0] => while let Some(c) = self.v[i].q[0].next(ram) {
                    let mut n = 0;
                    for &(a, l) in &c.write { let l = l.min(4096); let seed = &mut self.seed; if let Some(b) = ram.at_mut(a, l) { for x in b { *seed ^= *seed << 13; *seed ^= *seed >> 7; *seed ^= *seed << 17; *x = (*seed >> 32) as u8; } n += l as u32; } }
                    self.finish(ram, i, 0, c.head, n);
                },
                _ => {}
            }
        }
    }

    fn finish(&mut self, ram: &mut Ram, dev: usize, q: usize, head: u16, len: u32) { self.v[dev].q[q].done(ram, head, len); self.v[dev].isr |= 1; }

    fn out(&mut self, ram: &mut Ram, dev: usize) {
        while self.up.len() < 1 << 20 || dev == CONSOLE {
            let Some(c) = self.v[dev].q[1].next(ram) else { return };
            for &(a, l) in &c.read { if let Some(b) = ram.at(a, l) { if dev == LINK { self.up.extend(b) } else { self.log.extend(b); while self.log.len() > 1 << 17 { self.log.pop_front(); } } } }
            self.finish(ram, dev, 1, c.head, 0);
        }
        // приложение не успевает читать — вернёмся позже
        self.v[dev].kick[1] = true;
    }

    /// Разговор о порте: драйвер спрашивает — отвечаем.
    fn control(&mut self, ram: &mut Ram) {
        while let Some(c) = self.v[LINK].q[3].next(ram) {
            if let Some(m) = c.read.first().and_then(|&(a, _)| ram.get64(a)) {
                let say = |event: u8| [0, 0, 0, 0, event, 0, 1, 0];
                match (m >> 32) as u16 { 0 => self.port.push_back(say(1)), 3 => self.port.push_back(say(6)), _ => {} }
            }
            self.finish(ram, LINK, 3, c.head, 0);
        }
        while !self.port.is_empty() {
            let Some(c) = self.v[LINK].q[2].next(ram) else { return };
            let m = self.port.pop_front().unwrap();
            if let Some(b) = c.write.first().and_then(|&(a, _)| ram.at_mut(a, 8)) { b.copy_from_slice(&m); }
            self.finish(ram, LINK, 2, c.head, 8);
        }
    }

    fn feed(&mut self, ram: &mut Ram, dev: usize) {
        loop {
            if (if dev == LINK { &self.down } else { &self.keys }).is_empty() { return; }
            let Some(c) = self.v[dev].q[0].next(ram) else { return };
            let from = if dev == LINK { &mut self.down } else { &mut self.keys };
            let mut n = 0u32;
            for &(a, l) in &c.write {
                let l = l.min(from.len()); if l == 0 { break; }
                if let Some(b) = ram.at_mut(a, l) { for (x, y) in b.iter_mut().zip(from.drain(..l)) { *x = y; } n += l as u32; self.touched.push((a, l)); }
            }
            self.finish(ram, dev, 0, c.head, n);
        }
    }

    fn blocks(&mut self, ram: &mut Ram) {
        while let Some(c) = self.v[DISK].q[0].next(ram) {
            let mut n = 1u32; let mut ok = 1u8;
            if let Some(&(h, hl)) = c.read.first() && hl >= 16 && let (Some(kind), Some(sector)) = (ram.read(h, 4), ram.get64(h + 8)) {
                let mut at = sector.saturating_mul(512); let end = self.sectors * 512;
                self.disk_ops += 1;
                ok = 0;
                match (kind, self.disk.as_ref()) {
                    (0, Some(f)) => for (k, &(a, l)) in c.write.iter().enumerate() {
                        if k + 1 == c.write.len() { break; }
                        let good = at + l as u64 <= end && ram.at_mut(a, l).is_some_and(|b| f.read(b, at));
                        if good { n += l as u32; self.touched.push((a, l)); } else { ok = 1; }
                        at += l as u64;
                    },
                    (1, Some(f)) => for &(a, l) in &c.read[1..] {
                        match ram.at(a, l) { Some(b) if at + l as u64 <= end && f.write(b, at) => {} _ => ok = 1 }
                        at += l as u64;
                    },
                    (4, Some(f)) => if !f.sync() { ok = 1; },
                    (8, _) => if let Some(&(a, l)) = c.write.first() { if let Some(b) = ram.at_mut(a, l.min(20)) { b.fill(0); b[..6.min(l)].copy_from_slice(&b"nibox\0"[..6.min(l)]); n += l.min(20) as u32; } },
                    _ => ok = 2,
                }
            }
            if let Some(&(a, l)) = c.write.last() && l > 0 { ram.write(a + l as u64 - 1, 1, ok as u64); }
            self.finish(ram, DISK, 0, c.head, n);
        }
    }

    fn reg(&mut self, i: usize, off: u64) -> u32 {
        let v = &mut self.v[i];
        match off {
            0 => 0x7472_6976, 4 => 2, 8 => [2, 3, 3, 4][i], 12 => 0x4E49_534C,
            // VERSION_1; у диска ещё сброс на диск, у канала — имя порта
            0x10 => match (v.feature_sel, i) { (1, _) => 1, (0, DISK) => 1 << 9 | 1 << 2, (0, LINK) => 2, _ => 0 },
            0x34 => 256, 0x44 => v.q.get(v.sel as usize).is_some_and(|q| q.ready) as u32,
            0x60 => v.isr, 0x70 => v.status, 0xFC => 0,
            0x100 if i == DISK => self.sectors as u32, 0x104 if i == DISK => (self.sectors >> 32) as u32, 0x10C if i == DISK => 254, 0x104 if i == LINK => 1,
            _ => 0,
        }
    }

    fn set(&mut self, i: usize, off: u64, x: u32) {
        let v = &mut self.v[i];
        let low = |a: u64| a & !0xFFFF_FFFF | x as u64; let high = |a: u64| a & 0xFFFF_FFFF | (x as u64) << 32;
        match off {
            0x14 => v.feature_sel = x, 0x24 => v.drv_sel = x, 0x20 => if let Some(d) = v.drv.get_mut(v.drv_sel as usize) { *d = x; }, 0x30 => v.sel = x,
            0x50 => if let Some(k) = v.kick.get_mut(x as usize) { *k = true; }, 0x64 => v.isr &= !x,
            0x70 => if x == 0 { *v = Virtio::default(); } else { v.status = x; },
            _ => if let Some(q) = v.q.get_mut(v.sel as usize) {
                match off {
                    0x38 => q.size = if x <= 256 && x.is_power_of_two() { x } else { 0 }, 0x44 => q.ready = x & 1 != 0,
                    0x80 => q.desc = low(q.desc), 0x84 => q.desc = high(q.desc), 0x90 => q.avail = low(q.avail), 0x94 => q.avail = high(q.avail), 0xA0 => q.used = low(q.used), 0xA4 => q.used = high(q.used), _ => {}
                }
            }
        }
    }
}

impl Devices {
    pub fn read(&mut self, pa: u64, size: u32) -> u64 {
        if pa >= VIRT {
            let (i, off) = (((pa - VIRT) >> 12) as usize, (pa - VIRT) & 4095);
            let v = self.reg(i, off & !3) >> (8 * (off & 3));
            return match size { 1 => v as u8 as u64, 2 => v as u16 as u64, 8 => v as u64 | (self.reg(i, off + 4) as u64) << 32, _ => v as u64 };
        }
        match pa - PLIC {
            o @ 0..0x80 => self.priority[(o / 4) as usize] as u64, 0x1000 => self.lines() as u64, 0x2000 => self.enabled as u64, 0x20_0000 => self.threshold as u64,
            0x20_0004 => {
                let p = self.lines() & self.enabled & !self.claimed;
                let Some(n) = (1..=COUNT).filter(|&i| p >> i & 1 != 0 && self.priority[i] > 0).max_by_key(|&i| (self.priority[i], usize::MAX - i)) else { return 0 };
                self.claimed |= 1 << n; n as u64
            }
            _ => 0,
        }
    }
    pub fn write(&mut self, pa: u64, v: u64) {
        if pa >= VIRT { return self.set(((pa - VIRT) >> 12) as usize, (pa - VIRT) & 4092, v as u32); }
        match pa - PLIC {
            o @ 0..0x80 => self.priority[(o / 4) as usize] = v as u32 & 7, 0x2000 => self.enabled = v as u32, 0x20_0000 => self.threshold = v as u32,
            0x20_0004 if v < 32 => self.claimed &= !(1 << v), _ => {}
        }
    }
}
