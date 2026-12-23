//! Память гостя: один кусок, все обращения с проверкой границ.

pub const BASE: u64 = 0x8000_0000;

pub struct Ram { mem: Vec<u64>, size: u64 }

impl Ram {
    pub fn new(mb: usize) -> Self { Ram { mem: vec![0; mb << 17], size: (mb as u64) << 20 } }
    pub fn size(&self) -> u64 { self.size }
    pub fn bytes(&self) -> &[u8] { unsafe { core::slice::from_raw_parts(self.mem.as_ptr() as *const u8, self.size as usize) } }   // SAFETY: тот же кусок, выравнивание мягче
    pub fn bytes_mut(&mut self) -> &mut [u8] { unsafe { core::slice::from_raw_parts_mut(self.mem.as_mut_ptr() as *mut u8, self.size as usize) } }   // SAFETY: то же

    /// Участок памяти гостя; None — адрес или длина за её пределами.
    pub fn at(&self, pa: u64, len: usize) -> Option<&[u8]> { let o = usize::try_from(pa.checked_sub(BASE)?).ok()?; self.bytes().get(o..o.checked_add(len)?) }
    pub fn at_mut(&mut self, pa: u64, len: usize) -> Option<&mut [u8]> { let o = usize::try_from(pa.checked_sub(BASE)?).ok()?; self.bytes_mut().get_mut(o..o.checked_add(len)?) }

    pub fn read(&self, pa: u64, size: u32) -> Option<u64> { let b = self.at(pa, size as usize)?; let mut v = [0u8; 8]; v[..b.len()].copy_from_slice(b); Some(u64::from_le_bytes(v)) }
    pub fn write(&mut self, pa: u64, size: u32, v: u64) -> bool { match self.at_mut(pa, size as usize) { Some(b) => { let n = b.len(); b.copy_from_slice(&v.to_le_bytes()[..n]); true } None => false } }
    pub fn get64(&self, pa: u64) -> Option<u64> { self.read(pa, 8) }
    pub fn set64(&mut self, pa: u64, v: u64) { self.write(pa, 8, v); }

    /// Начало страницы в памяти приложения — только для страницы, целиком лежащей в памяти гостя.
    pub fn page(&mut self, pa: u64) -> Option<*mut u8> { self.at_mut(pa & !4095, 4096).map(|b| b.as_mut_ptr()) }
    pub fn back(&self, host: u64) -> u64 { host - self.mem.as_ptr() as u64 + BASE }
}
