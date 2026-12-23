//! Описание «железа» для ядра Linux (flattened device tree).

use super::dev::{COUNT, PLIC, VIRT};
use super::ram::BASE;

struct Tree { body: Vec<u8>, names: Vec<u8> }
impl Tree {
    fn word(&mut self, v: u32) { self.body.extend(v.to_be_bytes()); }
    fn pad(&mut self) { while self.body.len() % 4 != 0 { self.body.push(0); } }
    fn open(&mut self, name: &str) { self.word(1); self.body.extend(name.as_bytes()); self.body.push(0); self.pad(); }
    fn close(&mut self) { self.word(2); }
    fn raw(&mut self, name: &str, v: &[u8]) {
        let key: Vec<u8> = name.bytes().chain([0]).collect();
        let at = self.names.windows(key.len()).position(|w| w == key).unwrap_or_else(|| { let n = self.names.len(); self.names.extend(&key); n });
        self.word(3); self.word(v.len() as u32); self.word(at as u32); self.body.extend(v); self.pad();
    }
    fn n(&mut self, name: &str, v: &[u32]) { let b: Vec<u8> = v.iter().flat_map(|x| x.to_be_bytes()).collect(); self.raw(name, &b); }
    fn s(&mut self, name: &str, v: &[&str]) { let b: Vec<u8> = v.iter().flat_map(|x| x.bytes().chain([0])).collect(); self.raw(name, &b); }
}

pub fn build(ram: u64, args: &str, initrd: (u64, u64), seed: &[u8]) -> Vec<u8> {
    let mut t = Tree { body: vec![], names: vec![] };
    let two = |v: u64| [(v >> 32) as u32, v as u32];
    t.open(""); t.n("#address-cells", &[2]); t.n("#size-cells", &[2]); t.s("compatible", &["nisland,box"]); t.s("model", &["N-Island Box"]);
    t.open("chosen"); t.s("bootargs", &[args]); t.raw("rng-seed", seed); t.n("linux,initrd-start", &two(initrd.0)); t.n("linux,initrd-end", &two(initrd.1)); t.close();
    t.open("memory@80000000"); t.s("device_type", &["memory"]); let (a, l) = (two(BASE), two(ram)); t.n("reg", &[a[0], a[1], l[0], l[1]]); t.close();
    t.open("cpus"); t.n("#address-cells", &[1]); t.n("#size-cells", &[0]); t.n("timebase-frequency", &[super::HZ as u32]);
    t.open("cpu@0"); t.s("device_type", &["cpu"]); t.n("reg", &[0]); t.s("status", &["okay"]); t.s("compatible", &["riscv"]); t.s("mmu-type", &["riscv,sv39"]);
    t.s("riscv,isa", &["rv64imafdc_zicntr_zicsr_zifencei_sstc_svadu"]); t.s("riscv,isa-base", &["rv64i"]); t.s("riscv,isa-extensions", &["i", "m", "a", "f", "d", "c", "zicntr", "zicsr", "zifencei", "sstc", "svadu"]);
    t.open("interrupt-controller"); t.n("#interrupt-cells", &[1]); t.raw("interrupt-controller", &[]); t.s("compatible", &["riscv,cpu-intc"]); t.n("phandle", &[1]); t.close();
    t.close(); t.close();
    t.open("soc"); t.n("#address-cells", &[2]); t.n("#size-cells", &[2]); t.s("compatible", &["simple-bus"]); t.raw("ranges", &[]);
    t.open("plic@c000000"); t.s("compatible", &["sifive,plic-1.0.0", "riscv,plic0"]); t.n("reg", &[0, PLIC as u32, 0, 0x40_0000]); t.n("#interrupt-cells", &[1]); t.n("#address-cells", &[0]); t.raw("interrupt-controller", &[]);
    t.n("interrupts-extended", &[1, 9]); t.n("riscv,ndev", &[31]); t.n("phandle", &[2]); t.close();
    for i in 0..COUNT { let at = VIRT as u32 + 0x1000 * i as u32; t.open(&format!("virtio@{at:x}")); t.s("compatible", &["virtio,mmio"]); t.n("reg", &[0, at, 0, 0x1000]); t.n("interrupt-parent", &[2]); t.n("interrupts", &[i as u32 + 1]); t.close(); }
    t.close(); t.close(); t.word(9);
    let (st, sn) = (t.body.len() as u32, t.names.len() as u32);
    let mut out = Vec::new();
    for v in [0xD00D_FEEDu32, 56 + st + sn, 56, 56 + st, 40, 17, 16, 0, sn, st] { out.extend(v.to_be_bytes()); }
    out.extend([0; 16]); out.extend(t.body); out.extend(t.names); out
}
