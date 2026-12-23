//! Сон: всё состояние компьютера в одном файле. Пустые страницы не пишем, остальное сжимаем своим быстрым способом.
//! Файл одноразовый: диск после пробуждения меняется, и старая память ему уже не подходит.

use super::Machine;
use super::ram::BASE;

const MARK: u64 = 0x3150_414E_584F_4249;

/// Сжатие в духе LZ4: повторы ищем по четырём байтам.
pub fn pack(src: &[u8], out: &mut Vec<u8>) {
    let mut seen = vec![0u32; 1 << 14];
    let (mut i, mut from) = (0usize, 0usize);
    let num = |out: &mut Vec<u8>, mut n: usize| { while n >= 255 { out.push(255); n -= 255; } out.push(n as u8); };
    let put = |out: &mut Vec<u8>, lit: &[u8], len: usize, back: usize| {
        out.push((lit.len().min(15) << 4 | len.min(15)) as u8);
        if lit.len() >= 15 { num(out, lit.len() - 15); }
        out.extend(lit); out.extend((back as u16).to_le_bytes());
        if len >= 15 { num(out, len - 15); }
    };
    while i + 4 <= src.len() {
        let w = u32::from_le_bytes([src[i], src[i + 1], src[i + 2], src[i + 3]]);
        let h = (w.wrapping_mul(0x9E37_79B1) >> 18) as usize; let at = seen[h] as usize; seen[h] = i as u32 + 1;
        if at > 0 && i + 1 - at < 65536 && src[at - 1..at + 3] == src[i..i + 4] {
            let at = at - 1; let mut n = 4; while i + n < src.len() && src[at + n] == src[i + n] { n += 1; }
            put(out, &src[from..i], n - 3, i - at); i += n; from = i;
        } else { i += 1 + (i - from) / 64; }
    }
    put(out, &src[from..], 0, 0);
}

/// Обратно. None — файл испорчен.
pub fn unpack(mut b: &[u8], out: &mut [u8]) -> Option<()> {
    let mut n = 0usize;
    fn byte(b: &mut &[u8]) -> Option<usize> { let (&x, r) = b.split_first()?; *b = r; Some(x as usize) }
    fn num(b: &mut &[u8], mut v: usize) -> Option<usize> { if v == 15 { loop { let x = byte(b)?; v += x; if x < 255 { break; } } } Some(v) }
    while n < out.len() || !b.is_empty() {
        let t = byte(&mut b)?;
        let lit = num(&mut b, t >> 4)?;
        out.get_mut(n..n.checked_add(lit)?)?.copy_from_slice(b.get(..lit)?); b = &b[lit..]; n += lit;
        let back = byte(&mut b)? | byte(&mut b)? << 8; let len = num(&mut b, t & 15)?;
        if len == 0 { break; }
        if back == 0 || back > n || n + len + 3 > out.len() { return None; }
        for _ in 0..len + 3 { out[n] = out[n - back]; n += 1; }
    }
    (n == out.len()).then_some(())
}

fn sum(b: &[u8]) -> u64 { b.chunks(8).fold(0xCBF2_9CE4_8422_2325, |a, c| { let mut v = [0; 8]; v[..c.len()].copy_from_slice(c); (a ^ u64::from_le_bytes(v)).wrapping_mul(0x100_0000_01B3).rotate_left(29) }) }

impl Machine {
    pub fn save(&mut self, kernel: u64) -> Vec<u8> {
        let mut o = Vec::with_capacity(48 << 20); let now = self.time();
        let c = &self.cpu; let mut w = |v: u64| o.extend(v.to_le_bytes());
        for v in [MARK, kernel, self.ram.size(), now] { w(v); }
        for &v in c.x[..32].iter().chain(&c.f) { w(v); }
        for v in [c.pc, c.user as u64, c.status, c.sie, c.sip, c.stvec, c.scounteren, c.sscratch, c.sepc, c.scause, c.stval, c.satp, c.senvcfg, c.fflags as u64, c.frm as u64, c.timecmp, c.done] { w(v); }
        let d = &self.dev;
        for v in [d.enabled, d.claimed, d.threshold].iter().chain(&d.priority) { w(*v as u64); }
        for v in &d.v {
            for x in [v.feature_sel, v.drv[0], v.drv[1], v.drv_sel, v.status, v.sel, v.isr] { w(x as u64); }
            for q in &v.q { for x in [q.size as u64, q.ready as u64, q.desc, q.avail, q.used, q.seen as u64, q.put as u64] { w(x); } }
        }
        // память кусками по 64 КБ
        for (i, p) in self.ram.bytes().chunks(65536).enumerate() {
            if p.iter().all(|&b| b == 0) { continue; }
            o.extend((i as u32).to_le_bytes()); let at = o.len(); o.extend([0; 4]);
            pack(p, &mut o); let n = (o.len() - at - 4) as u32; o[at..at + 4].copy_from_slice(&n.to_le_bytes());
        }
        let s = sum(&o); o.extend(s.to_le_bytes()); o
    }

    /// Разбудить. Файл с другим ядром, другой памятью или повреждённый не подойдёт — тогда обычное включение.
    pub fn load(&mut self, b: &[u8], kernel: u64) -> Option<()> {
        let (b, s) = b.split_at_checked(b.len().checked_sub(8)?)?;
        if sum(b) != u64::from_le_bytes(s.try_into().ok()?) { return None; }
        let mut at = 0usize; let mut r = || { let v = b.get(at..at + 8).map(|x| u64::from_le_bytes(x.try_into().unwrap())); at += 8; v };
        if r()? != MARK || r()? != kernel || r()? != self.ram.size() { return None; }
        self.base = r()?; self.start = std::time::Instant::now();
        let c = &mut self.cpu;
        for i in 0..32 { c.x[i] = r()?; } for i in 0..32 { c.f[i] = r()?; }
        c.pc = r()?; let user = r()? != 0;
        for v in [&mut c.status, &mut c.sie, &mut c.sip, &mut c.stvec, &mut c.scounteren, &mut c.sscratch, &mut c.sepc, &mut c.scause, &mut c.stval, &mut c.satp, &mut c.senvcfg] { *v = r()?; }
        c.fflags = r()? as u32; c.frm = r()? as u32; c.timecmp = r()?; c.done = r()?; c.mode(user);
        let d = &mut self.dev;
        d.enabled = r()? as u32; d.claimed = r()? as u32; d.threshold = r()? as u32; for p in &mut d.priority { *p = r()? as u32; }
        for v in &mut d.v {
            let [low, high] = &mut v.drv;
            for x in [&mut v.feature_sel, low, high, &mut v.drv_sel, &mut v.status, &mut v.sel, &mut v.isr] { *x = r()? as u32; }
            for q in &mut v.q { q.size = (r()? as u32).min(256); q.ready = r()? != 0; q.desc = r()?; q.avail = r()?; q.used = r()?; q.seen = r()? as u16; q.put = r()? as u16; }
            v.kick = [true; 4];
        }
        self.ram.bytes_mut().fill(0);
        while at < b.len() {
            let h = b.get(at..at + 8)?; let (i, n) = (u32::from_le_bytes(h[..4].try_into().ok()?) as usize, u32::from_le_bytes(h[4..].try_into().ok()?) as usize); at += 8;
            unpack(b.get(at..at.checked_add(n)?)?, self.ram.at_mut(BASE + (i as u64) * 65536, 65536)?)?; at += n;
        }
        Some(())
    }
}

#[cfg(test)]
mod tests {
    use super::{pack, unpack};
    #[test]
    fn box_pack() {
        let mut x = 7u64; let mut data = vec![0u8; 65536];
        for kind in 0..5 {
            for (i, b) in data.iter_mut().enumerate() { x ^= x << 13; x ^= x >> 7; x ^= x << 17; *b = match kind { 0 => x as u8, 1 => 0, 2 => (i / 700) as u8, 3 => (x % 3) as u8, _ => if i % 5000 < 4000 { b"int main() { return 0; }"[i % 24] } else { x as u8 } }; }
            let mut p = vec![]; let t = std::time::Instant::now(); for _ in 0..50 { p.clear(); pack(&data, &mut p); } let a = t.elapsed();
            let mut o = vec![1u8; 65536]; let t = std::time::Instant::now(); for _ in 0..50 { unpack(&p, &mut o).unwrap(); }
            println!("{kind}: {} байт, сжать {a:?}, вернуть {:?}", p.len(), t.elapsed());
            assert!(o == data);
            // испорченный файл не должен ничего сломать
            for i in (0..p.len()).step_by(p.len() / 40 + 1) { let mut q = p.clone(); q[i] ^= 0x5A; let _ = unpack(&q, &mut o); let _ = unpack(&p[..i], &mut o); }
        }
    }
}
